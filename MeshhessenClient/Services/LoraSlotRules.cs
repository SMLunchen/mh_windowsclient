namespace MeshhessenClient.Services;

/// <summary>
/// How many frequency slots a region has for a modem preset or a bandwidth, as the firmware counts them
/// (<c>RadioInterface::frequencySlotCount</c>, firmware 2.8.3). <c>LoRaConfig.channel_num</c> pins the
/// slot (1 to the count; 0 lets the node pick it from the channel name). A number above the count is no
/// slot: <c>checkOrClampConfigLora</c> then calls the whole LoRa section invalid. Our own node corrects it
/// to 0 with a warning; a remote node drops the complete section and still acknowledges the write
/// (<c>AdminModule::handleSetConfig</c>, "Invalid LoRa config from another node, rejecting changes").
///
/// The table is the region table of <c>RadioInterface.cpp</c> (lines 118 to 364): band edges in MHz, the
/// gap between slots and the padding on each side of one (the region profile), whether the band is the
/// wide 2.4 GHz one, and the region's default preset. The arithmetic is done in 32-bit floats like the
/// firmware's, so a count on the edge of a rounding step comes out the same.
/// </summary>
public static class LoraSlotRules
{
    private readonly record struct Region(float Start, float End, float Spacing, float Padding, bool Wide, int DefaultPreset);

    private static Region Std(float start, float end, bool wide = false) => new(start, end, 0f, 0f, wide, 0);

    // RegionCode (config.proto) → the entry of the firmware's table. UA_868, EU_874 and EU_917 are not in it.
    private static readonly Dictionary<int, Region> Table = new()
    {
        [1] = Std(902.0f, 928.0f),                                  // US
        [2] = Std(433.0f, 434.0f),                                  // EU_433
        [3] = Std(869.4f, 869.65f),                                 // EU_868 (PROFILE_EU868: no gap, no padding)
        [4] = Std(470.0f, 510.0f),                                  // CN
        [5] = Std(920.5f, 923.5f),                                  // JP
        [6] = Std(915.0f, 928.0f),                                  // ANZ
        [7] = Std(920.0f, 923.0f),                                  // KR
        [8] = Std(920.0f, 925.0f),                                  // TW
        [9] = Std(868.7f, 869.2f),                                  // RU
        [10] = Std(865.0f, 867.0f),                                 // IN
        [11] = Std(864.0f, 868.0f),                                 // NZ_865
        [12] = Std(920.0f, 925.0f),                                 // TH
        [13] = Std(2400.0f, 2483.5f, wide: true),                   // LORA_24
        [14] = Std(433.0f, 434.7f),                                 // UA_433
        [16] = Std(433.0f, 435.0f),                                 // MY_433
        [17] = Std(919.0f, 924.0f),                                 // MY_919
        [18] = Std(917.0f, 925.0f),                                 // SG_923
        [19] = Std(433.0f, 434.7f),                                 // PH_433
        [20] = Std(868.0f, 869.4f),                                 // PH_868
        [21] = Std(915.0f, 918.0f),                                 // PH_915
        [22] = Std(433.05f, 434.79f),                               // ANZ_433
        [23] = Std(433.075f, 434.775f),                             // KZ_433
        [24] = Std(863.0f, 868.0f),                                 // KZ_863
        [25] = Std(865.0f, 868.0f),                                 // NP_865
        [26] = Std(902.0f, 907.5f),                                 // BR_902
        [27] = new(144.0f, 146.0f, 0f, 0.0022f, false, 14),         // ITU1_2M (PROFILE_HAM_20KHZ, TINY_FAST)
        [28] = new(144.0f, 148.0f, 0f, 0.0022f, false, 14),         // ITU2_2M
        [29] = new(865.6f, 867.6f, 0.4f, 0.0375f, false, 10),       // EU_866 (PROFILE_LITE, LITE_FAST)
        [32] = new(869.4f, 869.65f, 0f, 0.0104f, false, 13),        // EU_N_868 (PROFILE_NARROW, NARROW_SLOW)
        [33] = new(144.0f, 148.0f, 0f, 0.0022f, false, 14),         // ITU3_2M
        [34] = new(430.0f, 440.0f, 0f, 0.01875f, false, 13),        // ITU1_70CM (PROFILE_HAM_100KHZ, NARROW_SLOW)
        [35] = new(420.0f, 450.0f, 0f, 0.01875f, false, 13),        // ITU2_70CM
        [36] = new(430.0f, 450.0f, 0f, 0.01875f, false, 13),        // ITU3_70CM
        [37] = new(220.0f, 225.0f, 0f, 0.01875f, false, 13),        // ITU2_125CM
    };

    /// <summary>The regions of the table.</summary>
    public static IReadOnlyCollection<int> Regions => Table.Keys;

    /// <summary>The table entry of a region as plain numbers (for the test that compares it with the
    /// firmware source), or null.</summary>
    public static (float Start, float End, float Spacing, float Padding, bool Wide, int DefaultPreset)? Entry(int region) =>
        Table.TryGetValue(region, out var r) ? (r.Start, r.End, r.Spacing, r.Padding, r.Wide, r.DefaultPreset) : null;

    /// <summary>Bandwidth of a preset in kHz (<c>modemPresetToParams</c> in MeshRadio.h).</summary>
    public static float PresetBandwidthKHz(int preset, bool wide) => preset switch
    {
        8 or 9 or 16 => wide ? 1625.0f : 500.0f,          // SHORT_TURBO, LONG_TURBO, MEDIUM_TURBO
        3 or 4 or 5 or 6 => wide ? 812.5f : 250.0f,       // MEDIUM_SLOW, MEDIUM_FAST, SHORT_SLOW, SHORT_FAST
        1 or 7 => wide ? 406.25f : 125.0f,                // LONG_SLOW, LONG_MODERATE
        10 or 11 => 125f,                                 // LITE_FAST, LITE_SLOW
        12 or 13 => 62.5f,                                // NARROW_FAST, NARROW_SLOW
        14 or 15 => 15.6f,                                // TINY_FAST, TINY_SLOW
        _ => wide ? 812.5f : 250.0f,                      // LONG_FAST, and anything the firmware does not know
    };

    /// <summary>The <c>bandwidth</c> field in kHz (<c>bwCodeToKHz</c>): a few codes stand for a fraction.</summary>
    public static float BandwidthCodeKHz(uint code) => code switch
    {
        8 => 7.8f, 10 => 10.4f, 16 => 15.6f, 21 => 20.8f, 31 => 31.25f, 42 => 41.7f, 62 => 62.5f,
        200 => 203.125f, 400 => 406.25f, 800 => 812.5f, 1600 => 1625.0f,
        _ => code,
    };

    /// <summary>The number of frequency slots, or null for a region this table does not hold (UNSET
    /// included: it is no band).</summary>
    /// <param name="bandwidthCode">The <c>bandwidth</c> field; only used without a preset.</param>
    public static uint? SlotCount(int region, bool usePreset, int preset, uint bandwidthCode)
    {
        if (!Table.TryGetValue(region, out var r)) return null;
        float bwKHz;
        if (usePreset)
        {
            bwKHz = PresetBandwidthKHz(preset, r.Wide);
        }
        else
        {
            bwKHz = BandwidthCodeKHz(bandwidthCode);
            if (bwKHz <= 0f) bwKHz = 250.0f;   // clampBandwidthKHz
        }
        float edges = r.Spacing + (r.Padding * 2);
        // a bandwidth of its own that is wider than the band runs at the region's default
        if (!usePreset && (r.End - r.Start) < edges + (bwKHz / 1000))
            bwKHz = PresetBandwidthKHz(r.DefaultPreset, r.Wide);
        float slots = (r.End - r.Start + r.Spacing) / (edges + (bwKHz / 1000));
        return (uint)Math.Round(slots, MidpointRounding.AwayFromZero);
    }
}
