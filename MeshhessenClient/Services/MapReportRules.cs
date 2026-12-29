namespace MeshhessenClient.Services;

/// <summary>
/// The MQTT map report as the firmware treats it (<c>MQTT::perhapsReportToMap</c>). Two switches have to be
/// on before a node publishes anything: <c>map_reporting_enabled</c> and, since firmware 2.6.8, the consent
/// <c>map_report_settings.should_report_location</c>. The client used to set only the first one, so a node
/// configured here never appeared on a map although "map reporting" was ticked.
/// </summary>
public static class MapReportRules
{
    /// <summary>The firmware accepts 12 to 15 bits and replaces anything else by 14 without saying so.</summary>
    public const uint MinPrecision = 12, MaxPrecision = 15, DefaultPrecision = 14;

    /// <summary>One report per hour at most; a smaller value is raised by the firmware.</summary>
    public const uint MinIntervalSecs = 3600;

    /// <summary>The intervals offered, in seconds: 1 h to 3 days.</summary>
    public static readonly uint[] IntervalChoices =
        { 3600, 7200, 10800, 14400, 21600, 43200, 64800, 86400, 129600, 172800, 259200 };

    /// <summary>The precision the firmware really uses for <paramref name="configured"/>.</summary>
    public static uint EffectivePrecision(uint configured) =>
        configured is >= MinPrecision and <= MaxPrecision ? configured : DefaultPrecision;

    /// <summary>The interval the firmware really uses for <paramref name="configured"/>.</summary>
    public static uint EffectiveInterval(uint configured) =>
        configured < MinIntervalSecs ? MinIntervalSecs : configured;

    /// <summary>Would a node with this configuration publish map reports? (It still needs a position and a
    /// connection to the broker, by itself or through a client.)</summary>
    public static bool WillPublish(MQTTConfig config) =>
        config.Enabled && config.MapReportingEnabled && config.MapReportSettings?.ShouldReportLocation == true;

    /// <summary>Map reporting is ticked, the consent is not: the state that looks on and does nothing.</summary>
    public static bool ConsentMissing(bool mapReporting, bool consent) => mapReporting && !consent;

    /// <summary>Writes the four values of the form into <paramref name="config"/>. Fields the form does not
    /// know stay as they are.</summary>
    public static void Apply(MQTTConfig config, bool mapReporting, bool consent, uint precision, uint intervalSecs)
    {
        config.MapReportingEnabled = mapReporting;
        var settings = config.MapReportSettings ?? new MapReportSettings();
        settings.ShouldReportLocation = consent;
        settings.PositionPrecision = EffectivePrecision(precision);
        settings.PublishIntervalSecs = EffectiveInterval(intervalSecs);
        config.MapReportSettings = settings;
    }
}
