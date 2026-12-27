using System.Windows;
using MeshhessenClient.Services;
using OxyPlot;
using OxyPlot.Annotations;
using OxyPlot.Axes;
using OxyPlot.Series;

namespace MeshhessenClient;

public partial class SegmentSnrWindow : Window
{
    private static string Loc(string key) => Application.Current?.Resources[key] as string ?? key;

    private readonly List<TelemetryDatabaseService.SegmentSnrPoint> _points;
    private readonly double _myLat, _myLon;

    public SegmentSnrWindow(
        string fromLabel,
        string toLabel,
        List<TelemetryDatabaseService.SegmentSnrPoint> points,
        TelemetryDatabaseService.SegmentSnrStats? stats,
        double myLat,
        double myLon)
    {
        InitializeComponent();
        _points = points;
        _myLat  = myLat;
        _myLon  = myLon;

        TitleText.Text = $"SNR: {fromLabel} → {toLabel}";

        if (points.Count == 0)
        {
            StatusText.Text = Loc("StrSegSnrNoData");
            return;
        }

        BuildPlot();
        // The chart is drawn with the colours of the moment: draw it again when the colour scheme changes
        Theme.Changed += BuildPlot;
        Closed += (_, _) => Theme.Changed -= BuildPlot;

        // Status line with stats
        if (stats != null)
            StatusText.Text = string.Format(Loc("StrSegSnrStats"), points.Count, stats.Min, stats.Avg, stats.Max);
        else
            StatusText.Text = string.Format(Loc("StrSegSnrCount"), points.Count);
    }

    private void BuildPlot()
    {
        var points = _points;
        double myLat = _myLat, myLon = _myLon;

        // Chart chrome in the colours of the scheme; night bands and the SNR line are data colours
        var oxyText  = Theme.Oxy(Theme.TextMuted);
        var oxyLine  = Theme.Oxy(Theme.BorderStrong);
        var oxyGrid  = Theme.Oxy(Theme.Overlay);
        var oxyNight = Theme.Oxy(DataColors.NightBand);
        var oxySnr   = Theme.Oxy(DataColors.ChartSeriesOn(Theme.Color(Theme.Bg), 0));

        var model = new PlotModel
        {
            Background          = OxyColors.Transparent,
            PlotAreaBorderColor = oxyLine,
        };

        // X axis: time
        var xAxis = new DateTimeAxis
        {
            Position           = AxisPosition.Bottom,
            StringFormat       = "dd.MM HH:mm",
            MajorGridlineStyle = LineStyle.Dot,
            MajorGridlineColor = oxyGrid,
            TextColor          = oxyText,
            TicklineColor      = oxyLine,
        };
        model.Axes.Add(xAxis);

        var yAxis = new LinearAxis
        {
            Position           = AxisPosition.Left,
            Title              = "SNR (dB)",
            MajorGridlineStyle = LineStyle.Dot,
            MajorGridlineColor = oxyGrid,
            TextColor          = oxyText,
            TicklineColor      = oxyLine,
            TitleColor         = oxyText,
        };
        model.Axes.Add(yAxis);

        // Add night-time shading bands using SunriseSunsetService
        if (myLat != 0 || myLon != 0)
        {
            var minDate = points.Min(p => p.Timestamp).Date;
            var maxDate = points.Max(p => p.Timestamp).Date.AddDays(1);
            for (var d = minDate; d < maxDate; d = d.AddDays(1))
            {
                var (sr, ss) = SunriseSunsetService.GetSunriseSunset(myLat, myLon, d);
                // Night before sunrise
                var nightStart = DateTimeAxis.ToDouble(d);
                var sunriseD   = DateTimeAxis.ToDouble(d.Add(sr));
                model.Annotations.Add(new RectangleAnnotation
                {
                    MinimumX   = nightStart,
                    MaximumX   = sunriseD,
                    Fill       = oxyNight,
                    Layer      = AnnotationLayer.BelowSeries,
                });
                // Night after sunset
                var sunsetD  = DateTimeAxis.ToDouble(d.Add(ss));
                var nightEnd = DateTimeAxis.ToDouble(d.AddDays(1));
                model.Annotations.Add(new RectangleAnnotation
                {
                    MinimumX   = sunsetD,
                    MaximumX   = nightEnd,
                    Fill       = oxyNight,
                    Layer      = AnnotationLayer.BelowSeries,
                });
            }
        }

        // Main SNR line series
        var series = new LineSeries
        {
            Title           = "SNR",
            Color           = oxySnr,
            StrokeThickness = 1.8,
            MarkerType      = points.Count < 200 ? MarkerType.Circle : MarkerType.None,
            MarkerSize      = 3,
            MarkerFill      = oxySnr,
        };
        foreach (var pt in points)
            series.Points.Add(DateTimeAxis.CreateDataPoint(pt.Timestamp, pt.Snr));
        model.Series.Add(series);

        Plot.Model = model;
    }
}
