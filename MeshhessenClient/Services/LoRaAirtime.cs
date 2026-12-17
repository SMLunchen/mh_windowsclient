namespace MeshhessenClient.Services;

/// <summary>
/// LoRa airtime estimation (Semtech SX127x formula) for the Funk-Echo "response airtime"
/// receipt. Preset parameters mirror the firmware's modemPresetToParams() in
/// src/mesh/MeshRadio.h (non-wideLora values, i.e. EU868); preamble is 16 symbols and the
/// over-the-air Meshtastic header is 16 bytes (RadioInterface.h).
/// </summary>
public static class LoRaAirtime
{
    public const int OtaHeaderBytes = 16;        // MESHTASTIC_HEADER_LENGTH
    public const int PreambleSymbols = 16;       // RadioInterface.preambleLength

    /// <summary>SF / bandwidth / coding-rate denominator per modem preset (non-wide LoRa).
    /// Null = unknown preset.</summary>
    public static (int Sf, double BwKhz, int Cr)? ForPreset(ModemPreset preset) => preset switch
    {
        ModemPreset.LongFast     => (11, 250.0, 5),
        ModemPreset.LongSlow     => (12, 125.0, 8),
        ModemPreset.LongModerate => (11, 125.0, 8),
        ModemPreset.LongTurbo    => (11, 500.0, 8),
        ModemPreset.MediumSlow   => (10, 250.0, 5),
        ModemPreset.MediumFast   => ( 9, 250.0, 5),
        ModemPreset.MediumTurbo  => ( 9, 500.0, 5),
        ModemPreset.ShortSlow    => ( 8, 250.0, 5),
        ModemPreset.ShortFast    => ( 7, 250.0, 5),
        ModemPreset.ShortTurbo   => ( 7, 500.0, 5),
        ModemPreset.LiteFast     => ( 9, 125.0, 5),
        ModemPreset.LiteSlow     => (10, 125.0, 5),
        ModemPreset.NarrowFast   => ( 7,  62.5, 6),
        ModemPreset.NarrowSlow   => ( 8,  62.5, 6),
        ModemPreset.TinyFast     => ( 7,  15.6, 5),
        ModemPreset.TinySlow     => ( 8,  15.6, 6),
        _ => null,
    };

    /// <summary>SNR below which a LoRa signal of this spreading factor cannot be decoded (Semtech
    /// SX126x data sheet): -7.5 dB at SF7, 2.5 dB lower with every step, -20 dB at SF12.</summary>
    public static float SnrLimitDb(int sf) => -2.5f * (Math.Clamp(sf, 5, 12) - 4);

    /// <summary>The decoding limit of the modem settings a node runs: from the preset, or from the
    /// spreading factor of a custom setting. Unknown values fall back to LongFast (SF11).</summary>
    public static float SnrLimitDb(LoRaConfig config)
    {
        int sf = config.UsePreset ? ForPreset(config.ModemPreset)?.Sf ?? 11 : (int)config.SpreadFactor;
        return SnrLimitDb(sf is >= 5 and <= 12 ? sf : 11);
    }

    /// <summary>What makes two radio environments different, as one comparable string: region, modem
    /// preset or the custom spreading factor / bandwidth / coding rate, and the frequency. Hop limit,
    /// transmit power and the like are left out on purpose: they do not change what the node hears.</summary>
    public static string RadioSettingsSignature(LoRaConfig c)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        string modem = c.UsePreset
            ? c.ModemPreset.ToString()
            : $"SF{c.SpreadFactor}/BW{c.Bandwidth}/CR{c.CodingRate}";
        return $"{c.Region}|{modem}|slot{c.ChannelNum}|f{c.OverrideFrequency.ToString("0.###", inv)}";
    }

    /// <summary>Frequency the node transmits on, close enough for path geometry: the override when one is
    /// set, otherwise the middle of the region's band (RadioInterface.cpp, region table). The exact slot
    /// inside a band does not matter for a Fresnel zone, the band does: at 433 MHz the zone is 1.4 times
    /// as wide as at 868 MHz, at 2.4 GHz it is 0.6 times.</summary>
    public static double CenterFrequencyMhz(LoRaConfig config) =>
        config.OverrideFrequency > 0 ? config.OverrideFrequency : BandCenterMhz(config.Region);

    public const double DefaultFrequencyMhz = 869.525;   // EU_868

    /// <summary>Band of the node the client is connected to (set when its LoRa config arrives). The
    /// elevation profile sizes its Fresnel zone with it, wherever it is opened from.</summary>
    public static double ConnectedFrequencyMhz { get; set; } = DefaultFrequencyMhz;

    public static double BandCenterMhz(Region region) => region switch
    {
        Region.Eu868 or Region.EuN868 => 869.525,
        Region.Eu866 => 866.6,
        Region.Eu433 => 433.5,
        Region.Us => 915.0,
        Region.Cn => 490.0,
        Region.Jp => 922.0,
        Region.Anz => 921.5,
        Region.Anz433 => 433.92,
        Region.Ru => 868.95,
        Region.Kr => 921.5,
        Region.Tw or Region.Th => 922.5,
        Region.In => 866.0,
        Region.Nz865 => 866.0,
        Region.Ua433 or Region.Ph433 => 433.85,
        Region.Ua868 => 868.3,
        Region.My433 => 434.0,
        Region.My919 => 921.5,
        Region.Sg923 => 921.0,
        Region.Ph868 => 868.7,
        Region.Ph915 => 916.5,
        Region.Kz433 => 433.925,
        Region.Kz863 => 865.5,
        Region.Np865 => 866.5,
        Region.Br902 => 904.75,
        Region.Eu874 => 874.5,
        Region.Eu917 => 917.5,
        Region.Itu12M => 145.0,
        Region.Itu22M or Region.Itu32M => 146.0,
        Region.Itu2125Cm => 222.5,
        Region.Itu170Cm or Region.Itu270Cm or Region.Itu370Cm => 435.0,
        Region.Lora24 => 2441.75,
        _ => DefaultFrequencyMhz,
    };

    /// <summary>Transmit airtime per hour the region allows, in percent, as the firmware has it
    /// (RadioInterface.cpp, region table). 100 = no limit, also when the node overrides the limit.</summary>
    public static float DutyCyclePercent(LoRaConfig config)
    {
        if (config.OverrideDutyCycle) return 100f;
        return config.Region switch
        {
            Region.Eu433 or Region.Eu868 or Region.EuN868 or Region.Th or Region.Ua433 => 10f,
            Region.Eu866 => 2.5f,
            _ => 100f,
        };
    }

    /// <summary>Airtime of one LoRa packet in milliseconds (explicit header, CRC on).
    /// Low-data-rate optimization switches on automatically above 16 ms symbol time,
    /// matching common radio drivers.</summary>
    public static double PacketAirtimeMs(int payloadBytes, int sf, double bwKhz, int crDenominator,
        int preambleSymbols = PreambleSymbols)
    {
        double tSymMs = Math.Pow(2, sf) / bwKhz; // bwKhz in kHz → ms per symbol
        bool lowDataRateOpt = tSymMs > 16.0;

        double preambleMs = (preambleSymbols + 4.25) * tSymMs;

        int de = lowDataRateOpt ? 1 : 0;
        int crBits = Math.Clamp(crDenominator, 5, 8) - 4;   // 1..4
        double num = 8 * payloadBytes - 4 * sf + 28 + 16;   // explicit header, CRC on
        double payloadSymbols = 8 + Math.Max(Math.Ceiling(num / (4 * (sf - 2 * de))) * (crBits + 4), 0);

        return preambleMs + payloadSymbols * tSymMs;
    }

    /// <summary>Rough OTA size (bytes incl. 16-byte header) of the firmware's auto-response
    /// to a given request type — deliberately conservative averages, used only for the
    /// "≈ response airtime" receipt.</summary>
    public static int EstimateResponseBytes(string type, string? detail, int routeHops) => type switch
    {
        "NodeInfo"   => OtaHeaderBytes + 50,                        // User proto (names, id, key)
        "Position"   => OtaHeaderBytes + 30,
        "Telemetry"  => OtaHeaderBytes + (detail == "LocalStats" ? 45 : 32),
        // RouteDiscovery grows with the path: ids (4 B) + SNR (1 B) per hop, both directions
        "Traceroute" => OtaHeaderBytes + 12 + 6 * Math.Max(routeHops + 1, 1),
        _            => OtaHeaderBytes + 30,
    };

    /// <summary>Estimated airtime of the expected response. Only certain responses count
    /// ("yes" / "prec:…") — sensor-dependent or auth-gated requests return null so the
    /// receipt never overstates what our node transmits.</summary>
    public static double? ResponseAirtimeMs(string type, string? detail, int routeHops,
        string? expectedCode, ModemPreset preset)
    {
        bool certain = expectedCode == "yes" || (expectedCode?.StartsWith("prec:") ?? false);
        if (!certain) return null;
        if (ForPreset(preset) is not { } p) return null;
        int bytes = EstimateResponseBytes(type, detail, routeHops);
        return PacketAirtimeMs(bytes, p.Sf, p.BwKhz, p.Cr);
    }
}
