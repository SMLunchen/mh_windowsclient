using System.Windows;
using System.Windows.Threading;
using MeshhessenClient.Services.Observatory;

namespace MeshhessenClient;

/// <summary>
/// Mesh Observatory: the window behind the Mesh Health block of the header, and the optional online
/// source. The online source is off until the user switches it on in the window, and the first switch
/// asks: it covers Hesse only, and the user should know what is loaded from where. Switching it off
/// stops the downloads and leaves the stored data out of the picture; it deletes nothing. Deleting is a
/// button of its own.
/// </summary>
public partial class MainWindow
{
    private MeshObservatoryWindow? _observatoryWindow;
    private MeshMapImportService? _mapImport;
    private DispatcherTimer? _mapImportTimer;
    /// <summary>How often the node file is loaded while the online source is on. The map keeps link
    /// entries for about eight hours; half an hour loses nothing and stays far from a burden.</summary>
    private static readonly TimeSpan MapImportInterval = TimeSpan.FromMinutes(30);

    private void MeshHealthPanel_Click(object sender, RoutedEventArgs e)
    {
        try { ShowObservatoryWindow(); }
        catch (Exception ex) { Services.Logger.Error($"[Observatory] open failed: {ex.Message}"); }
    }

    private void ShowObservatoryWindow()
    {
        if (_db == null) return;
        if (_observatoryWindow != null && !_observatoryWindow.IsLoaded) _observatoryWindow = null;
        if (_observatoryWindow == null)
        {
            var win = new MeshObservatoryWindow(_db, BuildObservatoryContext,
                () => { try { return CreateRasterTileSource(); } catch { return null; } },
                _currentSettings.ObservatoryWindowDays, _currentSettings.ObservatoryOnlineSource,
                openNodeInfo:   id => WithKnownNode(id, ShowNodeInfoDialog),
                openTraceroute: OpenObservatoryTraceroute,
                requestPosition: RequestObservatoryPosition,
                hopLimit: _currentSettings.ObservatoryHopLimit,
                forestLoader: LoadObservatoryForestAsync,
                planTerrainLoader: LoadPlanTerrainAsync,
                landUseLoader: LoadObservatoryLandUseAsync,
                buildingLoader: LoadObservatoryBuildingsAsync) { Owner = this };
            win.Closed += (_, _) => { if (ReferenceEquals(_observatoryWindow, win)) _observatoryWindow = null; };
            win.Closing += (_, _) => Activate();          // an owned window that closes must hand the focus back (#53)
            win.OnlineToggleRequested += on => _ = SetObservatoryOnlineAsync(on);
            win.FetchRequested += () => _ = FetchMapFileAsync(force: true);
            win.ClearStoredRequested += ClearObservatoryMapData;
            win.HopLimitChanged += hops =>
            {
                _currentSettings = _currentSettings with { ObservatoryHopLimit = hops };
                try { Services.SettingsService.Save(_currentSettings); } catch { /* the choice still holds for this session */ }
            };
            win.WindowDaysChanged += days =>
            {
                _currentSettings = _currentSettings with { ObservatoryWindowDays = days };
                try { Services.SettingsService.Save(_currentSettings); } catch { /* the choice still holds for this session */ }
            };
            _observatoryWindow = win;
            if (_mapImport?.Last != null) win.SetOnlineState(_currentSettings.ObservatoryOnlineSource, _mapImport.Last);
        }
        if (_observatoryWindow.WindowState == WindowState.Minimized) _observatoryWindow.WindowState = WindowState.Normal;
        _observatoryWindow.Show();
        _observatoryWindow.Activate();
    }

    /// <summary>Opens the traceroute window for a node of the observatory. The device forgets nodes (its
    /// node list rotates), and exactly those are the interesting ones here: a neighbour that fell silent,
    /// a node only the map knows. A traceroute needs the node number and nothing else, so such a node
    /// gets a minimal entry with the name the client still remembers.</summary>
    private void OpenObservatoryTraceroute(uint id)
    {
        if (id == 0 || id == _myNodeId) return;
        if (_protocolService.GetKnownNodes().TryGetValue(id, out var known)) { OpenTracerouteForNode(known); return; }
        var node = _allNodes.FirstOrDefault(n => n.NodeId == id);
        if (node == null)
        {
            string name = $"!{id:x8}", shortName = $"{id & 0xFFFF:x4}";
            try
            {
                if (_db != null && _db.GetNodeIdentities().TryGetValue(id, out var identity))
                {
                    if (!string.IsNullOrEmpty(identity.LongName)) name = identity.LongName;
                    if (!string.IsNullOrEmpty(identity.ShortName)) shortName = identity.ShortName;
                }
            }
            catch { /* the number is enough */ }
            node = new Models.NodeInfo { NodeId = id, Id = $"!{id:x8}", Name = name, LongName = name, ShortName = shortName };
        }
        OpenTracerouteForNode(node);
    }

    /// <summary>Asks a node for its position on behalf of the observatory: one packet, on the user's
    /// click. The node number is enough, so it also works for a node the device no longer lists.
    /// False = nothing was sent.</summary>
    private bool RequestObservatoryPosition(uint id)
    {
        if (id == 0 || id == _myNodeId || _connectionService?.IsConnected != true) return false;
        string name = _allNodes.FirstOrDefault(n => n.NodeId == id)?.Name ?? $"!{id:x8}";
        SendInfoRequest(id, name, "Position", Loc("StrReqPosition"));
        return true;
    }

    /// <summary>Where forest is, for the planning in the observatory: read from the vector tiles of the
    /// base map, through the same cache the vector map uses (so the offline map serves it too). Null when
    /// nothing could be loaded.</summary>
    private async Task<Func<double, double, bool?>?> LoadObservatoryForestAsync(double minLat, double minLon, double maxLat, double maxLon)
    {
        try
        {
            var cache = _vectorTileCache ?? new Services.VectorTileCacheService(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "vectortiles"))
            {
                OfflineMode = _currentSettings.MapMode == "offline",
            };
            var mask = await ForestService.LoadAsync(async (z, x, y) =>
            {
                var r = await cache.GetResponseAsync($"https://{Services.VectorTileCacheService.DefaultVectorHost}/basemap/{z}/{x}/{y}");
                return r.StatusCode == 200 ? (true, r.Body) : r.StatusCode == 204 ? (true, null) : (false, (byte[]?)null);
            }, minLat, minLon, maxLat, maxLon);
            if (mask != null) Services.Logger.Info($"[Observatory] forest: {mask.Tiles} tiles at zoom {mask.Zoom}");
            return mask == null ? null : mask.IsForest;
        }
        catch (Exception ex)
        {
            Services.Logger.Warn($"[Observatory] forest data not loaded: {ex.Message}");
            return null;
        }
    }

    /// <summary>One tile of the base map through the cache of the vector map (so the offline map serves it
    /// too): Ok with the bytes, Ok without bytes when the server has no such tile, not Ok when it could
    /// not be asked.</summary>
    private async Task<(bool Ok, byte[]? Data)> ObservatoryBaseTileAsync(int z, int x, int y)
    {
        var cache = _vectorTileCache ?? new Services.VectorTileCacheService(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "vectortiles"))
        {
            OfflineMode = _currentSettings.MapMode == "offline",
        };
        var r = await cache.GetResponseAsync($"https://{Services.VectorTileCacheService.DefaultVectorHost}/basemap/{z}/{x}/{y}");
        return r.StatusCode == 200 ? (true, r.Body) : r.StatusCode == 204 ? (true, null) : (false, (byte[]?)null);
    }

    /// <summary>Where built-up area is, for the planning in the observatory: the land-use areas of the
    /// base map. Null when nothing could be loaded.</summary>
    private async Task<Func<double, double, byte?>?> LoadObservatoryLandUseAsync(double minLat, double minLon, double maxLat, double maxLon)
    {
        try
        {
            var mask = await LandUseService.LoadAsync(ObservatoryBaseTileAsync, minLat, minLon, maxLat, maxLon);
            if (mask != null) Services.Logger.Info($"[Observatory] land use: {mask.Tiles} tiles at zoom {mask.Zoom}");
            return mask == null ? null : mask.ClassAt;
        }
        catch (Exception ex)
        {
            Services.Logger.Warn($"[Observatory] land-use data not loaded: {ex.Message}");
            return null;
        }
    }

    /// <summary>The single buildings around a planned site, from the nine zoom-14 tiles of the base map
    /// around it. Null when the tile of the site could not be loaded.</summary>
    private async Task<BuildingMap?> LoadObservatoryBuildingsAsync(double lat, double lon)
    {
        try
        {
            var map = await BuildingService.LoadAsync(ObservatoryBaseTileAsync, lat, lon);
            if (map != null) Services.Logger.Info($"[Observatory] buildings: {map.Tiles} tiles, {map.EstimatedShare * 100:0} % without a height, typical height {map.TypicalHeightM:0} m");
            return map;
        }
        catch (Exception ex)
        {
            Services.Logger.Warn($"[Observatory] building data not loaded: {ex.Message}");
            return null;
        }
    }

    /// <summary>Tiles of fine terrain loaded for one plan at most; a larger area takes a coarser zoom.</summary>
    private const int PlanTerrainTiles = 120;

    /// <summary>
    /// The fine terrain for a plan in the observatory: the ground model of Hesse (terrain1) where the
    /// tile server offers it, the 30 m model of Copernicus (terrain30) around it. Where the ground model
    /// answers, forest from the base map is handed along as canopy: the model was fitted on a surface
    /// model, and bare ground under a forest would count a wooded ridge too low. Null when neither
    /// source could be loaded; the plan then stays on the coarse grid.
    /// </summary>
    private async Task<PlanTerrain?> LoadPlanTerrainAsync(double minLat, double minLon, double maxLat, double maxLon)
    {
        try
        {
            var terrain = Services.TerrainService.Instance;
            var surface = await terrain.LoadGridAsync(minLat, minLon, maxLat, maxLon, Services.TerrainService.Source30, 12, 5, PlanTerrainTiles);
            Services.TerrainGrid? ground = null;
            if (await terrain.IsAvailableAsync(Services.TerrainService.SourceGround))
                ground = await terrain.LoadGridAsync(minLat, minLon, maxLat, maxLon, Services.TerrainService.SourceGround, 14, 10, PlanTerrainTiles);
            if (surface == null && ground == null) return null;
            Services.Logger.Info($"[Observatory] plan terrain: {(ground != null ? "terrain1 " : string.Empty)}{(surface != null ? "terrain30" : string.Empty)}");
            if (ground == null) return new PlanTerrain(surface!.ElevationAt, null, Copernicus: true, Ground: false);

            var forest = await LoadObservatoryForestAsync(minLat, minLon, maxLat, maxLon);
            Func<double, double, double?> elevation = surface == null ? ground.ElevationAt : (lat, lon) => ground.ElevationAt(lat, lon) ?? surface.ElevationAt(lat, lon);
            Func<double, double, double>? canopy = forest == null ? null
                : (lat, lon) => forest(lat, lon) == true && ground.ElevationAt(lat, lon) != null ? LinkPredictor.ForestHeightM : 0;
            return new PlanTerrain(elevation, canopy, Copernicus: surface != null, Ground: true, BareGround: ground.ElevationAt);
        }
        catch (Exception ex)
        {
            Services.Logger.Warn($"[Observatory] fine terrain not loaded: {ex.Message}");
            return null;
        }
    }

    private ObservatoryContext BuildObservatoryContext()
    {
        var live = _allNodes.Select(n => new GraphNodeInput(n.NodeId, n.Name, n.ShortName, n.Role,
            n.Latitude, n.Longitude, n.PositionPrecisionBits)).ToList();
        // Our own node often sends no position at all. The client knows where it stands all the same:
        // from the device, or from the map position set in the settings.
        if (_myNodeId != 0 && GetMyPosition() is (double myLat, double myLon) && MeshGraph.IsUsablePosition(myLat, myLon))
        {
            int i = live.FindIndex(n => n.Id == _myNodeId);
            if (i < 0) live.Add(new GraphNodeInput(_myNodeId, Lat: myLat, Lon: myLon, PrecisionBits: 32));
            else if (live[i].Lat == null || live[i].Lon == null) live[i] = live[i] with { Lat = myLat, Lon = myLon, PrecisionBits = 32 };
        }
        int hopLimit = _currentLoRaConfig is { HopLimit: > 0 } lora ? (int)lora.HopLimit : 3;
        // the modem setting our node runs, for the link budget of the planning
        string preset = string.Empty;
        double sensitivity = double.NaN;
        if (_currentLoRaConfig is { } radio)
        {
            var known = radio.UsePreset ? Services.LoRaAirtime.ForPreset(radio.ModemPreset) : null;
            int sf = known?.Sf ?? (int)radio.SpreadFactor;
            double bw = known?.BwKhz ?? radio.Bandwidth;
            if (sf is >= 5 and <= 12 && bw > 0)
            {
                preset = radio.UsePreset ? radio.ModemPreset.ToString() : $"SF{sf} / {bw:0.#} kHz";
                sensitivity = LinkBudget.SensitivityDbm(sf, bw);
            }
        }
        return new ObservatoryContext(_myNodeId, live, hopLimit,
            _currentSettings.SignalWeatherWindowHours, _currentSettings.SignalAntennaWindowDays,
            _allNodes.ToDictionary(n => n.NodeId, n => n.Name), preset, sensitivity);
    }

    /// <summary>Called once the database is open: resumes the periodic download if the user had it on.</summary>
    private void StartObservatoryImportIfEnabled()
    {
        if (!_currentSettings.ObservatoryOnlineSource || _db == null) return;
        StartMapImportTimer();
        // not during start-up: the first download waits a minute
        var first = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        first.Tick += (_, _) => { first.Stop(); _ = FetchMapFileAsync(force: false); };
        first.Start();
    }

    private void StartMapImportTimer()
    {
        if (_mapImportTimer != null) return;
        _mapImportTimer = new DispatcherTimer { Interval = MapImportInterval };
        _mapImportTimer.Tick += (_, _) => _ = FetchMapFileAsync(force: false);
        _mapImportTimer.Start();
    }

    private async Task FetchMapFileAsync(bool force)
    {
        if (_db == null || !_currentSettings.ObservatoryOnlineSource) return;
        _mapImport ??= new MeshMapImportService(_db);
        var result = await _mapImport.FetchAsync(force);
        _observatoryWindow?.SetOnlineState(_currentSettings.ObservatoryOnlineSource, result);
    }

    private async Task SetObservatoryOnlineAsync(bool on)
    {
        if (_db == null || on == _currentSettings.ObservatoryOnlineSource) return;
        // Asked the first time only, and again after the stored data was deleted: with data in the store
        // the user has agreed before, and the switch just shows it again.
        bool known = false;
        if (on)
        {
            try { known = _db.HasExternalData(MeshMapImportService.SourceId); } catch { /* then ask */ }
            if (!known)
            {
                var answer = MessageBox.Show(_observatoryWindow ?? (Window)this, Loc("StrObsOnlineConfirmText"), Loc("StrObsOnlineConfirmTitle"),
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
                if (answer != MessageBoxResult.Yes) return;
            }
        }

        _currentSettings = _currentSettings with { ObservatoryOnlineSource = on };
        try { Services.SettingsService.Save(_currentSettings); }
        catch (Exception ex) { Services.Logger.Warn($"[Observatory] setting not saved: {ex.Message}"); }

        if (on)
        {
            StartMapImportTimer();
            _observatoryWindow?.SetOnlineState(true, null);
            // what is stored is shown at once; a download follows unless one was made a moment ago
            await FetchMapFileAsync(force: !known);
            return;
        }

        // Off: no more downloads. The stored data stays where it is and is left out of the picture.
        _mapImportTimer?.Stop();
        _mapImportTimer = null;
        _observatoryWindow?.SetOnlineState(false, null);
    }

    /// <summary>Deletes what the online source delivered, on the user's request and after asking. Only
    /// offered while the source is off; the client's own records are not touched.</summary>
    private void ClearObservatoryMapData()
    {
        if (_db == null || _currentSettings.ObservatoryOnlineSource) return;
        var answer = MessageBox.Show(_observatoryWindow ?? (Window)this, Loc("StrObsClearMapText"), Loc("StrObsClearMapTitle"),
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;
        try { _db.ClearExternalData(MeshMapImportService.SourceId); }
        catch (Exception ex) { Services.Logger.Warn($"[Observatory] stored map data not removed: {ex.Message}"); }
        _mapImport = null;                                  // its last result belongs to the deleted data
        _observatoryWindow?.MapDataCleared();
    }
}
