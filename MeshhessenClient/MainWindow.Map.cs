// Karte & Vektorkarte (Mapsui-Raster + MapLibre/WebView2, Bridge)
// Ausgelagert aus MainWindow.xaml.cs (partial class) – reine Umsortierung, keine Logikaenderung.

using System.Collections.ObjectModel;
using System.IO;
using System.IO.Ports;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Navigation;
using MeshhessenClient.Models;
using MeshhessenClient.Services;
using Mapsui;
using Mapsui.Layers;
using Mapsui.Styles;
using Mapsui.Projections;
using Mapsui.Tiling.Layers;
using Mapsui.Extensions;
using BruTile;
using BruTile.Predefined;
using NetTopologySuite.Geometries;
using Mapsui.Nts;

namespace MeshhessenClient;

public partial class MainWindow
{
    #region Karte

    // The map tab's content, moved into its own window. Same control instances, so markers and clicks stay.
    private Window? _mapFloat;
    private bool _returningMap;

    // Custom mode: URLs as configured in the settings
    private string GetUrlForSource(string source) => source switch
    {
        "osm"     => _currentSettings.OSMTileUrl,
        "osmtopo" => _currentSettings.OSMTopoTileUrl,
        "osmdark" => _currentSettings.OSMDarkTileUrl,
        _         => _currentSettings.OSMTileUrl
    };

    // Meshhessen mode: always the official servers, independent of the URL fields
    private static string GetMeshhessenUrlForSource(string source) => source switch
    {
        "osmtopo" => "https://tile.meshhessenclient.de/opentopo/{z}/{x}/{y}.png",
        "osmdark" => "https://tile.meshhessenclient.de/dark/{z}/{x}/{y}.png",
        _         => "https://tile.meshhessenclient.de/osm/{z}/{x}/{y}.png"
    };

    // The tile URL actually in effect for the current map mode and the given source.
    // The configured custom URL fields apply ONLY in custom mode; every other mode
    // uses its own server (online-own + offline → official Meshhessen servers,
    // online-osm → public OSM). Mirrors the live-map provider selection in
    // InitializeMap, so downloads and map queries stay in sync.
    private string GetActiveTileUrl(string source) => _currentSettings.MapMode switch
    {
        "online-custom" => GetUrlForSource(source),
        "online-osm"    => "https://tile.openstreetmap.org/{z}/{x}/{y}.png",
        _               => GetMeshhessenUrlForSource(source),
    };

    // Vector rendering is available in all modes except online-osm (no public vector OSM server)
    private bool UseVectorMap =>
        _currentSettings.MapRenderMode == "vector" && _currentSettings.MapMode != "online-osm";

    private void InitializeMap()
    {
        try
        {
            if (UseVectorMap)
            {
                InitializeVectorMap();
                return;
            }

            MapControl.Visibility = Visibility.Visible;
            VectorMapView.Visibility = Visibility.Collapsed;
            MapCopyrightText.Visibility = Visibility.Visible;
            MapVectorLayersSection.Visibility = Visibility.Collapsed;   // extra layers exist on the vector map only
            PlaceMapLegendsForRenderMode();

            // A reload (other map source, other mode) builds a new Mapsui map, and a new map starts at its
            // home position. Without this the view jumped to the whole world when the map style was changed.
            (double X, double Y, double Resolution)? keepView = null;
            if (_map?.Navigator.Viewport is { } old && old.Width > 0 && old.Resolution > 0
                && !double.IsNaN(old.CenterX) && !double.IsNaN(old.CenterY))
                keepView = (old.CenterX, old.CenterY, old.Resolution);

            _map = new Mapsui.Map();

            var tileDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "maptiles");
            var sourceFolder = _currentSettings.MapSource;  // "osm", "osmtopo", oder "osmdark"

            _map.Layers.Add(new TileLayer(CreateRasterTileSource()) { Name = "OSM" });

            // Environment heatmap: interpolated field image + contour/border lines (below data overlays)
            _envFillLayer = new MemoryLayer("EnvFill") { Features = _envFillFeatures, Style = null };
            _map.Layers.Add(_envFillLayer);
            _envLineLayer = new MemoryLayer("EnvLines") { Features = _envLineFeatures, Style = null };
            _map.Layers.Add(_envLineLayer);

            // Precision circles (opt-in): below the lines, the pins and their labels (MainWindow.PrecisionCircles.cs)
            _map.Layers.Add(CreatePrecisionLayer());

            // Neighbour-lines layer (rendered below node pins)
            _neighborLinesLayer = new MemoryLayer("NeighborLines") { Features = _neighborLineFeatures, Style = null };
            _map.Layers.Add(_neighborLinesLayer);

            // Node-Layer
            _nodeLayer = new MemoryLayer("Nodes") { Features = _nodeFeatures, Style = null };
            _map.Layers.Add(_nodeLayer);

            // Eigener-Standort-Layer
            _myPosLayer = new MemoryLayer("MyPosition") { Features = _myPosFeatures, Style = null };
            _map.Layers.Add(_myPosLayer);

            // Umweltdaten-Boxen (oberhalb der Node-Pins)
            _envLayer = new MemoryLayer("EnvBoxes") { Features = _envFeatures, Style = null };
            _map.Layers.Add(_envLayer);

            MapControl.Map = _map;
            // This method runs again on every reload: take the handlers off first, or each reload adds
            // another copy and one right-click opens the context menu several times.
            MapControl.MouseRightButtonUp -= MapControl_RightClick;
            MapControl.PreviewMouseLeftButtonDown -= MapControl_LeftClick_Preview;
            MapControl.PreviewMouseLeftButtonUp -= MapControl_NodeClick;
            MapControl.MouseMove -= MapControl_MouseMoveSegmentHover;
            MapControl.MouseMove -= MapControl_EnvHover;
            MapControl.MouseRightButtonUp += MapControl_RightClick;
            // PreviewMouseLeftButtonDown fires before Mapsui starts pan tracking.
            // Mark handled on segment hit ? Mapsui never starts pan, map stays put.
            MapControl.PreviewMouseLeftButtonDown += MapControl_LeftClick_Preview;
            // A release on the spot of the press is a click on a node (a drag pans the map)
            MapControl.PreviewMouseLeftButtonUp += MapControl_NodeClick;
            // MouseMove: cursor feedback when hovering near a segment
            MapControl.MouseMove += MapControl_MouseMoveSegmentHover;
            // MouseMove: show env value box for the hovered node (box mode "hover")
            MapControl.MouseMove += MapControl_EnvHover;

            if (keepView is { } view)
            {
                var viewCenter = new MPoint(view.X, view.Y);
                _map.Home = n => n.CenterOnAndZoomTo(viewCenter, view.Resolution);
                // The control does not apply Home to a map it gets while it is already on screen.
                var reloaded = _map;
                Dispatcher.BeginInvoke(() =>
                {
                    if (ReferenceEquals(reloaded, _map)) reloaded.Navigator.CenterOnAndZoomTo(viewCenter, view.Resolution);
                }, System.Windows.Threading.DispatcherPriority.Loaded);
            }
            else
            {
                // Karte auf eigenen Standort zentrieren
                var center = SphericalMercator.FromLonLat(OwnLon, OwnLat);
                // Resolution ~611 entspricht Zoom-Level 8 in Web-Mercator
                _map.Home = n => n.CenterOnAndZoomTo(new MPoint(center.x, center.y), 611.0);
            }

            UpdateMyPositionPin();

            if (_currentSettings.MapMode is "online-own" or "online-osm" or "online-custom")
            {
                MapStatusText.Text = "";
            }
            else
            {
                var sourceTileDir = Path.Combine(tileDir, sourceFolder);
                MapStatusText.Text = Directory.Exists(sourceTileDir) && Directory.EnumerateFiles(sourceTileDir, "*.png", SearchOption.AllDirectories).Any()
                    ? "" : Loc("StrNoTiles");
            }

            // Copyright-Hinweis basierend auf Kartenquelle setzen
            UpdateMapCopyright();

            // Umweltdaten-Overlay (Button-Sichtbarkeit + Boxen/Heatmap)
            ApplyEnvironmentUi();
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"ERROR initializing map: {ex.Message}");
        }
    }

    /// <summary>Tile source matching the CURRENT raster map settings — shared by the
    /// main raster map and auxiliary map popups (e.g. the exact-position picker).</summary>
    private BruTile.ITileSource CreateRasterTileSource()
    {
        var tileDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "maptiles");
        var sourceFolder = _currentSettings.MapSource;  // "osm", "osmtopo", oder "osmdark"
        var schema = new GlobalSphericalMercator(YAxis.TMS, 0, 18, "OSM");

        BruTile.ITileProvider tileProvider = _currentSettings.MapMode switch
        {
            "online-osm" => new Services.CachingHttpTileProvider(
                tileDir, "osm_online",
                "https://tile.openstreetmap.org/{z}/{x}/{y}.png",
                useHttpCacheHeaders: true),
            "online-own" => new Services.CachingHttpTileProvider(
                tileDir, sourceFolder,
                GetMeshhessenUrlForSource(sourceFolder),
                useHttpCacheHeaders: false),
            "online-custom" => new Services.CachingHttpTileProvider(
                tileDir, sourceFolder,
                GetUrlForSource(sourceFolder),
                useHttpCacheHeaders: false),
            _ => new LocalFileTileProvider(tileDir, sourceFolder)
        };

        return new TileSource(tileProvider, schema);
    }

    private void UpdateMapCopyright()
    {
        MapCopyrightText.Text = _currentSettings.MapSource switch
        {
            "osmtopo" => "© OpenStreetMap contributors, © OpenTopoMap (CC-BY-SA)",
            "osmdark" => "© OpenStreetMap contributors",
            _ => "© OpenStreetMap contributors"
        };
    }

    // ── Vektor-Karte (MapLibre GL JS in WebView2) ────────────────────────────

    private string GetVectorStyleUrl()
    {
        // online-own always uses the official server; custom + offline use the configured style URLs
        if (_currentSettings.MapMode == "online-own")
        {
            var host = Services.VectorTileCacheService.DefaultVectorHost;
            return _currentSettings.MapSource switch
            {
                "osmtopo" => $"https://{host}/styles/opentopo.json",
                "osmdark" => $"https://{host}/styles/dark.json",
                _ => $"https://{host}/styles/osm.json"
            };
        }
        return _currentSettings.MapSource switch
        {
            "osmtopo" => _currentSettings.VectorStyleTopoUrl,
            "osmdark" => _currentSettings.VectorStyleDarkUrl,
            _ => _currentSettings.VectorStyleOsmUrl
        };
    }

    private async void InitializeVectorMap()
    {
        try
        {
            MapControl.Visibility = Visibility.Collapsed;
            VectorMapView.Visibility = Visibility.Visible;
            // Attribution (© OpenMapTiles © OSM) is rendered inside the map page –
            // WPF cannot draw on top of the WebView2 HWND (airspace)
            MapCopyrightText.Visibility = Visibility.Collapsed;
            MapVectorLayersSection.Visibility = Visibility.Visible;
            PlaceMapLegendsForRenderMode();

            var baseDir = AppDomain.CurrentDomain.BaseDirectory;
            var cacheDir = Path.Combine(baseDir, "vectortiles");
            _vectorTileCache ??= new Services.VectorTileCacheService(cacheDir);
            _vectorTileCache.OfflineMode = _currentSettings.MapMode == "offline";
            _vectorTileCache.RegisterStyleUrls(new[]
            {
                _currentSettings.VectorStyleOsmUrl,
                _currentSettings.VectorStyleTopoUrl,
                _currentSettings.VectorStyleDarkUrl
            });

            if (_vectorMapReady)
            {
                // Map page already running – just switch the style
                await VectorMapView.CoreWebView2.ExecuteScriptAsync(
                    $"setStyle({JsonSerializer.Serialize(GetVectorStyleUrl())})");
                // Re-sync everything (covers raster->vector switches where pushes were skipped)
                PushMyPositionToVectorMap();
                PushNodePinsToVectorMap();
                PushWaypointsToVectorMap();
                PushNeighborLinesToVectorMap();
                foreach (var (key, json) in _vectorLineJson.ToList())
                    ExecVectorScript($"setLines({JsonSerializer.Serialize(key)}, {json})");
            }
            else if (!_vectorMapInitStarted)
            {
                _vectorMapInitStarted = true;
                var assetsDir = Services.VectorTileCacheService.ExtractAssets(cacheDir);

                var env = await Microsoft.Web.WebView2.Core.CoreWebView2Environment.CreateAsync(
                    userDataFolder: Path.Combine(baseDir, "webview2-data"));
                await VectorMapView.EnsureCoreWebView2Async(env);

                var core = VectorMapView.CoreWebView2;
                var version = System.Reflection.Assembly.GetExecutingAssembly()
                                  .GetName().Version?.ToString(3) ?? "1.0.0";
                // Server ACL requires MeshhessenClient/* UA – all requests go through
                // our interceptor (own HttpClient), this covers anything that slips past
                core.Settings.UserAgent =
                    $"MeshhessenClient/{version} (+https://meshhessenclient.de; contact: admin@meshhessenclient.de)";
                core.Settings.AreDefaultContextMenusEnabled = false;
                core.Settings.AreDevToolsEnabled = false;
                core.Settings.IsStatusBarEnabled = false;
                core.Settings.IsZoomControlEnabled = false;

                core.SetVirtualHostNameToFolderMapping("meshmap.local", assetsDir,
                    Microsoft.Web.WebView2.Core.CoreWebView2HostResourceAccessKind.Allow);
                core.AddWebResourceRequestedFilter("*",
                    Microsoft.Web.WebView2.Core.CoreWebView2WebResourceContext.All);
                core.WebResourceRequested += VectorMap_WebResourceRequested;
                core.WebMessageReceived += VectorMap_WebMessageReceived;
                core.NavigationCompleted += VectorMap_NavigationCompleted;

                // Cache-buster: map.html is served by WebView2's default virtual-host
                // handler (it bypasses our interceptor), so WebView2 can cache it across
                // runs. Key the URL to the extracted file's mtime → a rebuilt map.html
                // (new JS) forces a fresh load instead of running a stale cached document.
                var mapHtmlPath = Path.Combine(assetsDir, "map.html");
                var bust = File.Exists(mapHtmlPath)
                    ? new FileInfo(mapHtmlPath).LastWriteTimeUtc.Ticks.ToString()
                    : "0";
                core.Navigate($"https://meshmap.local/map.html?v={bust}");
                // NavigationCompleted starts the map with the current settings
            }

            UpdateMapTileStatus();
        }
        catch (Microsoft.Web.WebView2.Core.WebView2RuntimeNotFoundException)
        {
            Services.Logger.Warn("WebView2 runtime not found - falling back to raster map");
            FallbackToRasterMap(showMessage: true);
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"ERROR initializing vector map: {ex.Message}");
            FallbackToRasterMap(showMessage: false);
        }
    }

    private void FallbackToRasterMap(bool showMessage)
    {
        _vectorMapInitStarted = false;
        _currentSettings = _currentSettings with { MapRenderMode = "raster" };
        Services.SettingsService.Save(_currentSettings);
        if (MapRenderRasterRadio != null)
            MapRenderRasterRadio.IsChecked = true;   // handler sees no change, no re-init loop
        ApplyMapModeUi(_currentSettings.MapMode);
        InitializeMap();
        if (showMessage)
            MessageBox.Show(Loc("StrVectorNoWebView2"), Loc("StrMapRenderVector"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private async void VectorMap_NavigationCompleted(object? sender,
        Microsoft.Web.WebView2.Core.CoreWebView2NavigationCompletedEventArgs e)
    {
        if (!e.IsSuccess)
        {
            Services.Logger.Error($"[VectorMap] Navigation failed: {e.WebErrorStatus}");
            return;
        }
        _vectorMapReady = true;
        try
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            var styleUrl = JsonSerializer.Serialize(GetVectorStyleUrl());
            var attribution = JsonSerializer.Serialize(Services.VectorTileCacheService.Attribution);
            var lang = JsonSerializer.Serialize(_currentSettings.Language);
            // Zoom 8 matches the raster map's home resolution (~611)
            await VectorMapView.CoreWebView2.ExecuteScriptAsync(
                $"initMap({styleUrl}, {OwnLon.ToString(ci)}, {OwnLat.ToString(ci)}, 8, {attribution}, {lang})");
            PushMyPositionToVectorMap();
            PushOverlaysToVectorMap();
            PushTerrainToVectorMap();
            PushNodePinsToVectorMap();
            PushWaypointsToVectorMap();
            PushNeighborLinesToVectorMap();
            DrawPrecisionCircles();
            UpdateMapLegend();
            // Restore cached line overlays (traceroutes, paths) e.g. after raster->vector switch
            foreach (var (key, json) in _vectorLineJson.ToList())
                ExecVectorScript($"setLines({JsonSerializer.Serialize(key)}, {json})");

            // Environment overlay (value boxes + heatmap) for the vector map
            ApplyEnvironmentUi();
            // Diagnostic: confirm the running document actually has the env JS (catches a
            // stale cached map.html) – logs "function/function" when current.
            try
            {
                var probe = await VectorMapView.CoreWebView2.ExecuteScriptAsync(
                    "(typeof setEnvSurface)+'/'+(typeof setEnvBoxes)");
                Services.Logger.Debug($"[Env] js functions present: {probe}");
            }
            catch { }

            // A "Show on map" click that opened the map applies its center now that JS is callable.
            if (_pendingVectorCenter is { } pc)
            {
                _pendingVectorCenter = null;
                ExecVectorScript($"setCenter({pc.Lon.ToString(ci)}, {pc.Lat.ToString(ci)}, {pc.Zoom})");
            }
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"[VectorMap] init script error: {ex.Message}");
        }
    }

    private async void PushMyPositionToVectorMap()
    {
        if (!_vectorMapReady) return;
        try
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            var label = JsonSerializer.Serialize(
                string.IsNullOrEmpty(_activeStationName) ? Loc("StrMapOwnMarker") : _activeStationName);
            await VectorMapView.CoreWebView2.ExecuteScriptAsync(
                $"setMyPosition({OwnLon.ToString(ci)}, {OwnLat.ToString(ci)}, {label})");
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"[VectorMap] setMyPosition error: {ex.Message}");
        }
    }

    // Toggle handler for all overlay checkboxes (overlay key in Tag) – instances
    // live in the settings panel AND the map toolbar popup, kept in sync below
    private void MapOverlayCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_currentSettings is null) return;
        if (sender is not System.Windows.Controls.CheckBox box || box.Tag is not string key) return;

        var active = Services.MapOverlayRegistry.ParseActive(_currentSettings.MapOverlays);
        if (box.IsChecked == true) active.Add(key); else active.Remove(key);
        var csv = string.Join(",", active.OrderBy(k => k));
        if (csv == _currentSettings.MapOverlays) return;

        _currentSettings = _currentSettings with { MapOverlays = csv };
        Services.SettingsService.Save(_currentSettings);
        Services.Logger.Info($"Map overlays changed: [{csv}]");
        PushOverlaysToVectorMap();
        SyncOverlayCheckboxes();
        UpdateMapLegend();      // the legend lists the pictograms of the layers that are on
    }

    /// <summary>Creates one checkbox per registered overlay in the settings panel
    /// and in the map toolbar popup. Adding an overlay = one MapOverlayRegistry entry.</summary>
    private void BuildOverlayPanels()
    {
        foreach (var panel in new[] { VectorOverlaysPanel, MapLayersPopupPanel })
        {
            if (panel == null) continue;
            panel.Children.Clear();
            foreach (var overlay in Services.MapOverlayRegistry.All)
            {
                var text = new TextBlock { FontSize = 12 };
                text.SetResourceReference(TextBlock.TextProperty, overlay.NameResourceKey);
                var cb = new CheckBox { Tag = overlay.Key, Margin = new Thickness(0, 0, 0, 4), Content = text };
                cb.SetResourceReference(FrameworkElement.ToolTipProperty, overlay.NameResourceKey + "Tooltip");
                cb.Checked += MapOverlayCheck_Changed;
                cb.Unchecked += MapOverlayCheck_Changed;
                panel.Children.Add(cb);
            }

            // 3D terrain (raster-dem) — vector-map-only feature, so only in the map popup
            if (panel == MapLayersPopupPanel)
            {
                panel.Children.Add(new Separator { Margin = new Thickness(0, 2, 0, 6) });
                var t3dText = new TextBlock { FontSize = 12 };
                t3dText.SetResourceReference(TextBlock.TextProperty, "StrTerrain3D");
                var t3d = new CheckBox { Tag = Terrain3DKey, Margin = new Thickness(0, 0, 0, 4), Content = t3dText };
                t3d.SetResourceReference(FrameworkElement.ToolTipProperty, "StrTerrain3DTooltip");
                t3d.Checked += Terrain3DCheck_Changed;
                t3d.Unchecked += Terrain3DCheck_Changed;
                panel.Children.Add(t3d);
            }
        }
    }

    private const string Terrain3DKey = "__terrain3d";

    private void Terrain3DCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_currentSettings is null || sender is not System.Windows.Controls.CheckBox box) return;
        bool on = box.IsChecked == true;
        if (on == _currentSettings.Terrain3D) return;
        _currentSettings = _currentSettings with { Terrain3D = on };
        Services.SettingsService.Save(_currentSettings);
        Services.Logger.Info($"[VectorMap] 3D terrain {(on ? "enabled" : "disabled")}");
        PushTerrainToVectorMap();
    }

    /// <summary>Enables/disables the raster-dem terrain (3D + hillshade) on the map
    /// page. The style deliberately carries no terrain block (would force 3D on old
    /// clients) — the client attaches the source at runtime; tiles go through the
    /// regular interceptor, so caching/offline semantics apply like any other tile.</summary>
    private async void PushTerrainToVectorMap()
    {
        if (!_vectorMapReady) return;
        try
        {
            var url = $"https://{Services.VectorTileCacheService.DefaultVectorHost}/terrain/{{z}}/{{x}}/{{y}}";
            await VectorMapView.CoreWebView2.ExecuteScriptAsync(
                $"setTerrainMode({(_currentSettings.Terrain3D ? "true" : "false")}, {JsonSerializer.Serialize(url)})");
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"[VectorMap] setTerrainMode error: {ex.Message}");
        }
    }

    private void SyncOverlayCheckboxes()
    {
        var active = Services.MapOverlayRegistry.ParseActive(_currentSettings?.MapOverlays);
        foreach (var panel in new[] { VectorOverlaysPanel, MapLayersPopupPanel })
        {
            if (panel == null) continue;
            foreach (var cb in panel.Children.OfType<System.Windows.Controls.CheckBox>())
                if (cb.Tag is string key)
                    cb.IsChecked = key == Terrain3DKey
                        ? _currentSettings?.Terrain3D == true
                        : active.Contains(key);            // no-op change -> handler early-returns
        }
    }

    // -- The three buttons of the map toolbar: layers, traceroutes, legend (the same on both maps) --

    /// <summary>Layers: everything that can be switched on the map (neighbour lines, environment data,
    /// extra layers of the vector map).</summary>
    private void MapLayersBtn_Click(object sender, RoutedEventArgs e)
    {
        MapLayersPopup.PlacementTarget = MapLayersBtn;
        MapLayersPopup.IsOpen = !MapLayersPopup.IsOpen;
        // the environment section shows values of this moment (heatmap hint, list of nodes)
        if (MapLayersPopup.IsOpen && _currentSettings?.ShowEnvironmentData == true) RefreshEnvironmentData();
    }

    /// <summary>Traceroutes: load from the database or a file, the list of what is on the map, remove.</summary>
    private void MapTracerouteBtn_Click(object sender, RoutedEventArgs e)
    {
        MapTraceroutePopup.PlacementTarget = MapTracerouteBtn;
        MapTraceroutePopup.IsOpen = !MapTraceroutePopup.IsOpen;
    }

    // ── Legend ──

    private bool _legendLoading;
    private bool _legendThemeHooked;

    /// <summary>The legend button stays down while the legend is shown; the choice is remembered.</summary>
    private void MapLegendBtn_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_legendLoading && _currentSettings != null)
        {
            _currentSettings = _currentSettings with { MapLegendVisible = MapLegendBtn.IsChecked == true };
            try { Services.SettingsService.Save(_currentSettings); }
            catch (Exception ex) { Services.Logger.Error($"[Settings] legend: {ex.Message}"); }
        }
        UpdateMapLegend();
    }

    /// <summary>Sets the button from the settings without writing them back.</summary>
    private void LoadMapLegendState(bool visible)
    {
        if (!_legendThemeHooked)
        {
            _legendThemeHooked = true;
            Theme.Changed += UpdateMapLegend;      // the legend in the vector map page gets its colours from the client
        }
        _legendLoading = true;
        try { MapLegendBtn.IsChecked = visible; }
        finally { _legendLoading = false; }
        UpdateMapLegend();
    }

    private void PlaceMapLegendsForRenderMode() => UpdateMapLegend();

    /// <summary>What the legend has to explain at this moment.</summary>
    private Models.MapLegendState LegendState()
    {
        var routes = new List<(string Color, string Name)>();
        foreach (var kv in _tracerouteLayers)
        {
            string name = _tracerouteNames.TryGetValue(kv.Key, out var given) ? given : kv.Key;
            var color = _tracerouteColors.TryGetValue(kv.Key, out var tc) ? DataColors.FromMap(tc) : DataColors.TraceFallback;
            routes.Add((DataColors.Hex(color), (kv.Key.StartsWith("live_") ? "📡 " : "") + name));
        }
        return new Models.MapLegendState(_showNeighborLines, _neighborColorByAge,
            _currentSettings?.ShowEnvironmentData == true, routes);
    }

    /// <summary>
    /// Draws the legend where the map in use can show it: as a WPF panel on the raster map, inside the
    /// map page on the vector map (over the WebView2 window WPF cannot draw). Both come from the same
    /// description (Models/MapLegend.cs). Called whenever something the legend explains changes.
    /// </summary>
    private void UpdateMapLegend()
    {
        if (MapLegendBtn == null || MapLegendBorder == null) return;
        bool on = MapLegendBtn.IsChecked == true;
        var model = on ? Models.MapLegendModel.Build(LegendState(), Loc) : null;

        if (UseVectorMap)
        {
            MapLegendBorder.Visibility = Visibility.Collapsed;
            PushLegendToVectorMap(model);
        }
        else
        {
            MapLegendBorder.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (model != null) DrawRasterLegend(model);
        }
    }

    private void DrawRasterLegend(Models.MapLegendModel model)
    {
        MapLegendTitle.Text = model.Title;
        MapLegendContent.Children.Clear();
        bool first = true;
        foreach (var section in model.Sections)
        {
            if (!first)
            {
                var rule = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(0, 6, 0, 4) };
                rule.SetResourceReference(Border.BorderBrushProperty, Theme.OverlayStrong);
                MapLegendContent.Children.Add(rule);
            }
            first = false;
            if (!string.IsNullOrEmpty(section.Title))
                MapLegendContent.Children.Add(LegendText(section.Title, Theme.Text, 10, bold: true, new Thickness(0, 4, 0, 2)));

            foreach (var row in section.Rows)
                MapLegendContent.Children.Add(LegendRowElement(row));

            if (!string.IsNullOrEmpty(section.Hint))
            {
                var hint = LegendText(section.Hint, Theme.TextMuted, 9, bold: false, new Thickness(0, 3, 0, 0));
                hint.TextWrapping = TextWrapping.Wrap;
                hint.MaxWidth = 190;
                MapLegendContent.Children.Add(hint);
            }
        }
    }

    private static TextBlock LegendText(string text, string colorKey, double size, bool bold, Thickness margin)
    {
        var block = new TextBlock
        {
            Text = text, FontSize = size, Margin = margin, VerticalAlignment = VerticalAlignment.Center,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            MaxWidth = 190, TextTrimming = TextTrimming.CharacterEllipsis,
        };
        block.SetResourceReference(TextBlock.ForegroundProperty, colorKey);
        return block;
    }

    private static FrameworkElement LegendRowElement(Models.LegendRow row)
    {
        static System.Windows.Media.SolidColorBrush Paint(string? hex) => new(DataColors.FromText(hex ?? DataColors.ScaleNone));

        if (row.Kind == Models.LegendRowKind.Gradient)
        {
            var scale = new System.Windows.Media.LinearGradientBrush { StartPoint = new System.Windows.Point(0, 0), EndPoint = new System.Windows.Point(1, 0) };
            var stops = row.Stops ?? Array.Empty<string>();
            for (int i = 0; i < stops.Count; i++)
                scale.GradientStops.Add(new System.Windows.Media.GradientStop(DataColors.FromText(stops[i]), stops.Count == 1 ? 0 : i / (double)(stops.Count - 1)));
            var labels = new Grid { Width = 130, Margin = new Thickness(0, 2, 0, 0) };
            void Label(string? text, HorizontalAlignment at)
            {
                if (string.IsNullOrEmpty(text)) return;
                var l = LegendText(text, Theme.TextMuted, 9, bold: false, new Thickness(0));
                l.HorizontalAlignment = at;
                labels.Children.Add(l);
            }
            Label(row.Left, HorizontalAlignment.Left);
            Label(row.Middle, HorizontalAlignment.Center);
            Label(row.Right, HorizontalAlignment.Right);
            var block = new StackPanel { Margin = new Thickness(0, 2, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            block.Children.Add(new System.Windows.Shapes.Rectangle { Width = 130, Height = 5, Fill = scale });
            block.Children.Add(labels);
            return block;
        }

        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
        FrameworkElement mark = row.Kind switch
        {
            Models.LegendRowKind.Line => new System.Windows.Shapes.Line
            {
                X1 = 0, Y1 = 5, X2 = 30, Y2 = 5, Width = 30, Height = 10, StrokeThickness = 2, Stroke = Paint(row.Color),
                StrokeDashArray = row.Dash == null ? null : new System.Windows.Media.DoubleCollection(row.Dash),
            },
            Models.LegendRowKind.Pin => new System.Windows.Shapes.Ellipse
            {
                Width = 12, Height = 12, Fill = Paint(row.Color), Stroke = Paint(row.Ring), StrokeThickness = 2,
                Margin = new Thickness(9, 0, 9, 0),
            },
            Models.LegendRowKind.Sample => new Border
            {
                Background = new System.Windows.Media.SolidColorBrush(DataColors.MapLabelHalo), CornerRadius = new CornerRadius(2),
                Padding = new Thickness(3, 0, 3, 0), MinWidth = 30,
                Child = new TextBlock
                {
                    Text = row.Sample ?? "", FontSize = 9, Foreground = new System.Windows.Media.SolidColorBrush(DataColors.MapLabelText),
                    HorizontalAlignment = HorizontalAlignment.Center,
                },
            },
            _ => new System.Windows.Shapes.Ellipse { Width = 9, Height = 9, Fill = Paint(row.Color), Margin = new Thickness(10, 0, 11, 0) },
        };
        mark.VerticalAlignment = VerticalAlignment.Center;
        line.Children.Add(mark);
        line.Children.Add(LegendText(row.Text, Theme.Text, 10, bold: false, new Thickness(6, 0, 0, 0)));
        return line;
    }

    /// <summary>Hands the legend to the page of the vector map (null hides it). The page adds the
    /// pictograms of the extra layers that are switched on: it has their pictures.</summary>
    private void PushLegendToVectorMap(Models.MapLegendModel? model)
    {
        if (!_vectorMapReady) return;
        if (model == null) { ExecVectorScript("setLegend(null)"); return; }

        static string Css(System.Windows.Media.Color c) => string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"rgba({c.R},{c.G},{c.B},{c.A / 255.0:0.###})");
        var active = Services.MapOverlayRegistry.ParseActive(_currentSettings?.MapOverlays);
        var payload = new
        {
            title = model.Title,
            lang = _currentSettings?.Language ?? "de",
            scale = Services.UiScale.Factor,
            hideTip = Loc("StrLegendHideTip"),
            colors = new
            {
                bg = Css(Theme.Color(Theme.Glass)), text = Css(Theme.Color(Theme.Text)),
                muted = Css(Theme.Color(Theme.TextMuted)), rule = Css(Theme.Color(Theme.OverlayStrong)),
                labelBack = Css(DataColors.MapLabelHalo), labelText = Css(DataColors.MapLabelText),
            },
            sections = model.Sections.Select(s => new
            {
                title = s.Title,
                hint = s.Hint,
                rows = s.Rows.Select(r => new
                {
                    kind = r.Kind.ToString().ToLowerInvariant(),
                    text = r.Text, color = r.Color, dash = r.Dash, ring = r.Ring,
                    stops = r.Stops, left = r.Left, middle = r.Middle, right = r.Right, sample = r.Sample,
                }),
            }),
            overlays = Services.MapOverlayRegistry.All.Where(o => active.Contains(o.Key)).Select(o => new
            {
                prefix = o.LayerPrefix,
                title = Loc(o.NameResourceKey),
                zoomHint = string.Format(Loc("StrLegendOverlayZoomHint"), o.MinZoom),
                none = Loc("StrLegendOverlayNone"),
            }),
        };
        ExecVectorScript($"setLegend({JsonSerializer.Serialize(payload)})");
    }

    private async void PushOverlaysToVectorMap()
    {
        if (!_vectorMapReady) return;
        try
        {
            var active = Services.MapOverlayRegistry.ParseActive(_currentSettings.MapOverlays);
            foreach (var overlay in Services.MapOverlayRegistry.All)
            {
                var on = active.Contains(overlay.Key) ? "true" : "false";
                await VectorMapView.CoreWebView2.ExecuteScriptAsync(
                    $"setOverlay({JsonSerializer.Serialize(overlay.LayerPrefix)}, {on})");
            }
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"[VectorMap] setOverlay error: {ex.Message}");
        }
    }

    private void VectorMap_WebResourceRequested(object? sender,
        Microsoft.Web.WebView2.Core.CoreWebView2WebResourceRequestedEventArgs e)
    {
        try
        {
            if (_vectorTileCache == null) return;
            if (!Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var uri)) return;
            if (!_vectorTileCache.IsHandledHost(uri)) return; // meshmap.local assets -> default handling

            var deferral = e.GetDeferral();
            _ = ServeVectorResourceAsync(e, deferral);
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"[VectorMap] Request handler error: {ex.Message}");
        }
    }

    private async Task ServeVectorResourceAsync(
        Microsoft.Web.WebView2.Core.CoreWebView2WebResourceRequestedEventArgs e,
        Microsoft.Web.WebView2.Core.CoreWebView2Deferral deferral)
    {
        try
        {
            var result = await _vectorTileCache!.GetResponseAsync(e.Request.Uri);
            e.Response = VectorMapView.CoreWebView2.Environment.CreateWebResourceResponse(
                result.Body != null ? new MemoryStream(result.Body) : null,
                result.StatusCode, result.ReasonPhrase, result.Headers);
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"[VectorMap] Serve error {e.Request.Uri}: {ex.Message}");
            try
            {
                e.Response = VectorMapView.CoreWebView2.Environment.CreateWebResourceResponse(
                    null, 500, "Internal Error", "");
            }
            catch { }
        }
        finally
        {
            deferral.Complete();
        }
    }

    private void VectorMap_WebMessageReceived(object? sender,
        Microsoft.Web.WebView2.Core.CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var root = doc.RootElement;
            var type = root.TryGetProperty("type", out var t) ? t.GetString() : null;
            switch (type)
            {
                case "ready":
                    Services.Logger.Info("[VectorMap] Style loaded");
                    MapStatusText.Text = "";
                    break;

                case "maperror":
                    var msg = root.TryGetProperty("message", out var m) ? m.GetString() : "unknown";
                    Services.Logger.Error($"[VectorMap] Map error: {msg}");
                    break;

                case "envheat":
                {
                    int pts = root.TryGetProperty("points", out var pEl) && pEl.TryGetInt32(out var pv) ? pv : -1;
                    bool added = root.TryGetProperty("added", out var aEl) && aEl.ValueKind == JsonValueKind.True;
                    Services.Logger.Debug($"[Env] heatmap layer applied: points={pts} added={added}");
                    break;
                }

                case "enverror":
                    Services.Logger.Error($"[Env] JS error ({(root.TryGetProperty("where", out var wEl) ? wEl.GetString() : "?")}): " +
                                              $"{(root.TryGetProperty("msg", out var meEl) ? meEl.GetString() : "?")}");
                    break;

                case "legendclose":
                    MapLegendBtn.IsChecked = false;     // closed with its own button in the map page
                    break;

                case "nodeclick":
                {
                    var node = FindNodeFromMessage(root);
                    if (node != null) OnMapNodeClicked(node, VectorMapView);
                    break;
                }

                case "nodecontext":
                {
                    var node = FindNodeFromMessage(root);
                    if (node != null)
                        ShowMapContextMenu(node, null,
                            node.Latitude ?? 0, node.Longitude ?? 0, VectorMapView);
                    break;
                }

                case "waypointcontext":
                {
                    if (root.TryGetProperty("id", out var wid) && wid.TryGetUInt32(out var waypointId))
                    {
                        var wp = _waypoints.FirstOrDefault(w => w.Id == waypointId);
                        if (wp != null)
                            ShowMapContextMenu(null, wp, wp.Latitude, wp.Longitude, VectorMapView);
                    }
                    break;
                }

                case "mapcontext":
                {
                    if (root.TryGetProperty("lat", out var latEl) && root.TryGetProperty("lon", out var lonEl))
                        ShowMapContextMenu(null, null, latEl.GetDouble(), lonEl.GetDouble(), VectorMapView);
                    break;
                }

                case "lineclick":
                {
                    if (!root.TryGetProperty("props", out var props)) break;
                    if (!props.TryGetProperty("fromId", out var fEl) || !fEl.TryGetUInt32(out var fromId)) break;
                    if (!props.TryGetProperty("toId", out var tEl2) || !tEl2.TryGetUInt32(out var toId)) break;
                    float? snr = props.TryGetProperty("snr", out var sEl) && sEl.ValueKind == JsonValueKind.Number
                        ? (float)sEl.GetDouble() : null;
                    bool isMqtt = props.TryGetProperty("mqtt", out var mEl) && mEl.ValueKind == JsonValueKind.Number && mEl.GetInt32() == 1;
                    bool isUnknown = props.TryGetProperty("unknown", out var uEl) && uEl.ValueKind == JsonValueKind.Number && uEl.GetInt32() == 1;
                    var kind = isMqtt ? TraceSegmentKind.MqttSuspected : isUnknown ? TraceSegmentKind.Unknown : TraceSegmentKind.Rf;
                    ShowTracerouteSegmentPopup(new SegmentHitTarget(new MPoint(0, 0), fromId, toId, snr, kind));
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"[VectorMap] WebMessage error: {ex.Message}");
        }
    }

    private NodeInfo? FindNodeFromMessage(JsonElement root) =>
        root.TryGetProperty("id", out var idEl) && idEl.TryGetUInt32(out var nodeId)
            ? _allNodes.FirstOrDefault(n => n.NodeId == nodeId)
            : null;

    // ── Bridge: pins, waypoints, lines auf die Vektorkarte pushen ────────────

    // Line overlays keyed like the Mapsui layers ("neighbors", traceroute layerKey, "path_<id>").
    // Cached so a raster→vector switch or map reload can restore everything.
    private readonly Dictionary<string, string> _vectorLineJson = new();
    private System.Windows.Threading.DispatcherTimer? _vectorNodePushTimer;

    private async void ExecVectorScript(string script)
    {
        if (!_vectorMapReady) return;
        try { await VectorMapView.CoreWebView2.ExecuteScriptAsync(script); }
        catch (Exception ex) { Services.Logger.Error($"[VectorMap] script error: {ex.Message}"); }
    }

    /// <summary>
    /// Centers whichever map is currently active on a node position. Handles both the
    /// Mapsui raster map (<see cref="_map"/>) and the MapLibre vector map (WebView2) —
    /// the raster-only path used to leave the vector map un-centered on "Show on map".
    /// </summary>
    private void CenterMapOnNode(double lat, double lon)
    {
        var nodePos = SphericalMercator.FromLonLat(lon, lat);
        if (_map != null)
        {
            _map.Navigator.CenterOnAndZoomTo(new MPoint(nodePos.x, nodePos.y), 76.0);
            MapControl.Refresh();
        }
        if (UseVectorMap)
        {
            const int zoom = 12;
            if (_vectorMapReady)
            {
                var ci = System.Globalization.CultureInfo.InvariantCulture;
                ExecVectorScript($"setCenter({lon.ToString(ci)}, {lat.ToString(ci)}, {zoom})");
            }
            else
            {
                // Map tab opened for the first time by this very click — apply once it's ready.
                _pendingVectorCenter = (lon, lat, zoom);
            }
        }
        if (_mapFloat != null)
        {
            if (_mapFloat.WindowState == WindowState.Minimized)
                _mapFloat.WindowState = WindowState.Normal;
            _mapFloat.Activate();
        }
    }

    /// <summary>Right-click the Karte tab header: the tab header is the TabItem, the page content
    /// lives in the TabControl, so this menu does not replace the map's own right-click menu.</summary>
    private void MapOwnWindow_Click(object sender, RoutedEventArgs e)
    {
        if (_mapFloat != null)
        {
            if (_mapFloat.WindowState == WindowState.Minimized)
                _mapFloat.WindowState = WindowState.Normal;
            if (!_mapFloat.IsVisible)
                _mapFloat.Show();
            _mapFloat.Activate();
            return;
        }
        OpenMapWindow();
    }

    private void MapBringBack_Click(object sender, RoutedEventArgs e)
    {
        _mapFloat?.Close();
        MainTabs.SelectedItem = TabItemMap;
    }

    /// <summary>Move the existing map tree (toolbar, Mapsui control, WebView2, legends) into a window.
    /// A second map control would not share markers or click handlers. WebView2 is an HWND child of
    /// this control, so the control itself has to move; it is detached before the window closes so
    /// the HWND is not destroyed with it.</summary>
    private void OpenMapWindow(bool activate = true)
    {
        if (MapTabRoot == null || TabItemMap == null) return;
        // The map tree changes windows: no tooltip may stay open across that (ToolTipGuard).
        Services.ToolTipGuard.DismissOpenToolTips();
        try { MapLayersPopup.IsOpen = false; } catch { }
        try { MapTraceroutePopup.IsOpen = false; } catch { }

        var win = new Window
        {
            Title = Loc("StrTabMap"),
            Owner = this,
            Width = 1100,
            Height = 720,
            MinWidth = 700,
            MinHeight = 450,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        // Same chrome and theme background as the main window: the map toolbar uses theme brushes and
        // would be light text on a white window in dark mode.
        ModernWpf.Controls.Primitives.WindowHelper.SetUseModernWindowStyle(win, true);
        TabItemMap.Content = BuildMapPlaceholder();
        win.Content = MapTabRoot;
        _mapFloat = win;
        win.Closing += MapFloat_Closing;
        WindowPlacement.Apply(win, _currentSettings.MapWindowLeft, _currentSettings.MapWindowTop,
            _currentSettings.MapWindowWidth, _currentSettings.MapWindowHeight, _currentSettings.MapWindowMaximized);
        win.ShowActivated = activate;
        win.Show();
        if (activate)
            win.Activate();
        MarkMapWindowOpen();
        Dispatcher.BeginInvoke(NudgeMapAfterReparent, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private UIElement BuildMapPlaceholder()
    {
        var back = new Button
        {
            Content = Loc("StrMapBringBack"),
            HorizontalAlignment = HorizontalAlignment.Center,
            Padding = new Thickness(14, 6, 14, 6),
            Margin = new Thickness(0, 12, 0, 0),
        };
        back.Click += MapBringBack_Click;
        return new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Children =
            {
                new TextBlock
                {
                    Text = Loc("StrMapInOwnWindow"),
                    FontSize = 14,
                    TextWrapping = TextWrapping.Wrap,
                    TextAlignment = TextAlignment.Center,
                    MaxWidth = 420,
                },
                back,
            },
        };
    }

    private void MapFloat_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (sender is not Window win) return;
        // Same Win32 quirk as the other owned windows: activate the owner before this one is destroyed,
        // or the main window can minimize to the taskbar.
        try { win.Owner?.Activate(); } catch { }
        ReturnMapToTab(win);
        if (ReferenceEquals(_mapFloat, win))
            _mapFloat = null;
    }

    private void ReturnMapToTab(Window win)
    {
        if (_returningMap) return;
        _returningMap = true;
        try
        {
            RememberMapPlacement(win);
            if (!ReferenceEquals(win.Content, MapTabRoot))
                return;
            // An open tooltip of a map control would keep pointing at this window after it is gone and
            // throw on every mouse move (ToolTipGuard). Close it before the tree moves back.
            Services.ToolTipGuard.DismissOpenToolTips();
            win.Content = null;
            TabItemMap.Content = MapTabRoot;
            Dispatcher.BeginInvoke(NudgeMapAfterReparent, System.Windows.Threading.DispatcherPriority.Loaded);
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"Map window return failed: {ex.Message}");
            if (MapTabRoot.Parent == null)
                TabItemMap.Content = MapTabRoot;
        }
        finally
        {
            _returningMap = false;
        }
    }

    private void MarkMapWindowOpen()
    {
        if (_currentSettings.MapWindowOpen) return;
        _currentSettings = _currentSettings with { MapWindowOpen = true };
        try { SettingsService.Save(_currentSettings); }
        catch (Exception ex) { Services.Logger.Error($"Window placement save failed: {ex.Message}"); }
    }

    private void RememberMapPlacement(Window window) =>
        RememberPlacement(window, (s, b) => s with
        {
            MapWindowLeft = b.Left,
            MapWindowTop = b.Top,
            MapWindowWidth = b.Width,
            MapWindowHeight = b.Height,
            MapWindowMaximized = b.Maximized,
            // The owned map window closes with the main window. Keep it open for the next start.
            MapWindowOpen = _closeTeardownStarted && s.MapWindowOpen,
        });

    private void NudgeMapAfterReparent()
    {
        try { MapControl?.Refresh(); } catch { }
        if (_vectorMapReady)
            ExecVectorScript("if (map) map.resize();");
    }

    /// <summary>Removes every node pin from both maps (raster features + vector). Assumes
    /// <c>_allNodes</c> is already cleared so the vector push writes an empty set.</summary>
    private void ClearAllNodePinsFromMap()
    {
        _nodeFeatures.Clear();
        _nodePinPositions.Clear();
        _nodePlace.Clear();
        if (_nodeLayer != null)
        {
            _nodeLayer.Features = _nodeFeatures;
            _nodeLayer.DataHasChanged();
        }
        MapControl?.Refresh();
        PushNodePinsToVectorMap();
        SchedulePrecisionCircles();
    }

    /// <summary>Drops one node's pin (and its neighbour line) from both map backends — used when a node is
    /// deleted from the NodeDB (#103).</summary>
    private void RemoveNodePinFromMap(uint nodeId)
    {
        _nodePinPositions.Remove(nodeId);
        // the pin may be shared with other nodes on the same spot: redraw it for those that stay
        if (_nodePlace.Remove(nodeId, out var place)) RebuildPlacePin(place);
        SchedulePrecisionCircles();
        if (_nodeLayer != null)
        {
            _nodeLayer.Features = _nodeFeatures;
            _nodeLayer.DataHasChanged();
        }
        MapControl?.Refresh();
        if (_showNeighborLines) DrawNeighborLines();
        PushNodePinsToVectorMap();
    }

    private static string CssColor(Mapsui.Styles.Color c) =>
        $"rgba({c.R},{c.G},{c.B},{(c.A / 255.0).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)})";

    // Node colors from settings are "#RRGGBB"; normalize "#AARRGGBB" for CSS
    private static string CssColorFromHex(string? hex, string fallback)
    {
        if (string.IsNullOrEmpty(hex)) return fallback;
        return hex.Length == 9 ? "#" + hex.Substring(3) : hex;
    }

    /// <summary>Debounced full push of all node pins (positions arrive in bursts).</summary>
    private void ScheduleNodePinPushToVectorMap()
    {
        if (!UseVectorMap) return;
        if (_vectorNodePushTimer == null)
        {
            _vectorNodePushTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(500)
            };
            _vectorNodePushTimer.Tick += (_, _) =>
            {
                _vectorNodePushTimer!.Stop();
                PushNodePinsToVectorMap();
            };
        }
        _vectorNodePushTimer.Stop();
        _vectorNodePushTimer.Start();
    }

    private void PushNodePinsToVectorMap()
    {
        if (!_vectorMapReady || !UseVectorMap) return;
        // One pin per spot: nodes on the same coordinates share it (Models.NodeStacks), the click lists them.
        var nodes = Models.NodeStacks.Group(_allNodes)
            .Select(stack => new
            {
                id = stack[0].NodeId,
                lon = stack[0].Longitude!.Value,
                lat = stack[0].Latitude!.Value,
                color = CssColorFromHex(stack[0].ColorHex, DataColors.Hex(DataColors.MapPinDefault)),
                label = Models.NodeStacks.Label(Models.NodeStacks.PinLabel(stack[0]), stack.Count),
                hasEnv = _currentSettings.ShowEnvironmentData && stack.Any(n => _envNodeIds.Contains(n.NodeId))
            })
            .ToList();
        ExecVectorScript($"setNodes({JsonSerializer.Serialize(nodes)})");
    }

    private void PushWaypointsToVectorMap()
    {
        if (!_vectorMapReady || !UseVectorMap) return;
        var wps = _waypoints.Select(wp => new
        {
            id = wp.Id,
            lon = wp.Longitude,
            lat = wp.Latitude,
            label = $"{(wp.Icon > 0 ? char.ConvertFromUtf32((int)wp.Icon) : "📍")} {wp.Name}"
        }).ToList();
        ExecVectorScript($"setWaypoints({JsonSerializer.Serialize(wps)})");
    }

    private void PushVectorLines(string key, object featureCollection)
    {
        var json = JsonSerializer.Serialize(featureCollection);
        _vectorLineJson[key] = json;
        if (_vectorMapReady && UseVectorMap)
            ExecVectorScript($"setLines({JsonSerializer.Serialize(key)}, {json})");
    }

    private void RemoveVectorLines(string key)
    {
        _vectorLineJson.Remove(key);
        if (_vectorMapReady)
            ExecVectorScript($"removeLines({JsonSerializer.Serialize(key)})");
    }

    private static object LineFeature(double lon1, double lat1, double lon2, double lat2, object props) => new
    {
        type = "Feature",
        geometry = new { type = "LineString", coordinates = new[] { new[] { lon1, lat1 }, new[] { lon2, lat2 } } },
        properties = props
    };

    private static object LineFeatureCoords(IEnumerable<double[]> lonLatCoords, object props) => new
    {
        type = "Feature",
        geometry = new { type = "LineString", coordinates = lonLatCoords.ToArray() },
        properties = props
    };

    private static object PointFeatureGeo(double lon, double lat, object props) => new
    {
        type = "Feature",
        geometry = new { type = "Point", coordinates = new[] { lon, lat } },
        properties = props
    };

    private static object PolygonFeatureGeo(IEnumerable<double[]> ringLonLat, object props) => new
    {
        type = "Feature",
        geometry = new { type = "Polygon", coordinates = new[] { ringLonLat.ToArray() } },
        properties = props
    };

    private static object FeatureCollection(List<object> features) =>
        new { type = "FeatureCollection", features };

    /// <summary>Mirrors DrawNeighborLines() onto the vector map.</summary>
    private void PushNeighborLinesToVectorMap()
    {
        var features = new List<object>();
        if (_showNeighborLines && _myNodeId != 0)
        {
            var myNode = _allNodes.FirstOrDefault(n => n.NodeId == _myNodeId);
            double myLat = myNode?.Latitude ?? OwnLat;
            double myLon = myNode?.Longitude ?? OwnLon;

            if (myLat != 0 || myLon != 0)
            {
                var cutoff = _neighborPermanent ? DateTime.MinValue : DateTime.Now - NodeInfo.RfMemory;
                var outlineCss = CssColor(Theme.Map(DataColors.MapLineCasing));

                foreach (var node in _allNodes)
                {
                    if (node.NodeId == _myNodeId) continue;
                    var (heardAt, heardSnr) = NeighborLineEvidence(node);
                    if (!heardAt.HasValue || heardAt < cutoff) continue;
                    if (!node.Latitude.HasValue || !node.Longitude.HasValue) continue;

                    Mapsui.Styles.Color color;
                    if (_neighborColorByAge)
                        color = NeighborColorByAge(heardAt);
                    else
                    {
                        if (!heardSnr.HasValue) continue;
                        color = NeighborColorBySnr(heardSnr);
                    }

                    features.Add(LineFeature(myLon, myLat, node.Longitude.Value, node.Latitude.Value,
                        new { outline = 1, color = outlineCss, width = 4.5 }));
                    features.Add(LineFeature(myLon, myLat, node.Longitude.Value, node.Latitude.Value,
                        new { color = CssColor(color), width = 2.5 }));
                }

                // All RF links between OTHER stations (neighbour info, traceroute) — same as DrawNeighborLines()
                if (_neighborAllLinks)
                {
                    foreach (var (lat0, lon0, lat1, lon1, color) in MeshRfLinkSegments(cutoff))
                    {
                        features.Add(LineFeature(lon0, lat0, lon1, lat1, new { outline = 1, color = outlineCss, width = 4.5 }));
                        features.Add(LineFeature(lon0, lat0, lon1, lat1, new { color = CssColor(color), width = 2.5 }));
                    }
                }
            }
        }

        if (features.Count == 0) RemoveVectorLines("neighbors");
        else PushVectorLines("neighbors", FeatureCollection(features));
    }

    private void UpdateMyPositionPin()
    {
        PushMyPositionToVectorMap();
        _myPosFeatures.Clear();
        var pos = SphericalMercator.FromLonLat(OwnLon, OwnLat);
        var label = string.IsNullOrEmpty(_activeStationName) ? Loc("StrMapOwnMarker") : _activeStationName;
        Services.Logger.Debug($"UpdateMyPositionPin: label='{label}' lat={OwnLat:F6}, lon={OwnLon:F6}");
        var feature = new PointFeature(new MPoint(pos.x, pos.y));
        feature.Styles.Add(new SymbolStyle
        {
            SymbolType = SymbolType.Ellipse,
            Fill = new Mapsui.Styles.Brush(Theme.Map(DataColors.MapOwnPosition)),
            Outline = new Mapsui.Styles.Pen(Theme.Map(DataColors.MapPinOutline), 2),
            SymbolScale = 0.6
        });
        feature.Styles.Add(new LabelStyle
        {
            Text = label,
            Font = new Mapsui.Styles.Font { FontFamily = "Segoe UI Emoji" },
            ForeColor = Theme.Map(DataColors.MapOwnPosition),
            BackColor = new Mapsui.Styles.Brush(Theme.Map(DataColors.MapLabelHaloStrong)),
            HorizontalAlignment = LabelStyle.HorizontalAlignmentEnum.Center,
            VerticalAlignment = LabelStyle.VerticalAlignmentEnum.Top,
            Offset = new Offset(0, -20)
        });
        _myPosFeatures.Add(feature);
        _myPosLayer?.DataHasChanged();
        MapControl.Refresh();
    }

    private void UpdateNodePin(NodeInfo node)
    {
        if (!node.Latitude.HasValue || !node.Longitude.HasValue)
        {
            Services.Logger.Debug($"UpdateNodePin: {node.Id} ({node.ShortName}) – kein GPS, wird übersprungen");
            return;
        }
        Services.Logger.Debug($"UpdateNodePin: {node.Id} ({node.ShortName}) lat={node.Latitude:F6}, lon={node.Longitude:F6}");

        var pos = SphericalMercator.FromLonLat(node.Longitude.Value, node.Latitude.Value);
        var mPoint = new MPoint(pos.x, pos.y);
        _nodePinPositions[node.NodeId] = mPoint;

        // The pin belongs to the spot, not to the node: nodes on the same coordinates share one
        // (Models.NodeStacks). A node that moved leaves its old spot to the others.
        var place = Models.NodeStacks.PlaceOf(node.Latitude.Value, node.Longitude.Value);
        bool moved = _nodePlace.TryGetValue(node.NodeId, out var before) && before != place;
        _nodePlace[node.NodeId] = place;
        if (moved) RebuildPlacePin(before);
        RebuildPlacePin(place, node);

        if (_nodeLayer != null)
        {
            _nodeLayer.Features = _nodeFeatures;
            _nodeLayer.DataHasChanged();
            MapControl.Refresh();
        }
        // Outside the layer guard: in vector-only mode _nodeLayer is null,
        // but neighbor lines still need refreshing (DrawNeighborLines pushes to the vector map)
        if (_showNeighborLines) DrawNeighborLines();
        ScheduleNodePinPushToVectorMap();
        SchedulePrecisionCircles();
    }

    /// <summary>Draws the one pin of a spot anew: colour and name of the node heard last, the number of the
    /// others behind the name. <paramref name="known"/> is a node that belongs to the spot even if the node
    /// list does not hold it yet.</summary>
    private void RebuildPlacePin(Models.NodeStacks.Place place, NodeInfo? known = null)
    {
        _nodeFeatures.RemoveAll(f => f["place"] is Models.NodeStacks.Place p && p == place);

        var members = _allNodes.Where(n => _nodePlace.TryGetValue(n.NodeId, out var p) && p == place).ToList();
        if (known != null && !members.Any(n => n.NodeId == known.NodeId)) members.Add(known);
        var stack = Models.NodeStacks.Ordered(members.Where(n => n.Latitude.HasValue && n.Longitude.HasValue));
        if (stack.Count == 0) return;
        var node = stack[0];

        var pos = SphericalMercator.FromLonLat(node.Longitude!.Value, node.Latitude!.Value);
        var feature = new PointFeature(new MPoint(pos.x, pos.y));
        feature["nodeid"] = node.NodeId;
        feature["place"] = place;

        // Determine pin color
        Mapsui.Styles.Color pinColor = Theme.Map(DataColors.MapPinDefault); // Default
        if (!string.IsNullOrEmpty(node.ColorHex))
        {
            try
            {
                var wpfColor = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(node.ColorHex);
                pinColor = new Mapsui.Styles.Color(wpfColor.R, wpfColor.G, wpfColor.B, wpfColor.A);
            }
            catch
            {
                // Keep default color if conversion fails
            }
        }

        // Green outline signals the node reports environment data (when the feature is on).
        bool hasEnv = _currentSettings.ShowEnvironmentData && stack.Any(n => _envNodeIds.Contains(n.NodeId));
        var outlineColor = Theme.Map(hasEnv ? DataColors.MapPinEnvOutline : DataColors.MapPinOutline);
        feature.Styles.Add(new SymbolStyle
        {
            SymbolType = SymbolType.Ellipse,
            Fill = new Mapsui.Styles.Brush(pinColor),
            Outline = new Mapsui.Styles.Pen(outlineColor, hasEnv ? 3.5 : 2),
            SymbolScale = 0.5
        });

        // Short name with the note; "+3" behind it when three more nodes stand on this spot
        var labelText = Models.NodeStacks.Label(Models.NodeStacks.PinLabel(node), stack.Count);

        feature.Styles.Add(new LabelStyle
        {
            Text = labelText,
            Font = new Mapsui.Styles.Font { FontFamily = "Segoe UI Emoji" },
            ForeColor = Theme.Map(DataColors.MapLabelText),
            BackColor = new Mapsui.Styles.Brush(Theme.Map(DataColors.MapLabelHalo)),
            HorizontalAlignment = LabelStyle.HorizontalAlignmentEnum.Center,
            VerticalAlignment = LabelStyle.VerticalAlignmentEnum.Top,
            Offset = new Offset(0, -20)
        });
        _nodeFeatures.Add(feature);
    }

    private void MapControl_RightClick(object sender, MouseButtonEventArgs e)
    {
        try
        {
            var screenPos = e.GetPosition(MapControl);
            if (MapControl.Map == null) return;
            var worldPos = MapControl.Map.Navigator.Viewport.ScreenToWorld(screenPos.X, screenPos.Y);

            // Hit-Test: Node in der Nähe?
            NodeInfo? hitNode = null;
            double minDist = 20; // Pixel-Schwellwert

            foreach (var (nodeId, pinWorld) in _nodePinPositions)
            {
                var pinScreen = MapControl.Map.Navigator.Viewport.WorldToScreen(pinWorld);
                var dist = Math.Sqrt(Math.Pow(screenPos.X - pinScreen.X, 2) + Math.Pow(screenPos.Y - pinScreen.Y, 2));
                if (dist < minDist)
                {
                    hitNode = _allNodes.FirstOrDefault(n => n.NodeId == nodeId);
                    minDist = dist;
                }
            }

            // Waypoint hit-test
            TelemetryDatabaseService.WaypointEntry? hitWaypoint = null;
            double minWpDist = 30;
            foreach (var (wpId, wpWorld) in _waypointPinPositions)
            {
                var wpScreen = MapControl.Map.Navigator.Viewport.WorldToScreen(wpWorld);
                var dist = Math.Sqrt(Math.Pow(screenPos.X - wpScreen.X, 2) + Math.Pow(screenPos.Y - wpScreen.Y, 2));
                if (dist < minWpDist)
                {
                    hitWaypoint = _waypoints.FirstOrDefault(w => w.Id == wpId);
                    minWpDist = dist;
                }
            }

            var lonLatClick = SphericalMercator.ToLonLat(worldPos.X, worldPos.Y);
            ShowMapContextMenu(hitNode, hitWaypoint, lonLatClick.lat, lonLatClick.lon, MapControl);
            e.Handled = true;
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"ERROR map right-click: {ex.Message}");
        }
    }

    /// <summary>Shared map context menu – used by the raster right-click handler
    /// and the vector map bridge (nodecontext/waypointcontext/mapcontext).</summary>
    private void ShowMapContextMenu(NodeInfo? hitNode,
        TelemetryDatabaseService.WaypointEntry? hitWaypoint,
        double clickLat, double clickLon, UIElement placementTarget, bool chosenFromStack = false)
    {
        try
        {
            // Several nodes on this spot: which one is meant comes first
            if (hitNode != null && hitWaypoint == null && !chosenFromStack
                && ShowNodeStackChooser(hitNode, clickLat, clickLon, placementTarget))
                return;

            var menu = new ContextMenu();

            if (hitNode != null)
            {
                _mapContextMenuNode = hitNode;
                var dmItem = new MenuItem { Header = Loc("StrSendDm") };
                dmItem.Click += (s, ev) => { if (_mapContextMenuNode != null) OpenDmToNode(_mapContextMenuNode); };
                menu.Items.Add(dmItem);

                var infoItem = new MenuItem { Header = Loc("StrNodeInfo") };
                infoItem.Click += (s, ev) => { if (_mapContextMenuNode != null) ShowNodeInfoDialog(_mapContextMenuNode); };
                menu.Items.Add(infoItem);

                menu.Items.Add(new Separator());

                // Color submenu
                var colorMenu = new MenuItem { Header = Loc("StrSetColor") };
                AddNodeColorItems(colorMenu, (s, ev) =>
                {
                    if (_mapContextMenuNode != null && s is MenuItem mi && mi.Tag is string c)
                        SetNodeColorInternal(_mapContextMenuNode, c);
                });

                colorMenu.Items.Add(new Separator());
                var removeColorItem = new MenuItem { Header = Loc("StrRemoveColor") };
                removeColorItem.Click += (s, ev) =>
                {
                    if (_mapContextMenuNode != null)
                        RemoveNodeColorInternal(_mapContextMenuNode);
                };
                colorMenu.Items.Add(removeColorItem);
                menu.Items.Add(colorMenu);

                // Note option
                var noteItem = new MenuItem { Header = Loc("StrEditNote") };
                noteItem.Click += (s, ev) =>
                {
                    if (_mapContextMenuNode != null)
                        EditNodeNoteInternal(_mapContextMenuNode);
                };
                menu.Items.Add(noteItem);

                menu.Items.Add(new Separator());

                // Pin
                var pinItem = new MenuItem { Header = hitNode.IsPinned ? Loc("StrUnpin") : Loc("StrPin") };
                pinItem.Click += (s, ev) =>
                {
                    if (_mapContextMenuNode != null) PinNodeInternal(_mapContextMenuNode);
                };
                menu.Items.Add(pinItem);

                // Path show/hide
                bool pathActive = hitNode != null && _pathLayers.ContainsKey(hitNode.NodeId);
                if (pathActive)
                {
                    var hidePathItem = new MenuItem { Header = Loc("StrHidePath") };
                    hidePathItem.Click += (s, ev) =>
                    {
                        if (_mapContextMenuNode != null) HidePathForNode(_mapContextMenuNode);
                    };
                    menu.Items.Add(hidePathItem);
                }
                else
                {
                    var showPathItem = new MenuItem { Header = Loc("StrShowPath") };
                    showPathItem.Click += (s, ev) =>
                    {
                        if (_mapContextMenuNode != null)
                            ShowPathForNode(_mapContextMenuNode);
                    };
                    menu.Items.Add(showPathItem);
                }

                // Traceroute
                var traceItem = new MenuItem { Header = Loc("StrTraceroute") };
                traceItem.Click += (s, ev) =>
                {
                    if (_mapContextMenuNode != null)
                        OpenTracerouteForNode(_mapContextMenuNode);
                };
                menu.Items.Add(traceItem);

                // Telemetry
                var telItem = new MenuItem { Header = Loc("StrTelemetry") };
                telItem.Click += (s, ev) =>
                {
                    if (_mapContextMenuNode != null)
                        OpenTelemetryForNode(_mapContextMenuNode);
                };
                menu.Items.Add(telItem);

                // Request information submenu
                menu.Items.Add(new Separator());
                var reqMenu = new MenuItem { Header = Loc("StrRequestInfo") };
                foreach (var (key, tag) in InfoRequestMenuEntries)
                {
                    var label = Loc(key);
                    var reqItem = new MenuItem { Header = label, Tag = tag };
                    reqItem.Click += (s, ev) =>
                    {
                        if (_mapContextMenuNode != null && s is MenuItem m && m.Tag is string t)
                            SendInfoRequest(_mapContextMenuNode, t, label);
                    };
                    reqMenu.Items.Add(reqItem);
                }
                menu.Items.Add(reqMenu);
                menu.Items.Add(BuildRequestInfoChannelMenu("map"));
            }
            else if (hitWaypoint != null)
            {
                var wp = hitWaypoint;
                var wpNameItem = new MenuItem { Header = $"📍 {wp.Name}", IsEnabled = false };
                menu.Items.Add(wpNameItem);
                menu.Items.Add(new Separator());
                var deleteWpItem = new MenuItem { Header = Loc("StrDeleteWaypoint") };
                // A waypoint locked to another node is not ours to delete: other clients would ignore the
                // delete while this one had already dropped its copy.
                bool mayModify = _protocolService?.CanModifyWaypoint(wp) != false;
                if (!mayModify)
                {
                    deleteWpItem.IsEnabled = false;
                    menu.Items.Add(new MenuItem { Header = Loc("StrIwWaypointLocked"), IsEnabled = false });
                }
                deleteWpItem.Click += async (s, ev) =>
                {
                    if (!mayModify) return;
                    _waypoints.Remove(wp);
                    _db?.DeleteWaypoint(wp.Id);
                    RefreshWaypointLayer();
                    if (_connectionService?.IsConnected == true)
                    {
                        var deleteWp = wp with { Expire = 1 };
                        await _protocolService.SendWaypointAsync(deleteWp);
                    }
                };
                menu.Items.Add(deleteWpItem);
            }
            else
            {
                var setPosItem = new MenuItem { Header = string.Format(Loc("StrSetMyPosition"), $"{clickLat:F4}", $"{clickLon:F4}") };
                setPosItem.Click += (s, ev) => SetMyPosition(clickLat, clickLon);
                menu.Items.Add(setPosItem);

                menu.Items.Add(new Separator());
                var wpItem = new MenuItem { Header = Loc("StrCreateWaypoint") };
                wpItem.Click += (s, ev) => CreateWaypointAt(clickLat, clickLon);
                menu.Items.Add(wpItem);
            }

            menu.PlacementTarget = placementTarget;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
            menu.IsOpen = true;
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"ERROR map context menu: {ex.Message}");
        }
    }

    /// <summary>
    /// The list "nodes at this location" for a spot that several nodes share (issue #128): every node with
    /// its names and when it was heard, the one heard last on top. Choosing one opens its usual map menu.
    /// False when the node stands alone; then nothing is shown.
    /// </summary>
    private bool ShowNodeStackChooser(NodeInfo hitNode, double clickLat, double clickLon, UIElement placementTarget)
    {
        var stack = Models.NodeStacks.At(hitNode, _allNodes);
        if (stack.Count < 2) return false;

        MapStatusText.Text = string.Format(Loc("StrMapStackHeader"), stack.Count);   // the names are in the list

        var menu = new ContextMenu();
        menu.Items.Add(new MenuItem { Header = string.Format(Loc("StrMapStackHeader"), stack.Count), IsEnabled = false });
        menu.Items.Add(new Separator());
        foreach (var node in stack)
        {
            var captured = node;
            var item = new MenuItem { Header = NodeStackLine(node) };
            // The second menu only after this one has closed, or it closes together with it
            item.Click += (_, _) => Dispatcher.BeginInvoke(
                () => ShowMapContextMenu(captured, null, captured.Latitude ?? clickLat, captured.Longitude ?? clickLon, placementTarget, chosenFromStack: true),
                System.Windows.Threading.DispatcherPriority.Input);
            menu.Items.Add(item);
        }
        menu.PlacementTarget = placementTarget;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        menu.IsOpen = true;
        return true;
    }

    /// <summary>One line of the list: short name, long name, last heard. Underscores doubled, a single one
    /// would be taken as the menu's access key.</summary>
    private static string NodeStackLine(NodeInfo n)
    {
        string shortName = string.IsNullOrEmpty(n.ShortName) ? n.Id : n.ShortName;
        string line = string.IsNullOrEmpty(n.Name) || n.Name == shortName ? shortName : $"{shortName}  ·  {n.Name}";
        if (!string.IsNullOrEmpty(n.LastSeen) && n.LastSeen != "-") line += $"  ·  {n.LastSeen}";
        return line.Replace("_", "__");
    }

    /// <summary>A plain click on a node of the raster map (not a drag): its distance in the status line, or
    /// the list of nodes when several share the spot. The vector map reports the same as "nodeclick".</summary>
    private void MapControl_NodeClick(object sender, MouseButtonEventArgs e)
    {
        try
        {
            if (MapControl.Map == null || _mapPressAt is not { } pressed) return;
            _mapPressAt = null;
            var screenPos = e.GetPosition(MapControl);
            if (Math.Abs(screenPos.X - pressed.X) > 4 || Math.Abs(screenPos.Y - pressed.Y) > 4) return;   // the map was dragged

            NodeInfo? hitNode = null;
            double minDist = 20;
            foreach (var (nodeId, pinWorld) in _nodePinPositions)
            {
                var pinScreen = MapControl.Map.Navigator.Viewport.WorldToScreen(pinWorld);
                var dist = Math.Sqrt(Math.Pow(screenPos.X - pinScreen.X, 2) + Math.Pow(screenPos.Y - pinScreen.Y, 2));
                if (dist < minDist && _allNodes.FirstOrDefault(n => n.NodeId == nodeId) is { } candidate)
                {
                    hitNode = candidate;
                    minDist = dist;
                }
            }
            if (hitNode != null) OnMapNodeClicked(hitNode, MapControl);
        }
        catch (Exception ex) { Services.Logger.Error($"ERROR map node click: {ex.Message}"); }
    }

    private System.Windows.Point? _mapPressAt;

    /// <summary>What a left click on a node does, on both maps.</summary>
    private void OnMapNodeClicked(NodeInfo node, UIElement map)
    {
        if (!node.Latitude.HasValue || !node.Longitude.HasValue) return;
        if (ShowNodeStackChooser(node, node.Latitude.Value, node.Longitude.Value, map)) return;
        var km = HaversineKm(OwnLat, OwnLon, node.Latitude.Value, node.Longitude.Value);
        MapStatusText.Text = string.Format(Loc("StrNodeDistanceStatus"), node.ShortName, node.Id, km, node.LastSeen);
    }

    // Fires on PreviewMouseLeftButtonDown – before Mapsui starts pan tracking.
    // If a segment is hit, mark e.Handled = true so Mapsui never pans the map.
    private void MapControl_LeftClick_Preview(object sender, MouseButtonEventArgs e)
    {
        try
        {
            _mapPressAt = e.GetPosition(MapControl);     // where the button went down: a release on the same spot is a click
            if (MapControl.Map == null || _tracerouteSegmentHits.Count == 0) return;
            var screenPos = e.GetPosition(MapControl);
            var viewport = MapControl.Map.Navigator.Viewport;
            var worldClick = viewport.ScreenToWorld(screenPos.X, screenPos.Y);
            double thresholdWorld = 35.0 * viewport.Resolution;

            SegmentHitTarget? hitSeg = null;
            double minD = double.MaxValue;
            foreach (var segs in _tracerouteSegmentHits.Values)
                foreach (var seg in segs)
                {
                    var dx = worldClick.X - seg.Midpoint.X;
                    var dy = worldClick.Y - seg.Midpoint.Y;
                    var d = Math.Sqrt(dx * dx + dy * dy);
                    if (d < thresholdWorld && d < minD) { hitSeg = seg; minD = d; }
                }

            if (hitSeg != null)
            {
                e.Handled = true; // Prevent Mapsui from starting pan
                _mapPressAt = null; // the click belongs to the segment, not to a node next to it
                ShowTracerouteSegmentPopup(hitSeg);
            }
        }
        catch (Exception ex) { Services.Logger.Error($"ERROR map preview click: {ex.Message}"); }
    }

    // MouseMove: change cursor and show status info when hovering near a segment
    private void MapControl_MouseMoveSegmentHover(object sender, MouseEventArgs e)
    {
        try
        {
            if (MapControl.Map == null || _tracerouteSegmentHits.Count == 0)
            {
                MapControl.Cursor = Cursors.Arrow;
                return;
            }
            var screenPos = e.GetPosition(MapControl);
            var viewport = MapControl.Map.Navigator.Viewport;
            var worldPos = viewport.ScreenToWorld(screenPos.X, screenPos.Y);
            double thresholdWorld = 28.0 * viewport.Resolution;

            foreach (var segs in _tracerouteSegmentHits.Values)
                foreach (var seg in segs)
                {
                    var dx = worldPos.X - seg.Midpoint.X;
                    var dy = worldPos.Y - seg.Midpoint.Y;
                    if (Math.Sqrt(dx * dx + dy * dy) < thresholdWorld)
                    {
                        MapControl.Cursor = Cursors.Hand;
                        string snrInfo = seg.CurrentSnr.HasValue ? $" | SNR: {seg.CurrentSnr.Value:F1} dB" : "";
                        string type = seg.Kind switch
                        {
                            TraceSegmentKind.Rf      => "LoRa",
                            TraceSegmentKind.Unknown => Loc("StrTrSegUnknown"),
                            _                        => Loc("StrTrSegMqtt"),
                        };
                        string from = seg.FromId == _myNodeId ? Loc("StrMe") : (_allNodes.FirstOrDefault(n => n.NodeId == seg.FromId)?.ShortName ?? $"!{seg.FromId:x4}");
                        string to   = seg.ToId   == _myNodeId ? Loc("StrMe") : (_allNodes.FirstOrDefault(n => n.NodeId == seg.ToId  )?.ShortName ?? $"!{seg.ToId  :x4}");
                        MapStatusText.Text = $"{type}: {from} → {to}{snrInfo} — {Loc("StrLegendSnrHint")}";
                        return;
                    }
                }
            MapControl.Cursor = Cursors.Arrow;
        }
        catch { }
    }

    private void ShowTracerouteSegmentPopup(SegmentHitTarget seg)
    {
        string NodeLabel(uint id)
        {
            if (id == _myNodeId) return Loc("StrMe");
            var n = _allNodes.FirstOrDefault(x => x.NodeId == id);
            return n?.ShortName is { Length: > 0 } s ? s : $"!{id:x4}";
        }

        string fromLabel = NodeLabel(seg.FromId);
        string toLabel   = NodeLabel(seg.ToId);
        string header = seg.Kind switch
        {
            TraceSegmentKind.Rf      => $"{fromLabel} → {toLabel}",
            TraceSegmentKind.Unknown => $"{fromLabel} → {toLabel} ({Loc("StrTrSegUnknown")})",
            _                        => $"{fromLabel} → {toLabel} ({Loc("StrTrSegMqtt")})",
        };

        var sb = new System.Text.StringBuilder(header);

        if (seg.Kind == TraceSegmentKind.Rf && _db != null)
        {
            if (seg.CurrentSnr.HasValue)
                sb.Append($" | {Loc("StrTrSegNow")}: {seg.CurrentSnr.Value:F1} dB");

            var stats = _db.GetSegmentSnrStats(seg.FromId, seg.ToId, days: 30);
            if (stats != null)
                sb.Append($" | {Loc("StrTrSeg30d")}: {stats.Min:F1}/{stats.Avg:F1}/{stats.Max:F1} dB ({stats.Count}×)");

            // T6: Open SNR chart popup
            var points = _db.GetSegmentSnrTimeSeries(seg.FromId, seg.ToId, days: 30);
            var win = new SegmentSnrWindow(fromLabel, toLabel, points, stats,
                OwnLat, OwnLon)
            { Owner = this };
            win.Show();
            win.Activate();
        }

        MapStatusText.Text = sb.ToString();
    }

    private static double HaversineKm(double lat1, double lon1, double lat2, double lon2)
    {
        const double R = 6371.0;
        var dLat = (lat2 - lat1) * Math.PI / 180;
        var dLon = (lon2 - lon1) * Math.PI / 180;
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
              + Math.Cos(lat1 * Math.PI / 180) * Math.Cos(lat2 * Math.PI / 180)
              * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return R * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
    }

    private void SetMyPosition(double lat, double lon)
    {
        _currentSettings = _currentSettings with { MyLatitude = lat, MyLongitude = lon };
        SettingsService.Save(_currentSettings);
        RefreshOwnPositionDependents(force: true);
        Services.Logger.Info($"Eigener Standort gesetzt: {lat:F6}, {lon:F6}");
    }

    private void OpenDmToNode(NodeInfo node)
    {
        // A node that says it takes no direct messages: ask first (MainWindow.MessageExtras.cs)
        if (!ConfirmDmToUnmessagable(node.NodeId)) return;

        // Inline (WhatsApp-style) mode: open the DM in the main overview instead of a window.
        if (DmInline)
        {
            OpenInlineDm(node.NodeId, node.Name, node.ColorHex);
            return;
        }
        var win = EnsureDmWindow();
        if (!win.IsVisible)
            win.Show();
        win.Activate();
        win.OpenChatWithNode(node.NodeId, node.Name, node.ColorHex);
    }

    /// <summary>Open (or create) an inline DM conversation and show it in the Messages overview tab.</summary>
    private void OpenInlineDm(uint nodeId, string name, string color)
    {
        if (nodeId == 0 || nodeId == _myNodeId) return;
        UnhideDmSidebar(nodeId);
        var dm = GetOrCreateDmItem(nodeId, name, color);
        MainTabs.SelectedIndex = 0;                    // Messages tab
        bool alreadyOpen = _currentDmPartner == nodeId;
        DmList.SelectedItem = dm;                       // fires DmList_SelectionChanged → shows the chat
        if (alreadyOpen) DmList_SelectionChanged(DmList, null!);  // force reload if it was already selected
    }

    private void ShowNodeInfoDialog(NodeInfo node)
    {
        DateTime? firstSeen = null;
        try { firstSeen = _db?.GetFirstSeen(node.NodeId); } catch { /* non-critical */ }
        var win = new NodeInfoWindow(node, firstSeen, ClientPosition(),
            () => SendInfoRequest(node.NodeId, node.Name, "Position", Loc("StrReqPosition")))
        { Owner = this };

        void OnNode(object? sender, NodeInfo updated)
        {
            if (updated.NodeId != node.NodeId && updated.NodeId != _myNodeId) return;
            win.Dispatcher.BeginInvoke(() =>
            {
                if (!win.IsLoaded) return;
                var current = _allNodes.FirstOrDefault(n => n.NodeId == node.NodeId) ?? updated;
                win.ApplyPosition(current, ClientPosition());
            });
        }

        if (_protocolService != null)
            _protocolService.NodeInfoReceived += OnNode;
        try { win.ShowDialog(); }
        finally
        {
            if (_protocolService != null)
                _protocolService.NodeInfoReceived -= OnNode;
        }
    }

    /// <summary>Position of this client as chosen in the settings (see <see cref="OwnPosition"/>).
    /// (0, 0) is treated as unknown, the same as the map.</summary>
    private (double Lat, double Lon)? ClientPosition()
    {
        var (lat, lon) = OwnPosition;
        return lat != 0 || lon != 0 ? (lat, lon) : null;
    }

    /// <summary>
    /// "Here" for the map pin, distances, bearings and day/night (#107). Source "client": the position
    /// set on the map. Source "node": the connected node's own position (GPS or fixed position) while it
    /// reports one, otherwise the client position again.
    /// </summary>
    private (double Lat, double Lon) OwnPosition
    {
        get
        {
            uint me = _currentSettings.OwnPositionSource == "node" ? MyNodeIdOrLive : 0;
            if (me != 0)
            {
                var mine = _allNodes.FirstOrDefault(n => n.NodeId == me);
                if (mine?.Latitude is double lat && mine.Longitude is double lon && (lat != 0 || lon != 0))
                    return (lat, lon);
            }
            return (_currentSettings.MyLatitude, _currentSettings.MyLongitude);
        }
    }

    private double OwnLat => OwnPosition.Lat;
    private double OwnLon => OwnPosition.Lon;
    private (double Lat, double Lon) _appliedOwnPosition = (double.NaN, double.NaN);

    /// <summary>Moves everything that hangs on "here" after the source or the node's position changed:
    /// the pin, the day/night reference and the distance column.</summary>
    private void RefreshOwnPositionDependents(bool force = false)
    {
        var now = OwnPosition;
        if (!force && now == _appliedOwnPosition) return;
        _appliedOwnPosition = now;
        try
        {
            if (_db != null) { _db.Latitude = now.Lat; _db.Longitude = now.Lon; }
            UpdateMyPositionPin();
            foreach (var n in _allNodes)
                if (n.Latitude is double lat && n.Longitude is double lon)
                    n.Distance = FormatDistance(CalculateDistance(now.Lat, now.Lon, lat, lon));
            ApplyNodeSortAndFilterCore();
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"Own position refresh failed: {ex.Message}");
        }
    }

    private void OwnPositionSource_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressDirtyTracking) return;   // LoadSettings is filling the box
        _currentSettings = _currentSettings with
        {
            OwnPositionSource = OwnPositionFromNodeCheckBox.IsChecked == true ? "node" : "client",
        };
        try { SettingsService.Save(_currentSettings); } catch { }
        RefreshOwnPositionDependents(force: true);
    }

    private void DownloadTiles_Click(object sender, RoutedEventArgs e)
    {
        var source = _currentSettings.MapSource;

        // The custom "Tile-Server URL" field is honoured ONLY in custom mode – and
        // there the (possibly unsaved) textbox value wins, so the user can download
        // without saving first. Every other mode downloads from its own server, so
        // the source dropdown (osm/topo/dark) decides, not the URL field.
        string url;
        if (_currentSettings.MapMode == "online-custom")
            url = string.IsNullOrWhiteSpace(TileServerUrlTextBox.Text)
                ? GetUrlForSource(source)
                : TileServerUrlTextBox.Text.Trim();
        else
            url = GetActiveTileUrl(source);

        switch (source)
        {
            case "osm":     TileDownloaderService.OSMTileUrl     = url; break;
            case "osmtopo": TileDownloaderService.OSMTopoTileUrl = url; break;
            case "osmdark": TileDownloaderService.OSMDarkTileUrl = url; break;
        }

        var win = new TileDownloaderWindow(source) { Owner = this };
        win.ShowDialog();
        // Nach Download: Map-Status aktualisieren
        UpdateMapTileStatus();
    }

    private void DownloadVectorTiles_Click(object sender, RoutedEventArgs e)
    {
        var win = new VectorTileDownloaderWindow(_currentSettings) { Owner = this };
        win.ShowDialog();
        UpdateMapTileStatus();
    }

    private void UpdateMapTileStatus()
    {
        if (_currentSettings.MapMode is "online-own" or "online-osm" or "online-custom")
        {
            MapStatusText.Text = "";
            return;
        }

        if (UseVectorMap)
        {
            // Offline vector: usable once something was cached (lazy cache or future downloader)
            var vectorDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "vectortiles");
            var hasData = Directory.Exists(vectorDir) && Directory.EnumerateDirectories(vectorDir)
                .Any(d => !Path.GetFileName(d).StartsWith("_"));
            MapStatusText.Text = hasData ? "" : Loc("StrNoVectorTiles");
            return;
        }

        var tileDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "maptiles");
        var sourceTileDir = Path.Combine(tileDir, _currentSettings.MapSource);
        MapStatusText.Text = Directory.Exists(sourceTileDir) && Directory.EnumerateFiles(sourceTileDir, "*.png", SearchOption.AllDirectories).Any()
            ? "" : Loc("StrNoTiles");
    }

    private void MapSourceComboBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (MapSourceComboBox.SelectedItem is not System.Windows.Controls.ComboBoxItem item)
            return;

        var newSource = item.Tag as string ?? "osm";
        if (newSource == _currentSettings.MapSource)
            return;  // Keine Änderung

        // Update URL TextBoxes to show the URLs for the selected map source. The boxes are filled by the
        // program here, not edited: that is no unsaved change.
        bool wasSuppressed = _suppressDirtyTracking;
        _suppressDirtyTracking = true;
        try
        {
            TileServerUrlTextBox.Text = newSource switch
            {
                "osm" => _currentSettings.OSMTileUrl,
                "osmtopo" => _currentSettings.OSMTopoTileUrl,
                "osmdark" => _currentSettings.OSMDarkTileUrl,
                _ => _currentSettings.OSMTileUrl
            };
            VectorStyleUrlTextBox.Text = newSource switch
            {
                "osmtopo" => _currentSettings.VectorStyleTopoUrl,
                "osmdark" => _currentSettings.VectorStyleDarkUrl,
                _ => _currentSettings.VectorStyleOsmUrl
            };
        }
        finally { _suppressDirtyTracking = wasSuppressed; }

        // Settings aktualisieren
        _currentSettings = _currentSettings with { MapSource = newSource };
        Services.SettingsService.Save(_currentSettings);
        Services.Logger.Info($"Map source changed to: {newSource}");

        // Karte neu laden mit neuer Quelle
        InitializeMap();
        UpdateMapTileStatus();
    }

    private void MapModeRadio_Changed(object sender, RoutedEventArgs e)
    {
        // Guard: RadioButton fires Checked during initial binding before _currentSettings is fully populated
        if (_currentSettings is null) return;

        var mode = MapModeOnlineOsmRadio?.IsChecked    == true ? "online-osm"
                 : MapModeOnlineOwnRadio?.IsChecked    == true ? "online-own"
                 : MapModeOnlineCustomRadio?.IsChecked == true ? "online-custom"
                 : "offline";

        if (mode == _currentSettings.MapMode) return;

        // Custom mode must not point at public OSM/OpenTopo servers (tile usage policy)
        if (mode == "online-custom" &&
            (Services.TileDownloaderService.IsPublicTileServer(_currentSettings.OSMTileUrl) ||
             Services.TileDownloaderService.IsPublicTileServer(_currentSettings.OSMTopoTileUrl) ||
             Services.TileDownloaderService.IsPublicTileServer(_currentSettings.OSMDarkTileUrl)))
        {
            MessageBox.Show(Loc("StrCustomTileServerPublicBlocked"), Loc("StrMapModeOnlineCustom"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            // Revert the radio selection to the previous mode
            MapModeOfflineRadio.IsChecked      = _currentSettings.MapMode is not ("online-own" or "online-osm");
            MapModeOnlineOwnRadio.IsChecked    = _currentSettings.MapMode == "online-own";
            MapModeOnlineOsmRadio.IsChecked    = _currentSettings.MapMode == "online-osm";
            MapModeOnlineCustomRadio.IsChecked = false;
            return;
        }

        // OSM mode forces standard map
        var newSource = (mode == "online-osm") ? "osm" : _currentSettings.MapSource;
        if (newSource != _currentSettings.MapSource)
        {
            foreach (System.Windows.Controls.ComboBoxItem item in MapSourceComboBox.Items)
            {
                if ((item.Tag as string) == "osm")
                {
                    MapSourceComboBox.SelectedItem = item;
                    break;
                }
            }
        }

        _currentSettings = _currentSettings with { MapMode = mode, MapSource = newSource };
        Services.SettingsService.Save(_currentSettings);
        Services.Logger.Info($"Map mode changed to: {mode}");

        ApplyMapModeUi(mode);
        InitializeMap();
        UpdateMapTileStatus();
    }

    private void ApplyMapModeUi(string mode)
    {
        if (OsmWarnBorder is null) return; // Called before XAML is loaded

        var isOsm     = mode == "online-osm";
        var isOffline = mode is not ("online-own" or "online-osm" or "online-custom");
        var isVector  = _currentSettings?.MapRenderMode == "vector";

        OsmWarnBorder.Visibility        = isOsm     ? Visibility.Visible   : Visibility.Collapsed;
        MapSourceLockedHint.Visibility  = isOsm && !isVector ? Visibility.Visible : Visibility.Collapsed;
        TileServerPanel.Visibility      = !isOsm && !isVector ? Visibility.Visible : Visibility.Collapsed;
        VectorStylePanel.Visibility     = isVector && mode == "online-custom" ? Visibility.Visible : Visibility.Collapsed;
        // Vector offline packages get their own downloader in a later step
        TileDownloadPanel.Visibility    = isOffline && !isVector ? Visibility.Visible : Visibility.Collapsed;
        VectorPreviewHintBorder.Visibility = isVector ? Visibility.Visible : Visibility.Collapsed;
        VectorOsmFallbackHint.Visibility   = isVector && isOsm ? Visibility.Visible : Visibility.Collapsed;
        VectorOverlaysTitle.Visibility  = isVector ? Visibility.Visible : Visibility.Collapsed;
        VectorOverlaysHint.Visibility   = isVector ? Visibility.Visible : Visibility.Collapsed;
        VectorOverlaysPanel.Visibility  = isVector ? Visibility.Visible : Visibility.Collapsed;
        VectorDownloadPanel.Visibility  = isVector && !isOsm ? Visibility.Visible : Visibility.Collapsed;
        MapSourceComboBox.IsEnabled     = !isOsm;
    }

    private void MapRenderModeRadio_Changed(object sender, RoutedEventArgs e)
    {
        // Guard: RadioButton fires Checked during initial binding before settings are loaded
        if (_currentSettings is null) return;

        var mode = MapRenderVectorRadio?.IsChecked == true ? "vector" : "raster";
        if (mode == _currentSettings.MapRenderMode) return;

        _currentSettings = _currentSettings with { MapRenderMode = mode };
        Services.SettingsService.Save(_currentSettings);
        Services.Logger.Info($"Map render mode changed to: {mode}");

        ApplyMapModeUi(_currentSettings.MapMode);
        InitializeMap();
        UpdateMapTileStatus();
    }

    private async void ImportTilesFromZip_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = Loc("StrZipPickTitle"),
            Filter = Loc("StrZipPickFilter"),
            CheckFileExists = true
        };

        if (dialog.ShowDialog() != true)
            return;

        var tileDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "maptiles");
        var win = new ZipImportWindow { Owner = this };
        win.Show();

        await win.ImportFromZipAsync(dialog.FileName, tileDir);

        // Map-Status aktualisieren
        UpdateMapTileStatus();
    }

    private void TDeckMapBtn_Click(object sender, RoutedEventArgs e)
    {
        var wizard = new TDeckWizardWindow { Owner = this };
        wizard.ShowDialog();
    }

    private void TDeckExportBtn_Click(object sender, RoutedEventArgs e)
    {
        var exportWin = new TDeckExportWindow { Owner = this };
        exportWin.ShowDialog();
    }

    private void MapZoomIn_Click(object sender, RoutedEventArgs e)
    {
        if (UseVectorMap) { ExecVectorScript("zoomIn()"); return; }
        if (_map != null)
        {
            var res = _map.Navigator.Viewport.Resolution;
            _map.Navigator.ZoomTo(res / 2);
            MapControl.Refresh();
        }
    }

    private void MapZoomOut_Click(object sender, RoutedEventArgs e)
    {
        if (UseVectorMap) { ExecVectorScript("zoomOut()"); return; }
        if (_map != null)
        {
            var res = _map.Navigator.Viewport.Resolution;
            _map.Navigator.ZoomTo(res * 2);
            MapControl.Refresh();
        }
    }

    private void Hyperlink_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = e.Uri.AbsoluteUri,
            UseShellExecute = true
        });
        e.Handled = true;
    }

    // LocalFileTileProvider moved to Services/LocalFileTileProvider.cs

    #endregion
}
