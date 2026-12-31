using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using Mapsui.Layers;
using Mapsui.Nts;
using Mapsui.Styles;
using MeshhessenClient.Services;

namespace MeshhessenClient;

/// <summary>
/// Map layer "precision circles" (off unless switched on in the layer menu): for a node that shares its
/// position with reduced accuracy, the area it may really be in. Drawn the same on the raster and on the
/// vector map: a thin outline and a very light fill in a muted colour, below the pins and their labels.
/// The computation is <see cref="PrecisionCircles"/>.
/// </summary>
public partial class MainWindow
{
    private MemoryLayer? _precisionLayer;
    private readonly List<Mapsui.IFeature> _precisionFeatures = new();
    private DispatcherTimer? _precisionTimer;

    /// <summary>The raster map's layer for the circles; added below the neighbour lines and the pins.</summary>
    private MemoryLayer CreatePrecisionLayer()
    {
        _precisionLayer = new MemoryLayer("PrecisionCircles") { Features = _precisionFeatures, Style = null };
        return _precisionLayer;
    }

    /// <summary>A node the node filters hide gets no circle: an ignored node, unless ignored ones are shown.</summary>
    private bool HiddenFromPrecisionCircles(Models.NodeInfo node) => node.IsIgnored && !_nodeFilterShowIgnored;

    /// <summary>Positions arrive in bursts: redraw once they have settled.</summary>
    private void SchedulePrecisionCircles()
    {
        if (_currentSettings?.MapPrecisionCircles != true && _precisionFeatures.Count == 0) return;
        if (_precisionTimer == null)
        {
            _precisionTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            _precisionTimer.Tick += (_, _) =>
            {
                _precisionTimer!.Stop();
                DrawPrecisionCircles();
            };
        }
        _precisionTimer.Stop();
        _precisionTimer.Start();
    }

    private void DrawPrecisionCircles()
    {
        try
        {
            bool on = _currentSettings?.MapPrecisionCircles == true;
            var groups = PrecisionCircles.Groups(PrecisionCircles.For(_allNodes, on, HiddenFromPrecisionCircles));

            // Raster map
            _precisionFeatures.Clear();
            var line = Theme.Map(DataColors.MapPrecisionLine);
            var fill = Theme.Map(DataColors.MapPrecisionFill);
            foreach (var group in groups)
            {
                var area = new GeometryFeature(group.Fill);
                area.Styles.Add(new VectorStyle
                {
                    Fill = new Mapsui.Styles.Brush(fill),
                    Outline = null,
                    Line = null,
                    MaxVisible = group.MaxResolution,        // not drawn while it would be a few pixels wide
                });
                _precisionFeatures.Add(area);
                foreach (var outline in group.Outlines)
                {
                    var ring = new GeometryFeature(outline);
                    ring.Styles.Add(new VectorStyle { Line = new Mapsui.Styles.Pen(line, 1), MaxVisible = group.MaxResolution });
                    _precisionFeatures.Add(ring);
                }
            }
            if (_precisionLayer != null)
            {
                _precisionLayer.Features = _precisionFeatures;
                _precisionLayer.DataHasChanged();
                MapControl?.Refresh();
            }

            // Vector map: the page gets the colours with the data and draws the same picture
            if (_vectorMapReady && UseVectorMap)
            {
                var payload = PrecisionCircles.VectorPayload(groups, CssColor(line), CssColor(fill));
                ExecVectorScript($"setPrecisionCircles({JsonSerializer.Serialize(payload)})");
            }
        }
        catch (Exception ex)
        {
            Logger.Error($"[Map] precision circles: {ex.Message}");
        }
    }

    private void PrecisionCircles_Changed(object sender, RoutedEventArgs e)
    {
        // Not while LoadSettings sets the box
        if (!MaySaveSetting || PrecisionCirclesCheckBox == null) return;
        bool on = PrecisionCirclesCheckBox.IsChecked == true;
        if (on == _currentSettings.MapPrecisionCircles) return;
        _currentSettings = _currentSettings with { MapPrecisionCircles = on };
        SettingsService.Save(_currentSettings);
        DrawPrecisionCircles();
    }
}
