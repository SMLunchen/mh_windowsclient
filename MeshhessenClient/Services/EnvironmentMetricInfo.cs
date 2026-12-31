using Meshtastic.Protobufs;

namespace MeshhessenClient.Services;

/// <summary>Which Telemetry variant a sensor metric comes from.</summary>
public enum EnvMetricGroup
{
    Environment,   // EnvironmentMetrics
    SoilWater,     // SoilWaterMetrics
    AirQuality,    // AirQualityMetrics
    Power,         // PowerMetrics (INA channels) + the voltage/current of an environment sensor
    Health,        // HealthMetrics
    Host,          // HostMetrics (Linux/Windows host of a meshtasticd node)
    Radio,         // virtual: packet_rx / local_stats
}

/// <summary>
/// Single source of truth for the sensor metrics the client understands — every Telemetry variant
/// except the device metrics and LocalStats, which have tables of their own.
/// Drives: the DB column set (schema + insert), the map info-boxes, the heatmap
/// weighting/normalisation, the metric selectors (map overlay, dashboard) and i18n labels.
///
/// <para><b>Key</b> is the app-wide metric id (settings, JS, queries). <b>Column</b> is
/// the SQLite column in <c>environment_telemetry</c>. <b>LabelKey</b>/<c>+"Unit"</c> are
/// i18n resource keys. <b>HeatMin/HeatMax</b> normalise a value to 0..1 for the heatmap
/// weight (so each metric gets a sensible spread irrespective of its native range).</para>
/// </summary>
public sealed record EnvMetric(
    string Key,
    string Column,
    string LabelKey,
    string Unit,
    int Decimals,
    double HeatMin,
    double HeatMax,
    double Step,          // legend/band step for the discrete weather-style scale
    bool Virtual = false, // true = NOT an environment_telemetry column (lives in another
                          // table, resolved via GetTimeSeries) — selectable as overlay
                          // metric, but excluded from env schema/insert/info-boxes
    EnvMetricGroup Group = EnvMetricGroup.Environment,
    bool Overlay = true); // offered as map overlay and shown in the map's value boxes. False for
                          // readings that say nothing about a PLACE (supply current, heart rate, free
                          // memory) and for a sensor's secondary values — stored and chartable all the same

public static class EnvironmentMetricInfo
{
    // Order = display order in the metric selector. temperature first (default heatmap metric).
    public static readonly IReadOnlyList<EnvMetric> All = new[]
    {
        new EnvMetric("temperature",      "temperature",         "StrEnvTemperature",     "°C",  1,  -10,   40,     5),
        new EnvMetric("humidity",         "relative_humidity",   "StrEnvHumidity",        "%",   0,    0,  100,    10),
        new EnvMetric("pressure",         "barometric_pressure", "StrEnvPressure",        "hPa", 0,  970, 1040,    10),
        new EnvMetric("iaq",              "iaq",                 "StrEnvIaq",             "",    0,    0,  500,    50),
        new EnvMetric("gas",              "gas_resistance",      "StrEnvGas",             "MΩ",  2,    0,   50,     5),
        new EnvMetric("lux",              "lux",                 "StrEnvLux",             "lx",  0,    0, 50000, 10000),
        new EnvMetric("white_lux",        "white_lux",           "StrEnvWhiteLux",        "lx",  0,    0, 50000, 10000),
        new EnvMetric("ir_lux",           "ir_lux",              "StrEnvIrLux",           "lx",  0,    0, 50000, 10000, Overlay: false),
        new EnvMetric("uv_lux",           "uv_lux",              "StrEnvUvLux",           "lx",  0,    0, 10000,  2000),
        new EnvMetric("wind_speed",       "wind_speed",          "StrEnvWindSpeed",       "m/s", 1,    0,   30,     5),
        new EnvMetric("wind_direction",   "wind_direction",      "StrEnvWindDir",         "°",   0,    0,  360,    45),
        new EnvMetric("wind_gust",        "wind_gust",           "StrEnvWindGust",        "m/s", 1,    0,   40,     5),
        new EnvMetric("wind_lull",        "wind_lull",           "StrEnvWindLull",        "m/s", 1,    0,   30,     5, Overlay: false),
        new EnvMetric("rain_1h",          "rainfall_1h",         "StrEnvRain1h",          "mm",  1,    0,   20,     4),
        new EnvMetric("rain_24h",         "rainfall_24h",        "StrEnvRain24h",         "mm",  1,    0,   80,    10),
        new EnvMetric("soil_moisture",    "soil_moisture",       "StrEnvSoilMoisture",    "%",   0,    0,  100,    10),
        new EnvMetric("soil_temperature", "soil_temperature",    "StrEnvSoilTemp",        "°C",  1,  -10,   40,     5),
        // 1-Wire temperature probes (DS18B20 and the like behind a DS248x bridge): up to eight on one node,
        // each a place of its own (flow, return, tank …), so none of them is the node's "temperature"
        new EnvMetric("onewire_temp0",    "one_wire_temperature_ch0", "StrEnvOneWire0",  "°C",  1,  -10,   40,     5, Overlay: false),
        new EnvMetric("onewire_temp1",    "one_wire_temperature_ch1", "StrEnvOneWire1",  "°C",  1,  -10,   40,     5, Overlay: false),
        new EnvMetric("onewire_temp2",    "one_wire_temperature_ch2", "StrEnvOneWire2",  "°C",  1,  -10,   40,     5, Overlay: false),
        new EnvMetric("onewire_temp3",    "one_wire_temperature_ch3", "StrEnvOneWire3",  "°C",  1,  -10,   40,     5, Overlay: false),
        new EnvMetric("onewire_temp4",    "one_wire_temperature_ch4", "StrEnvOneWire4",  "°C",  1,  -10,   40,     5, Overlay: false),
        new EnvMetric("onewire_temp5",    "one_wire_temperature_ch5", "StrEnvOneWire5",  "°C",  1,  -10,   40,     5, Overlay: false),
        new EnvMetric("onewire_temp6",    "one_wire_temperature_ch6", "StrEnvOneWire6",  "°C",  1,  -10,   40,     5, Overlay: false),
        new EnvMetric("onewire_temp7",    "one_wire_temperature_ch7", "StrEnvOneWire7",  "°C",  1,  -10,   40,     5, Overlay: false),
        new EnvMetric("radiation",        "radiation",           "StrEnvRadiation",       "µR/h",1,    0,  100,    20),
        new EnvMetric("distance",         "distance",            "StrEnvDistance",        "mm",  0,    0, 5000,  1000),
        new EnvMetric("weight",           "weight",              "StrEnvWeight",          "kg",  2,    0,  200,    25),
        // AS3935 lightning sensor (proto 2.8)
        new EnvMetric("lightning_1h",     "lightning_1h",        "StrEnvLightning1h",     "",    0,    0,   30,     5),
        new EnvMetric("lightning_km",     "lightning_km",        "StrEnvLightningKm",     "km",  1,    0,   40,     5),
        // Paxcounter module (port 34, its own packet, not a Telemetry variant): devices counted nearby.
        // A count says something about a place, but nothing that can be interpolated between two nodes.
        new EnvMetric("pax_wifi",         "pax_wifi",            "StrEnvPaxWifi",         "",    0,    0,  100,    10, Overlay: false),
        new EnvMetric("pax_ble",          "pax_ble",             "StrEnvPaxBle",          "",    0,    0,  100,    10, Overlay: false),
        // Soil/water probes (proto 2.8, Telemetry variant soil_water_metrics)
        new EnvMetric("soil_ph",          "soil_ph",             "StrEnvSoilPh",          "pH",  1,    0,   14,     2),
        new EnvMetric("water_ph",         "water_ph",            "StrEnvWaterPh",         "pH",  1,    0,   14,     2),
        new EnvMetric("conductivity",     "conductivity",        "StrEnvConductivity",    "mS/cm",2,   0,   10,     2),
        new EnvMetric("salinity",         "salinity",            "StrEnvSalinity",        "mg/l",0,    0,10000,  2000),
        new EnvMetric("nitrogen",         "nitrogen",            "StrEnvNitrogen",        "mg/kg",0,   0,  500,   100),
        new EnvMetric("phosphorus",       "phosphorus",          "StrEnvPhosphorus",      "mg/kg",0,   0,  500,   100),
        new EnvMetric("potassium",        "potassium",           "StrEnvPotassium",       "mg/kg",0,   0,  500,   100),
        new EnvMetric("dissolved_oxygen", "dissolved_oxygen",    "StrEnvDissolvedO2",     "mg/l",1,    0,   15,     3),
        new EnvMetric("orp",              "orp",                 "StrEnvOrp",             "mV",  0, -500,  500,   200),
        new EnvMetric("cod",              "cod",                 "StrEnvCod",             "mg/l",0,    0,  200,    40),
        new EnvMetric("turbidity",        "turbidity",           "StrEnvTurbidity",       "NTU", 1,    0,  100,    20),
        new EnvMetric("nitrate",          "nitrate",             "StrEnvNitrate",         "ppm", 1,    0,  100,    20),
        new EnvMetric("ammonium",         "ammonium",            "StrEnvAmmonium",        "ppm", 1,    0,   50,    10),
        new EnvMetric("bod",              "bod",                 "StrEnvBod",             "mg/l",0,    0,  100,    20),
        new EnvMetric("solar_irradiance", "solar_irradiance",    "StrEnvSolarIrradiance", "W/m²",0,    0, 1200,   200),

        // Air quality (Telemetry variant air_quality_metrics): the values people compare across places
        // are overlays; "environmental" PM, particle counts and the sensors' own temperature/humidity
        // are stored and chartable only.
        new EnvMetric("pm10_standard",      "pm10_standard",      "StrEnvPm10",          "µg/m³", 0,   0,   50,  10, Group: EnvMetricGroup.AirQuality),
        new EnvMetric("pm25_standard",      "pm25_standard",      "StrEnvPm25",          "µg/m³", 0,   0,   75,  15, Group: EnvMetricGroup.AirQuality),
        new EnvMetric("pm40_standard",      "pm40_standard",      "StrEnvPm40",          "µg/m³", 0,   0,  100,  20, Group: EnvMetricGroup.AirQuality, Overlay: false),
        new EnvMetric("pm100_standard",     "pm100_standard",     "StrEnvPm100",         "µg/m³", 0,   0,  150,  25, Group: EnvMetricGroup.AirQuality),
        new EnvMetric("co2",                "co2",                "StrEnvCo2",           "ppm",   0, 400, 2000, 200, Group: EnvMetricGroup.AirQuality),
        new EnvMetric("voc_idx",            "voc_idx",            "StrEnvVocIdx",        "",      0,   0,  500, 100, Group: EnvMetricGroup.AirQuality),
        new EnvMetric("nox_idx",            "nox_idx",            "StrEnvNoxIdx",        "",      0,   0,  500, 100, Group: EnvMetricGroup.AirQuality),
        new EnvMetric("formaldehyde",       "formaldehyde",       "StrEnvFormaldehyde",  "ppb",   1,   0,  200,  40, Group: EnvMetricGroup.AirQuality),
        new EnvMetric("pm10_environmental", "pm10_environmental", "StrEnvPm10Env",       "µg/m³", 0,   0,   50,  10, Group: EnvMetricGroup.AirQuality, Overlay: false),
        new EnvMetric("pm25_environmental", "pm25_environmental", "StrEnvPm25Env",       "µg/m³", 0,   0,   75,  15, Group: EnvMetricGroup.AirQuality, Overlay: false),
        new EnvMetric("pm100_environmental","pm100_environmental","StrEnvPm100Env",      "µg/m³", 0,   0,  150,  25, Group: EnvMetricGroup.AirQuality, Overlay: false),
        new EnvMetric("particles_03um",     "particles_03um",     "StrEnvParticles03",   "/0.1 l",0,   0, 5000,1000, Group: EnvMetricGroup.AirQuality, Overlay: false),
        new EnvMetric("particles_05um",     "particles_05um",     "StrEnvParticles05",   "/0.1 l",0,   0, 2000, 400, Group: EnvMetricGroup.AirQuality, Overlay: false),
        new EnvMetric("particles_10um",     "particles_10um",     "StrEnvParticles10",   "/0.1 l",0,   0, 1000, 200, Group: EnvMetricGroup.AirQuality, Overlay: false),
        new EnvMetric("particles_25um",     "particles_25um",     "StrEnvParticles25",   "/0.1 l",0,   0,  500, 100, Group: EnvMetricGroup.AirQuality, Overlay: false),
        new EnvMetric("particles_40um",     "particles_40um",     "StrEnvParticles40",   "/0.1 l",0,   0,  500, 100, Group: EnvMetricGroup.AirQuality, Overlay: false),
        new EnvMetric("particles_50um",     "particles_50um",     "StrEnvParticles50",   "/0.1 l",0,   0,  250,  50, Group: EnvMetricGroup.AirQuality, Overlay: false),
        new EnvMetric("particles_100um",    "particles_100um",    "StrEnvParticles100",  "/0.1 l",0,   0,  250,  50, Group: EnvMetricGroup.AirQuality, Overlay: false),
        new EnvMetric("particles_tps",      "particles_tps",      "StrEnvParticlesTps",  "µm",    2,   0,   10,   2, Group: EnvMetricGroup.AirQuality, Overlay: false),
        new EnvMetric("co2_temperature",    "co2_temperature",    "StrEnvCo2Temp",       "°C",    1, -10,   40,   5, Group: EnvMetricGroup.AirQuality, Overlay: false),
        new EnvMetric("co2_humidity",       "co2_humidity",       "StrEnvCo2Humidity",   "%",     0,   0,  100,  10, Group: EnvMetricGroup.AirQuality, Overlay: false),
        new EnvMetric("form_temperature",   "form_temperature",   "StrEnvFormTemp",      "°C",    1, -10,   40,   5, Group: EnvMetricGroup.AirQuality, Overlay: false),
        new EnvMetric("form_humidity",      "form_humidity",      "StrEnvFormHumidity",  "%",     0,   0,  100,  10, Group: EnvMetricGroup.AirQuality, Overlay: false),
        new EnvMetric("pm_temperature",     "pm_temperature",     "StrEnvPmTemp",        "°C",    1, -10,   40,   5, Group: EnvMetricGroup.AirQuality, Overlay: false),
        new EnvMetric("pm_humidity",        "pm_humidity",        "StrEnvPmHumidity",    "%",     0,   0,  100,  10, Group: EnvMetricGroup.AirQuality, Overlay: false),

        // Power (Telemetry variant power_metrics: INA channels 1–3) and the voltage/current an environment
        // sensor reports along with its readings. Currents are signed: negative = charging.
        new EnvMetric("ch1_voltage",        "ch1_voltage",        "StrEnvCh1Voltage",    "V",     2,   0,   30,   5, Group: EnvMetricGroup.Power, Overlay: false),
        new EnvMetric("ch1_current",        "ch1_current",        "StrEnvCh1Current",    "mA",    0,-3000, 3000,1000, Group: EnvMetricGroup.Power, Overlay: false),
        new EnvMetric("ch2_voltage",        "ch2_voltage",        "StrEnvCh2Voltage",    "V",     2,   0,   30,   5, Group: EnvMetricGroup.Power, Overlay: false),
        new EnvMetric("ch2_current",        "ch2_current",        "StrEnvCh2Current",    "mA",    0,-3000, 3000,1000, Group: EnvMetricGroup.Power, Overlay: false),
        new EnvMetric("ch3_voltage",        "ch3_voltage",        "StrEnvCh3Voltage",    "V",     2,   0,   30,   5, Group: EnvMetricGroup.Power, Overlay: false),
        new EnvMetric("ch3_current",        "ch3_current",        "StrEnvCh3Current",    "mA",    0,-3000, 3000,1000, Group: EnvMetricGroup.Power, Overlay: false),
        new EnvMetric("sensor_voltage",     "sensor_voltage",     "StrEnvSensorVoltage", "V",     2,   0,   30,   5, Group: EnvMetricGroup.Power, Overlay: false),
        new EnvMetric("sensor_current",     "sensor_current",     "StrEnvSensorCurrent", "mA",    0,-3000, 3000,1000, Group: EnvMetricGroup.Power, Overlay: false),
        // Analog inputs of an ADS1x15 converter on the environment telemetry
        new EnvMetric("adc_ch0",            "adc_voltage_ch0",    "StrEnvAdcCh0",       "V",     3,   0,    5,   1, Group: EnvMetricGroup.Power, Overlay: false),
        new EnvMetric("adc_ch1",            "adc_voltage_ch1",    "StrEnvAdcCh1",       "V",     3,   0,    5,   1, Group: EnvMetricGroup.Power, Overlay: false),
        new EnvMetric("adc_ch2",            "adc_voltage_ch2",    "StrEnvAdcCh2",       "V",     3,   0,    5,   1, Group: EnvMetricGroup.Power, Overlay: false),
        new EnvMetric("adc_ch3",            "adc_voltage_ch3",    "StrEnvAdcCh3",       "V",     3,   0,    5,   1, Group: EnvMetricGroup.Power, Overlay: false),
        new EnvMetric("adc_ch4",            "adc_voltage_ch4",    "StrEnvAdcCh4",       "V",     3,   0,    5,   1, Group: EnvMetricGroup.Power, Overlay: false),
        new EnvMetric("adc_ch5",            "adc_voltage_ch5",    "StrEnvAdcCh5",       "V",     3,   0,    5,   1, Group: EnvMetricGroup.Power, Overlay: false),
        new EnvMetric("adc_ch6",            "adc_voltage_ch6",    "StrEnvAdcCh6",       "V",     3,   0,    5,   1, Group: EnvMetricGroup.Power, Overlay: false),
        new EnvMetric("adc_ch7",            "adc_voltage_ch7",    "StrEnvAdcCh7",       "V",     3,   0,    5,   1, Group: EnvMetricGroup.Power, Overlay: false),

        // Health (Telemetry variant health_metrics)
        new EnvMetric("heart_bpm",          "heart_bpm",          "StrEnvHeartBpm",      "bpm",   0,  40,  200,  20, Group: EnvMetricGroup.Health, Overlay: false),
        new EnvMetric("spo2",               "spo2",               "StrEnvSpo2",          "%",     0,  80,  100,   5, Group: EnvMetricGroup.Health, Overlay: false),
        new EnvMetric("body_temperature",   "body_temperature",   "StrEnvBodyTemp",      "°C",    1,  34,   42,   1, Group: EnvMetricGroup.Health, Overlay: false),

        // Host (Telemetry variant host_metrics, meshtasticd): stored in hours / MB / GB and as the plain
        // load average, so the numbers read without a calculator.
        new EnvMetric("host_uptime",        "host_uptime",        "StrEnvHostUptime",    "h",     1,   0,  720, 120, Group: EnvMetricGroup.Host, Overlay: false),
        new EnvMetric("host_freemem",       "host_freemem",       "StrEnvHostFreeMem",   "MB",    0,   0, 8192,1024, Group: EnvMetricGroup.Host, Overlay: false),
        new EnvMetric("host_diskfree1",     "host_diskfree1",     "StrEnvHostDisk1",     "GB",    1,   0,  256,  32, Group: EnvMetricGroup.Host, Overlay: false),
        new EnvMetric("host_diskfree2",     "host_diskfree2",     "StrEnvHostDisk2",     "GB",    1,   0,  256,  32, Group: EnvMetricGroup.Host, Overlay: false),
        new EnvMetric("host_diskfree3",     "host_diskfree3",     "StrEnvHostDisk3",     "GB",    1,   0,  256,  32, Group: EnvMetricGroup.Host, Overlay: false),
        new EnvMetric("host_load1",         "host_load1",         "StrEnvHostLoad1",     "",      2,   0,    8,   1, Group: EnvMetricGroup.Host, Overlay: false),
        new EnvMetric("host_load5",         "host_load5",         "StrEnvHostLoad5",     "",      2,   0,    8,   1, Group: EnvMetricGroup.Host, Overlay: false),
        new EnvMetric("host_load15",        "host_load15",        "StrEnvHostLoad15",    "",      2,   0,    8,   1, Group: EnvMetricGroup.Host, Overlay: false),

        // Radio-quality overlays (virtual: data from packet_rx / local_stats, not env telemetry)
        new EnvMetric("snr",              "rx_snr",              "StrEnvSnr",             "dB",  1,  -20,   12,     4, Virtual: true, Group: EnvMetricGroup.Radio),
        new EnvMetric("rssi",             "rx_rssi",             "StrEnvRssi",            "dBm", 0, -130,  -60,    10, Virtual: true, Group: EnvMetricGroup.Radio),
        new EnvMetric("noise_floor",      "noise_floor",         "StrEnvNoiseFloor",      "dBm", 0, -130,  -80,    10, Virtual: true, Group: EnvMetricGroup.Radio),
    };

    private static readonly Dictionary<string, EnvMetric> _byKey =
        All.ToDictionary(m => m.Key, StringComparer.OrdinalIgnoreCase);

    /// <summary>All environment_telemetry DB columns, in registry order (for
    /// schema/insert/select). Virtual metrics live in other tables and are excluded.</summary>
    public static IReadOnlyList<string> Columns { get; } =
        All.Where(m => !m.Virtual).Select(m => m.Column).ToList();

    /// <summary>Non-virtual metrics (= real environment_telemetry columns), registry order.</summary>
    public static IReadOnlyList<EnvMetric> EnvOnly { get; } = All.Where(m => !m.Virtual).ToList();

    public static EnvMetric? ByKey(string? key) =>
        key != null && _byKey.TryGetValue(key, out var m) ? m : null;

    /// <summary>Calibrated colour gradient, mapped onto each metric's [HeatMin,HeatMax] so the
    /// colour encodes the real value. Saturated across the whole range (blue→cyan→green→yellow→
    /// orange→red) — unlike a diverging RdYlBu it has no near-white centre, so mid values stay
    /// clearly visible over the map. Normalised position t=0..1 → "r,g,b".</summary>
    public static readonly (double t, string rgb)[] Gradient =
    {
        (0.00, "63,90,204"),   (0.14, "58,150,232"),  (0.28, "62,196,220"),
        (0.42, "96,201,128"),  (0.54, "175,214,78"),  (0.66, "244,221,74"),
        (0.78, "245,157,52"),  (0.90, "230,88,42"),   (1.00, "176,30,30"),
    };

    /// <summary>Interpolated gradient colour "r,g,b" at normalised position t (0..1).</summary>
    public static string RgbAt(double t)
    {
        t = Math.Clamp(t, 0, 1);
        for (int i = 1; i < Gradient.Length; i++)
        {
            if (t > Gradient[i].t) continue;
            var (t0, c0) = Gradient[i - 1];
            var (t1, c1) = Gradient[i];
            double f = t1 > t0 ? (t - t0) / (t1 - t0) : 0;
            var a = c0.Split(','); var b = c1.Split(',');
            int Mix(int k) => (int)Math.Round(int.Parse(a[k]) + f * (int.Parse(b[k]) - int.Parse(a[k])));
            return $"{Mix(0)},{Mix(1)},{Mix(2)}";
        }
        return Gradient[^1].rgb;
    }

    public readonly record struct BandInfo(double Lo, double Hi, string Rgb);

    /// <summary>Discrete colour bands [lo,hi) at the metric's Step — the weather-service scale.</summary>
    public static List<BandInfo> BandList(EnvMetric m)
    {
        double span = m.HeatMax - m.HeatMin;
        int n = Math.Max(1, (int)Math.Round(span / m.Step));
        var bands = new List<BandInfo>(n);
        for (int k = 0; k < n; k++)
            bands.Add(new BandInfo(Math.Round(m.HeatMin + k * m.Step, 3),
                                   Math.Round(m.HeatMin + (k + 1) * m.Step, 3),
                                   RgbAt((k + 0.5) / n)));
        return bands;
    }

    /// <summary>Same bands as JSON-friendly objects for the MapLibre fill + legend.</summary>
    public static List<object> Bands(EnvMetric m) =>
        BandList(m).Select(b => (object)new { lo = b.Lo, hi = b.Hi, rgb = b.Rgb }).ToList();

    public static bool IsKnownColumn(string column) =>
        EnvOnly.Any(m => string.Equals(m.Column, column, StringComparison.OrdinalIgnoreCase));

    /// <summary>Display radiation as µSv/h instead of the stored µR/h (RadSens convention:
    /// 1 µSv/h = 100 µR/h). Pure display preference — the DB keeps µR/h.</summary>
    public static bool DisplayRadiationInSievert { get; set; }
    public const double MicroRoentgenPerMicroSievert = 100.0;

    /// <summary>Format a raw value for display, e.g. 21.4 → "21.4 °C". Uses invariant-ish
    /// decimals; unit appended with a thin space (none when unitless).</summary>
    /// <summary>Dew point in °C from air temperature (°C) and relative humidity (%), Magnus formula over
    /// water. Null where it has no meaning (humidity not above 0 or over 100, temperature far outside the
    /// formula's range).</summary>
    public static double? DewPoint(double temperatureC, double humidityPercent)
    {
        if (humidityPercent <= 0 || humidityPercent > 100 || temperatureC < -45 || temperatureC > 60) return null;
        const double a = 17.62, b = 243.12;
        double gamma = Math.Log(humidityPercent / 100.0) + a * temperatureC / (b + temperatureC);
        return b * gamma / (a - gamma);
    }

    public static string Format(string key, double value)
    {
        var m = ByKey(key);
        if (m == null) return value.ToString("0.#");
        if (DisplayRadiationInSievert && string.Equals(key, "radiation", StringComparison.OrdinalIgnoreCase))
            return $"{(value / MicroRoentgenPerMicroSievert).ToString("F2", System.Globalization.CultureInfo.CurrentCulture)} µSv/h";
        var num = value.ToString("F" + m.Decimals, System.Globalization.CultureInfo.CurrentCulture);
        return string.IsNullOrEmpty(m.Unit) ? num : $"{num} {m.Unit}";
    }

    /// <summary>Extracts every metric a decoded <see cref="EnvironmentMetrics"/> payload carries, keyed by
    /// metric Key. Every field is optional in the protocol, so presence decides, not the value: a reported
    /// zero is a reading (no rain, calm, wind from the north, darkness, 0.0 °C, dry soil). It used to be
    /// dropped as "not reported", which left holes in the charts exactly where the value was zero. Firmware
    /// from before the optional fields sends no zero at all, so nothing changes for it.</summary>
    public static Dictionary<string, double> Extract(EnvironmentMetrics em)
    {
        var d = new Dictionary<string, double>();
        void Add(string key, bool has, double v) { if (has && !double.IsNaN(v) && !double.IsInfinity(v)) d[key] = v; }

        Add("temperature",      em.HasTemperature,        em.Temperature);
        Add("humidity",         em.HasRelativeHumidity,   em.RelativeHumidity);
        Add("pressure",         em.HasBarometricPressure, em.BarometricPressure);
        Add("iaq",              em.HasIaq,                em.Iaq);
        Add("gas",              em.HasGasResistance,      em.GasResistance);
        Add("lux",              em.HasLux,                em.Lux);
        Add("white_lux",        em.HasWhiteLux,           em.WhiteLux);
        Add("ir_lux",           em.HasIrLux,              em.IrLux);
        Add("uv_lux",           em.HasUvLux,              em.UvLux);
        Add("wind_speed",       em.HasWindSpeed,          em.WindSpeed);
        Add("wind_direction",   em.HasWindDirection,      em.WindDirection);
        Add("wind_gust",        em.HasWindGust,           em.WindGust);
        Add("wind_lull",        em.HasWindLull,           em.WindLull);
        Add("rain_1h",          em.HasRainfall1H,         em.Rainfall1H);
        Add("rain_24h",         em.HasRainfall24H,        em.Rainfall24H);
        Add("soil_moisture",    em.HasSoilMoisture,       em.SoilMoisture);
        Add("soil_temperature", em.HasSoilTemperature,    em.SoilTemperature);
        Add("radiation",        em.HasRadiation,          em.Radiation);
        Add("distance",         em.HasDistance,           em.Distance);
        Add("weight",           em.HasWeight,             em.Weight);

        // 1-Wire probes: the per-channel fields, or the older repeated field of firmware before them
        Add("onewire_temp0", em.HasOneWireTemperatureCh0, em.OneWireTemperatureCh0);
        Add("onewire_temp1", em.HasOneWireTemperatureCh1, em.OneWireTemperatureCh1);
        Add("onewire_temp2", em.HasOneWireTemperatureCh2, em.OneWireTemperatureCh2);
        Add("onewire_temp3", em.HasOneWireTemperatureCh3, em.OneWireTemperatureCh3);
        Add("onewire_temp4", em.HasOneWireTemperatureCh4, em.OneWireTemperatureCh4);
        Add("onewire_temp5", em.HasOneWireTemperatureCh5, em.OneWireTemperatureCh5);
        Add("onewire_temp6", em.HasOneWireTemperatureCh6, em.OneWireTemperatureCh6);
        Add("onewire_temp7", em.HasOneWireTemperatureCh7, em.OneWireTemperatureCh7);
#pragma warning disable CS0612 // the deprecated repeated field is what older firmware sends
        for (int i = 0; i < em.OneWireTemperature.Count && i < 8; i++)
            if (!d.ContainsKey("onewire_temp" + i)) Add("onewire_temp" + i, true, em.OneWireTemperature[i]);
#pragma warning restore CS0612

        // Analog inputs (ADS1x15)
        Add("adc_ch0", em.HasAdcVoltageCh0, em.AdcVoltageCh0);
        Add("adc_ch1", em.HasAdcVoltageCh1, em.AdcVoltageCh1);
        Add("adc_ch2", em.HasAdcVoltageCh2, em.AdcVoltageCh2);
        Add("adc_ch3", em.HasAdcVoltageCh3, em.AdcVoltageCh3);
        Add("adc_ch4", em.HasAdcVoltageCh4, em.AdcVoltageCh4);
        Add("adc_ch5", em.HasAdcVoltageCh5, em.AdcVoltageCh5);
        Add("adc_ch6", em.HasAdcVoltageCh6, em.AdcVoltageCh6);
        Add("adc_ch7", em.HasAdcVoltageCh7, em.AdcVoltageCh7);

        // AS3935 lightning (proto 2.8, optional fields → real presence). A reported
        // 0-strike sample is kept: alarm/rate charts need the value to come back down.
        if (em.HasLightningStrikeCount1H) d["lightning_1h"] = em.LightningStrikeCount1H;
        if (em.HasLightningDistanceKm && em.LightningDistanceKm != 0) d["lightning_km"] = em.LightningDistanceKm;
        return d;
    }

    /// <summary>Extracts every present metric from a <see cref="SoilWaterMetrics"/> payload
    /// (proto 2.8, own Telemetry variant). All fields are proto3-optional, so presence is
    /// exact — no zero-convention needed.</summary>
    public static Dictionary<string, double> ExtractSoilWater(SoilWaterMetrics sw)
    {
        var d = new Dictionary<string, double>();
        void Add(string key, bool has, double v) { if (has) d[key] = v; }

        Add("soil_ph",          sw.HasSoilPh,                  sw.SoilPh);
        Add("water_ph",         sw.HasPh,                      sw.Ph);
        Add("conductivity",     sw.HasElectricalConductivity,  sw.ElectricalConductivity);
        Add("salinity",         sw.HasSalinity,                sw.Salinity);
        Add("nitrogen",         sw.HasNitrogen,                sw.Nitrogen);
        Add("phosphorus",       sw.HasPhosphorus,              sw.Phosphorus);
        Add("potassium",        sw.HasPotassium,               sw.Potassium);
        Add("dissolved_oxygen", sw.HasDissolvedOxygen,         sw.DissolvedOxygen);
        Add("orp",              sw.HasOrp,                     sw.Orp);
        Add("cod",              sw.HasChemicalOxygenDemand,    sw.ChemicalOxygenDemand);
        Add("turbidity",        sw.HasTurbidity,               sw.Turbidity);
        Add("nitrate",          sw.HasNitrate,                 sw.Nitrate);
        Add("ammonium",         sw.HasAmmonium,                sw.Ammonium);
        Add("bod",              sw.HasBiochemicalOxygenDemand, sw.BiochemicalOxygenDemand);
        Add("solar_irradiance", sw.HasSolarIrradiance,         sw.SolarIrradiance);
        return d;
    }

    /// <summary>Metrics offered as map overlay / shown in the map's value boxes.</summary>
    public static IReadOnlyList<EnvMetric> OverlayMetrics { get; } = All.Where(m => m.Overlay).ToList();

    /// <summary>True when a reading carries at least one value the map shows — a node that only reports
    /// supply current or host load is no "environment node" on the map.</summary>
    public static bool HasOverlayValue(IEnumerable<string> keys) =>
        keys.Any(k => ByKey(k) is { Overlay: true, Virtual: false });

    /// <summary>Voltage/current an environment sensor reports next to its readings (INA219/INA260 on the
    /// environment telemetry). Kept apart from <see cref="Extract"/>: these describe a supply, not a place.</summary>
    public static Dictionary<string, double> ExtractSensorPower(EnvironmentMetrics em)
    {
        var d = new Dictionary<string, double>();
        if (em.HasVoltage && em.Voltage != 0) d["sensor_voltage"] = em.Voltage;
        if (em.HasCurrent && em.Current != 0) d["sensor_current"] = em.Current;
        return d;
    }

    /// <summary>Every present metric of an <see cref="AirQualityMetrics"/> payload. All fields are
    /// proto3-optional, so presence is exact and a reported 0 (clean air) is kept.</summary>
    public static Dictionary<string, double> ExtractAirQuality(AirQualityMetrics aq)
    {
        var d = new Dictionary<string, double>();
        void Add(string key, bool has, double v) { if (has) d[key] = v; }

        Add("pm10_standard",       aq.HasPm10Standard,       aq.Pm10Standard);
        Add("pm25_standard",       aq.HasPm25Standard,       aq.Pm25Standard);
        Add("pm40_standard",       aq.HasPm40Standard,       aq.Pm40Standard);
        Add("pm100_standard",      aq.HasPm100Standard,      aq.Pm100Standard);
        Add("pm10_environmental",  aq.HasPm10Environmental,  aq.Pm10Environmental);
        Add("pm25_environmental",  aq.HasPm25Environmental,  aq.Pm25Environmental);
        Add("pm100_environmental", aq.HasPm100Environmental, aq.Pm100Environmental);
        Add("particles_03um",      aq.HasParticles03Um,      aq.Particles03Um);
        Add("particles_05um",      aq.HasParticles05Um,      aq.Particles05Um);
        Add("particles_10um",      aq.HasParticles10Um,      aq.Particles10Um);
        Add("particles_25um",      aq.HasParticles25Um,      aq.Particles25Um);
        Add("particles_40um",      aq.HasParticles40Um,      aq.Particles40Um);
        Add("particles_50um",      aq.HasParticles50Um,      aq.Particles50Um);
        Add("particles_100um",     aq.HasParticles100Um,     aq.Particles100Um);
        Add("particles_tps",       aq.HasParticlesTps,       aq.ParticlesTps);
        Add("co2",                 aq.HasCo2,                aq.Co2);
        Add("co2_temperature",     aq.HasCo2Temperature,     aq.Co2Temperature);
        Add("co2_humidity",        aq.HasCo2Humidity,        aq.Co2Humidity);
        Add("formaldehyde",        aq.HasFormFormaldehyde,   aq.FormFormaldehyde);
        Add("form_temperature",    aq.HasFormTemperature,    aq.FormTemperature);
        Add("form_humidity",       aq.HasFormHumidity,       aq.FormHumidity);
        Add("pm_temperature",      aq.HasPmTemperature,      aq.PmTemperature);
        Add("pm_humidity",         aq.HasPmHumidity,         aq.PmHumidity);
        Add("voc_idx",             aq.HasPmVocIdx,           aq.PmVocIdx);
        Add("nox_idx",             aq.HasPmNoxIdx,           aq.PmNoxIdx);
        return d;
    }

    /// <summary>INA channels 1–3 of a <see cref="PowerMetrics"/> payload (channels 4–8 are deprecated in
    /// the protocol). A current of 0 is a real reading, so presence decides.</summary>
    public static Dictionary<string, double> ExtractPower(PowerMetrics pm)
    {
        var d = new Dictionary<string, double>();
        void Add(string key, bool has, double v) { if (has) d[key] = v; }

        Add("ch1_voltage", pm.HasCh1Voltage, pm.Ch1Voltage);
        Add("ch1_current", pm.HasCh1Current, pm.Ch1Current);
        Add("ch2_voltage", pm.HasCh2Voltage, pm.Ch2Voltage);
        Add("ch2_current", pm.HasCh2Current, pm.Ch2Current);
        Add("ch3_voltage", pm.HasCh3Voltage, pm.Ch3Voltage);
        Add("ch3_current", pm.HasCh3Current, pm.Ch3Current);
        return d;
    }

    /// <summary>Counts of a Paxcounter report. Both fields are plain numbers on the wire, so a report always
    /// carries both: zero devices is a reading (nobody around).</summary>
    public static Dictionary<string, double> ExtractPaxcount(Paxcount pax) => new()
    {
        ["pax_wifi"] = pax.Wifi,
        ["pax_ble"]  = pax.Ble,
    };

    public static Dictionary<string, double> ExtractHealth(HealthMetrics hm)
    {
        var d = new Dictionary<string, double>();
        if (hm.HasHeartBpm && hm.HeartBpm != 0) d["heart_bpm"] = hm.HeartBpm;
        if (hm.HasSpO2 && hm.SpO2 != 0) d["spo2"] = hm.SpO2;
        if (hm.HasTemperature && hm.Temperature != 0) d["body_temperature"] = hm.Temperature;
        return d;
    }

    /// <summary>Host metrics of a meshtasticd node, converted to readable units: uptime in hours, free
    /// memory in MB, free disk space in GB, load averages as the plain value (the wire carries load × 100).
    /// A payload without uptime is an empty default and stores nothing.</summary>
    public static Dictionary<string, double> ExtractHost(HostMetrics host)
    {
        var d = new Dictionary<string, double>();
        if (host.UptimeSeconds == 0 && host.FreememBytes == 0) return d;
        d["host_uptime"]    = Math.Round(host.UptimeSeconds / 3600.0, 2);
        d["host_freemem"]   = Math.Round(host.FreememBytes / 1048576.0, 0);
        d["host_diskfree1"] = Math.Round(host.Diskfree1Bytes / 1e9, 2);
        if (host.HasDiskfree2Bytes) d["host_diskfree2"] = Math.Round(host.Diskfree2Bytes / 1e9, 2);
        if (host.HasDiskfree3Bytes) d["host_diskfree3"] = Math.Round(host.Diskfree3Bytes / 1e9, 2);
        d["host_load1"]  = host.Load1 / 100.0;
        d["host_load5"]  = host.Load5 / 100.0;
        d["host_load15"] = host.Load15 / 100.0;
        return d;
    }
}
