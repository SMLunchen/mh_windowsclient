using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Google.Protobuf;
using Meshtastic.Protobufs;
using MeshhessenClient.Services;

namespace MeshhessenClient;

/// <summary>
/// Saving. Three steps, strictly in this order: (1) every field is read and checked, and the first one that
/// cannot be read or is out of range stops everything before a single byte went out; (2) each section is
/// built as a clone of what the node reported plus the values of its page; (3) the sections that differ
/// from what the node reported are written, each one whole.
/// <para>Our own node: inside one edit transaction. A remote node: a single section on its own, without
/// begin and commit (as the Android app writes a page; the node then restarts only when that section needs
/// it); several sections inside begin and commit, each one waiting for the node's answer before the next
/// goes out. A change that ends this client's access (licensed operation, removal of the own admin key) is
/// only saved alone. A page that was not read is never written.</para>
/// </summary>
public partial class NodeConfigWindow
{
    /// <summary>A field that stops the save: what to tell the user, and where the field is.</summary>
    public sealed record FormError(string Message, string Page, Control? Field);

    /// <summary>Things a save does that the user has to agree to first.</summary>
    [Flags]
    public enum SaveWarning
    {
        None = 0,
        LicensedOn = 1,       // channel keys are removed, PKI goes, a new key pair may be made
        ManagedOn = 2,        // the node ignores local admin from then on
        RouterRole = 4,       // ROUTER / ROUTER_LATE
        RepeaterRole = 8,     // REPEATER / ROUTER_CLIENT: the firmware turns them into CLIENT
        NewPrivateKey = 16,
        /// <summary>A remote node: the admin key this client uses is missing from the new list.</summary>
        RemovesOwnAdminKey = 32,
    }

    public sealed class SavePlan
    {
        public SettingsSavePlan Sections { get; } = new();
        public SaveWarning Warnings { get; set; }
        public byte[]? NewPrivateKey { get; set; }
        /// <summary>The device role changes: the firmware then sets other sections to that role's defaults.</summary>
        public bool RoleChanged { get; set; }
        /// <summary>Region, preset or the radio parameters change: a remote node answers on the new settings.</summary>
        public bool RadioChanged { get; set; }
        /// <summary>The region changes: the firmware may rewrite the MQTT root topic with it.</summary>
        public bool RegionChanged { get; set; }
        /// <summary>The display is switched to colour mode: the firmware switches Bluetooth off with it.</summary>
        public bool DisplayColorOn { get; set; }
        /// <summary>Licensed operation is switched on with <c>set_ham_mode</c> (our own node).</summary>
        public bool HamMode { get; set; }
    }

    private FormError? _formError;

    private void Fail(string page, string labelKey, Control? field, string detailKey, params string[] args)
    {
        if (_formError != null) return;   // the first problem is the one shown
        string label = Loc(labelKey);
        _formError = new FormError(Loc("StrNcFieldProblem", label, Loc(detailKey, args)), page, field);
    }

    private void FailValue(string page, string labelKey, TextBox box, string allowedKey, params string[] args)
    {
        if (_formError != null) return;
        _formError = new FormError(Loc("StrNcFieldInvalid", Loc(labelKey), box.Text.Trim(), Loc(allowedKey, args)), page, box);
    }

    // ── readers: an untouched box is the loaded value; a touched one is read strictly ──

    private uint ReadU(TextBox box, uint loaded, string page, string labelKey, uint min, uint max, uint? emptyIs = 0)
    {
        if (Untouched(box)) return loaded;
        string text = box.Text.Trim();
        if (text.Length == 0 && emptyIs is { } empty) return empty;
        if (SettingsNumber.TryUInt(text, out uint value) && ((value >= min && value <= max) || value == loaded)) return value;
        FailValue(page, labelKey, box, "StrNcAllowedRange", Number(min), Number(max));
        return loaded;
    }

    private int ReadI(TextBox box, int loaded, string page, string labelKey, int min, int max)
    {
        if (Untouched(box)) return loaded;
        string text = box.Text.Trim();
        if (text.Length == 0) return 0;
        if (SettingsNumber.TryInt(text, out int value) && ((value >= min && value <= max) || value == loaded)) return value;
        FailValue(page, labelKey, box, "StrNcAllowedRange",
            min.ToString(CultureInfo.InvariantCulture), max.ToString(CultureInfo.InvariantCulture));
        return loaded;
    }

    /// <summary>A duration. <paramref name="minNonZero"/>: 0 is always allowed (it means "firmware default"
    /// or "off"), anything else has to reach this many seconds.</summary>
    private uint ReadDur(TextBox box, uint loaded, string page, string labelKey, uint minNonZero = 0, uint max = uint.MaxValue)
    {
        if (Untouched(box)) return loaded;
        if (!DurationText.TryParse(box.Text, out uint value, NeverWord))
        {
            FailValue(page, labelKey, box, "StrNcAllowedDuration");
            return loaded;
        }
        // "never" stays the number the node had (INT32_MAX and UINT32_MAX both mean it)
        if (DurationText.IsNever(value) && DurationText.IsNever(loaded)) return loaded;
        if (value == loaded) return value;
        if (value != 0 && value < minNonZero)
        {
            FailValue(page, labelKey, box, "StrNcAllowedZeroOrMin", Duration(minNonZero));
            return loaded;
        }
        if (value > max && !DurationText.IsNever(value))
        {
            FailValue(page, labelKey, box, "StrNcAllowedRange", "0", Duration(max));
            return loaded;
        }
        return value;
    }

    private float ReadF(TextBox box, float loaded, string page, string labelKey, float min, float max)
    {
        if (Untouched(box)) return loaded;
        string text = box.Text.Trim();
        if (text.Length == 0) return 0f;
        if (SettingsNumber.TryFloat(text, out float value) && ((value >= min && value <= max) || value == 0f || value == loaded)) return value;
        FailValue(page, labelKey, box, "StrNcAllowedDecimal",
            min.ToString(CultureInfo.InvariantCulture), max.ToString(CultureInfo.InvariantCulture));
        return loaded;
    }

    /// <summary>A text with a byte limit of the firmware. Too long is refused, not cut: the node would
    /// drop the whole section.</summary>
    private string ReadText(TextBox box, string? loaded, string page, string labelKey, int maxBytes)
    {
        if (Untouched(box)) return loaded ?? string.Empty;
        string text = box.Text.Trim();
        if (!SettingsLimits.Fits(text, maxBytes))
            Fail(page, labelKey, box, "StrNcTooLong", Utf8Text.ByteCount(text).ToString(), maxBytes.ToString());
        return text;
    }

    private uint ReadIp(TextBox box, uint loaded, string page, string labelKey)
    {
        if (Untouched(box)) return loaded;
        if (Ipv4Text.TryParse(box.Text, out uint packed)) return packed;
        FailValue(page, labelKey, box, "StrNcAllowedIp");
        return loaded;
    }

    private static T Pick<T>(ComboBox combo) where T : struct, Enum => (T)Enum.ToObject(typeof(T), GetComboBoxTag(combo));

    private void Add(SavePlan plan, string page, IMessage? loaded, Config built, Action applied, bool endsAccess = false) =>
        plan.Sections.Add(new SettingsSection(PageName(page), loaded, InnerOf(built), t => t.SetConfigAsync(built), onWritten: applied)
            { Page = page, EndsAccess = endsAccess });

    private void Add(SavePlan plan, string page, IMessage? loaded, ModuleConfig built, Action applied) =>
        plan.Sections.Add(new SettingsSection(PageName(page), loaded, InnerOf(built), t => t.SetModuleConfigAsync(built), onWritten: applied)
            { Page = page });

    private static IMessage InnerOf(Config c) => c.PayloadVariantCase switch
    {
        Config.PayloadVariantOneofCase.Device => c.Device,
        Config.PayloadVariantOneofCase.Position => c.Position,
        Config.PayloadVariantOneofCase.Power => c.Power,
        Config.PayloadVariantOneofCase.Network => c.Network,
        Config.PayloadVariantOneofCase.Display => c.Display,
        Config.PayloadVariantOneofCase.Lora => c.Lora,
        Config.PayloadVariantOneofCase.Bluetooth => c.Bluetooth,
        Config.PayloadVariantOneofCase.Security => c.Security,
        _ => c,
    };

    private static IMessage InnerOf(ModuleConfig m) => m.PayloadVariantCase switch
    {
        ModuleConfig.PayloadVariantOneofCase.Mqtt => m.Mqtt,
        ModuleConfig.PayloadVariantOneofCase.Serial => m.Serial,
        ModuleConfig.PayloadVariantOneofCase.ExternalNotification => m.ExternalNotification,
        ModuleConfig.PayloadVariantOneofCase.StoreForward => m.StoreForward,
        ModuleConfig.PayloadVariantOneofCase.RangeTest => m.RangeTest,
        ModuleConfig.PayloadVariantOneofCase.Telemetry => m.Telemetry,
        ModuleConfig.PayloadVariantOneofCase.CannedMessage => m.CannedMessage,
        ModuleConfig.PayloadVariantOneofCase.Audio => m.Audio,
        ModuleConfig.PayloadVariantOneofCase.RemoteHardware => m.RemoteHardware,
        ModuleConfig.PayloadVariantOneofCase.NeighborInfo => m.NeighborInfo,
        ModuleConfig.PayloadVariantOneofCase.AmbientLighting => m.AmbientLighting,
        ModuleConfig.PayloadVariantOneofCase.DetectionSensor => m.DetectionSensor,
        ModuleConfig.PayloadVariantOneofCase.Paxcounter => m.Paxcounter,
        ModuleConfig.PayloadVariantOneofCase.TrafficManagement => m.TrafficManagement,
        ModuleConfig.PayloadVariantOneofCase.Tak => m.Tak,
        ModuleConfig.PayloadVariantOneofCase.MeshBeacon => m.MeshBeacon,
        _ => m,
    };

    /// <summary>
    /// Reads the whole form. Returns the sections of the save in writing order, or null with
    /// <paramref name="error"/> when a field stops it. Nothing is sent here and no question is asked.
    /// </summary>
    public SavePlan? BuildSavePlan(out FormError? error)
    {
        _formError = null;
        var plan = new SavePlan();
        string fw = _target.FirmwareVersion ?? "";

        // ── Owner ──
        if (_loadedOwner != null)
        {
            var o = _loadedOwner.Clone();
            o.LongName = ReadText(LongNameTextBox, _loadedOwner.LongName, "User", "StrNcLongName", SettingsLimits.LongName(fw));
            o.ShortName = ReadText(ShortNameTextBox, _loadedOwner.ShortName, "User", "StrNcShortName", Utf8Text.ShortNameMaxBytes);
            // an empty name is not written by the firmware (it keeps the old one) while the client said "saved"
            if (o.LongName.Length == 0) Fail("User", "StrNcLongName", LongNameTextBox, "StrNcMustNotBeEmpty");
            if (o.ShortName.Length == 0) Fail("User", "StrNcShortName", ShortNameTextBox, "StrNcMustNotBeEmpty");
            o.IsLicensed = IsLicensedCheckBox.IsChecked == true;
            // an optional field: writing "false" into a record that had none is already another message
            bool unmessagable = IsUnmessagableCheckBox.IsChecked == true;
            if (o.IsUnmessagable != unmessagable) o.IsUnmessagable = unmessagable;
            bool licensedOn = o.IsLicensed && !_loadedOwner.IsLicensed;
            if (licensedOn) plan.Warnings |= SaveWarning.LicensedOn;
            if (licensedOn && HamModeOffered)
            {
                // Our own node, as the Android app does it: set_ham_mode with the call sign. The firmware
                // builds the name from the call sign and the optional long name behind "//", and takes TX
                // power and override frequency from the message: the node's own values go back to it.
                string call = HamCallSignTextBox.Text.Trim();
                string rest = o.LongName == call ? string.Empty : o.LongName;
                if (call.Length == 0)
                    Fail("User", "StrRnHamCallSign", HamCallSignTextBox, "StrNcMustNotBeEmpty");
                else if (!SettingsLimits.Fits(call, SettingsLimits.HamCallSign))
                    Fail("User", "StrRnHamCallSign", HamCallSignTextBox, "StrNcTooLong", Utf8Text.ByteCount(call).ToString(), SettingsLimits.HamCallSign.ToString());
                else if (!SettingsLimits.Fits(rest, SettingsLimits.HamLongName))
                    Fail("User", "StrNcLongName", LongNameTextBox, "StrRnHamNameTooLong", Utf8Text.ByteCount(rest).ToString(), SettingsLimits.HamLongName.ToString());
                var ham = new HamParameters
                {
                    CallSign = call, ShortName = o.ShortName, LongName = rest,
                    TxPower = _loadedLora!.TxPower, Frequency = _loadedLora.OverrideFrequency,
                };
                // what the node holds after set_ham_mode, and what the page wants on top of it
                var afterHam = _loadedOwner.Clone();
                afterHam.LongName = rest.Length > 0 ? $"{call}//{rest}" : call;
                afterHam.ShortName = o.ShortName;
                afterHam.IsLicensed = true;
                var wanted = o.Clone();
                wanted.LongName = afterHam.LongName;
                plan.HamMode = true;
                plan.Sections.Add(new SettingsSection(Loc("StrRnHamSection"), null, ham, t => t.SetHamModeAsync(ham)!,
                    onWritten: () => ShowOwner(afterHam)) { Page = "User" });
                // set_ham_mode knows the names only: anything else changed on the page follows as the owner record
                plan.Sections.Add(new SettingsSection(PageName("User"), afterHam, wanted, t => t.SetOwnerAsync(wanted),
                    onWritten: () => ShowOwner(wanted)) { Page = "User" });
            }
            else
            {
                // on a remote node licensed operation ends encrypted admin: it may not share a save with anything else
                plan.Sections.Add(new SettingsSection(PageName("User"), _loadedOwner, o, t => t.SetOwnerAsync(o), onWritten: () => ShowOwner(o))
                    { Page = "User", EndsAccess = licensedOn && !_target.IsLocal });
            }
        }

        // ── Device ──
        if (_loadedDevice != null)
        {
            var was = _loadedDevice;
            var c = was.Clone();
            c.Role = Pick<Role>(RoleComboBox);
            c.RebroadcastMode = Pick<RebroadcastMode>(RebroadcastComboBox);
            c.NodeInfoBroadcastSecs = ReadDur(NodeInfoIntervalTextBox, was.NodeInfoBroadcastSecs, "Device", "StrNcNodeInfoInterval");
            c.Tzdef = ReadText(TzdefTextBox, was.Tzdef, "Device", "StrNcTimezone", SettingsLimits.Tzdef);
            c.LedHeartbeatDisabled = LedHeartbeatCheckBox.IsChecked == true;
            c.DoubleTapAsButtonPress = DoubleTapCheckBox.IsChecked == true;
            c.DisableTripleClick = DisableTripleClickCheckBox.IsChecked == true;
            c.ButtonGpio = ReadU(ButtonGpioTextBox, was.ButtonGpio, "Device", "StrNcButtonGpio", 0, 255);
            c.BuzzerGpio = ReadU(BuzzerGpioTextBox, was.BuzzerGpio, "Device", "StrNcBuzzerGpio", 0, 255);
            c.BuzzerMode = Pick<Config.Types.DeviceConfig.Types.BuzzerMode>(BuzzerModeComboBox);
            if (c.Role != was.Role)
            {
                plan.RoleChanged = true;
                if (c.Role is Role.Router or Role.RouterLate) plan.Warnings |= SaveWarning.RouterRole;
                if (c.Role is Role.Repeater or Role.RouterClient) plan.Warnings |= SaveWarning.RepeaterRole;
            }
            Add(plan, "Device", was, new Config { Device = c }, () => ShowDevice(c));
        }

        // ── Position, and the fixed position that belongs to it ──
        if (_loadedPosition != null)
        {
            var was = _loadedPosition;
            var c = was.Clone();
            c.GpsMode = Pick<GpsMode>(GpsModeComboBox);
            c.FixedPosition = FixedPositionCheckBox.IsChecked == true;
            c.PositionBroadcastSecs = ReadDur(PosBroadcastSecsTextBox, was.PositionBroadcastSecs, "Position", "StrNcPosBroadcast");
            c.PositionBroadcastSmartEnabled = SmartBroadcastCheckBox.IsChecked == true;
            c.BroadcastSmartMinimumDistance = ReadU(MinDistanceTextBox, was.BroadcastSmartMinimumDistance, "Position", "StrNcMinDistance", 0, uint.MaxValue);
            c.BroadcastSmartMinimumIntervalSecs = ReadDur(MinIntervalSecsTextBox, was.BroadcastSmartMinimumIntervalSecs, "Position", "StrNcMinIntervalSecs");
            c.GpsUpdateInterval = ReadDur(GpsUpdateIntervalTextBox, was.GpsUpdateInterval, "Position", "StrNcGpsUpdateInterval");
            c.RxGpio = ReadU(GpsRxGpioTextBox, was.RxGpio, "Position", "StrNcRxGpio", 0, 255);
            c.TxGpio = ReadU(GpsTxGpioTextBox, was.TxGpio, "Position", "StrNcTxGpioPos", 0, 255);
            c.GpsEnGpio = ReadU(GpsEnGpioTextBox, was.GpsEnGpio, "Position", "StrNcGpsEnGpio", 0, 255);
            c.PositionFlags = PositionFlagBits.Combine(was.PositionFlags,
                PositionFlagsPanel.Children.OfType<CheckBox>().Where(b => b.Tag is uint).Select(b => ((uint)b.Tag, b.IsChecked == true)));

            // The coordinates travel in their own message. Android's position page does the same and in this
            // order: set_fixed_position (only when the coordinates changed) or remove_fixed_position (when the
            // tick went away), then the position section, always.
            bool coordsUntouched = Untouched(FixedLatTextBox) && Untouched(FixedLonTextBox) && Untouched(FixedAltTextBox);
            var action = FixedPositionPlan.Decide(was.FixedPosition, c.FixedPosition,
                _loadedFixedPosition, FixedLatTextBox.Text, FixedLonTextBox.Text, FixedAltTextBox.Text, out var typed);
            if (c.FixedPosition && was.FixedPosition && coordsUntouched) action = FixedPositionPlan.Action.None;
            switch (action)
            {
                case FixedPositionPlan.Action.CoordinatesMissing:
                    Fail("Position", "StrNcFixedPosGroupHeader", FixedLatTextBox, "StrNcFixedCoordsMissing");
                    break;
                case FixedPositionPlan.Action.CoordinatesOutOfRange:
                    Fail("Position", "StrNcFixedPosGroupHeader", FixedLatTextBox, "StrNcFixedCoordsRange");
                    break;
                case FixedPositionPlan.Action.Set:
                    plan.Sections.Add(new SettingsSection(Loc("StrNcSectionFixedPosition"), null,
                        new Position { LatitudeI = typed.LatI, LongitudeI = typed.LonI, Altitude = typed.Alt },
                        t => t.SetFixedPositionAsync(typed.LatI, typed.LonI, typed.Alt),
                        onWritten: () => _loadedFixedPosition = typed) { Page = "Position" });
                    break;
                case FixedPositionPlan.Action.Remove:
                    plan.Sections.Add(new SettingsSection(Loc("StrNcSectionFixedPosition"), null, new Position(),
                        t => t.RemoveFixedPositionAsync()) { Page = "Position" });
                    break;
            }
            bool withFixed = action is FixedPositionPlan.Action.Set or FixedPositionPlan.Action.Remove;
            var built = new Config { Position = c };
            plan.Sections.Add(new SettingsSection(PageName("Position"), was, c, t => t.SetConfigAsync(built),
                force: withFixed, onWritten: () => { ShowPositionKeepingCoords(c); }) { Page = "Position" });
        }

        // ── Power ──
        if (_loadedPower != null)
        {
            var was = _loadedPower;
            var c = was.Clone();
            c.IsPowerSaving = PowerSavingCheckBox.IsChecked == true;
            // the firmware raises 1 to 29 seconds to 30 without saying so
            c.OnBatteryShutdownAfterSecs = ReadDur(ShutdownAfterSecsTextBox, was.OnBatteryShutdownAfterSecs, "Power", "StrNcShutdownAfterSecs", minNonZero: 30);
            c.WaitBluetoothSecs = ReadDur(WaitBtSecsTextBox, was.WaitBluetoothSecs, "Power", "StrNcWaitBtSecs");
            c.SdsSecs = ReadDur(SdsSecsTextBox, was.SdsSecs, "Power", "StrNcSdsSecs");
            c.LsSecs = ReadDur(LsSecsTextBox, was.LsSecs, "Power", "StrNcLsSecs");
            c.MinWakeSecs = ReadDur(MinWakeSecsTextBox, was.MinWakeSecs, "Power", "StrNcMinWakeSecs");
            c.AdcMultiplierOverride = ReadF(AdcMultTextBox, was.AdcMultiplierOverride, "Power", "StrNcAdcMult", 1f, 10f);
            if (!Untouched(BatteryInaAddrTextBox))
            {
                string ina = BatteryInaAddrTextBox.Text.Trim();
                if (ina.Length == 0) c.DeviceBatteryInaAddress = 0;
                else if (SettingsNumber.TryHexOrDecimal(ina, out uint address) && address <= 127) c.DeviceBatteryInaAddress = address;
                else FailValue("Power", "StrNcBatteryInaAddr", BatteryInaAddrTextBox, "StrNcAllowedI2c");
            }
            Add(plan, "Power", was, new Config { Power = c }, () => ShowPower(c));
        }

        // ── Network ──
        if (_loadedNetwork != null)
        {
            var was = _loadedNetwork;
            var c = was.Clone();
            c.WifiEnabled = WifiEnabledCheckBox.IsChecked == true;
            c.WifiSsid = ReadText(WifiSsidTextBox, was.WifiSsid, "Network", "StrNcWifiSsid", SettingsLimits.WifiSsid);
            c.WifiPsk = ReadText(WifiPskBox, was.WifiPsk, "Network", "StrNcWifiPsk", SettingsLimits.WifiPsk);
            c.NtpServer = ReadText(NtpServerTextBox, was.NtpServer, "Network", "StrNcNtpServer", SettingsLimits.NtpServer);
            c.EthEnabled = EthEnabledCheckBox.IsChecked == true;
            c.AddressMode = Pick<Config.Types.NetworkConfig.Types.AddressMode>(AddressModeComboBox);
            c.RsyslogServer = ReadText(RsyslogServerTextBox, was.RsyslogServer, "Network", "StrNcRsyslogServer", SettingsLimits.RsyslogServer);
            c.EnabledProtocols = UdpBroadcastCheckBox.IsChecked == true ? was.EnabledProtocols | 1u : was.EnabledProtocols & ~1u;
            c.Ipv6Enabled = Ipv6EnabledCheckBox.IsChecked == true;

            var ipWas = was.Ipv4Config;
            uint ip = ReadIp(Ipv4IpTextBox, ipWas?.Ip ?? 0, "Network", "StrNcIpv4Ip");
            uint gateway = ReadIp(Ipv4GatewayTextBox, ipWas?.Gateway ?? 0, "Network", "StrNcIpv4Gateway");
            uint subnet = ReadIp(Ipv4SubnetTextBox, ipWas?.Subnet ?? 0, "Network", "StrNcIpv4Subnet");
            uint dns = ReadIp(Ipv4DnsTextBox, ipWas?.Dns ?? 0, "Network", "StrNcIpv4Dns");
            // only touched when a value differs: an empty sub-message is not the same bytes as none
            bool ipChanged = ip != (ipWas?.Ip ?? 0) || gateway != (ipWas?.Gateway ?? 0) || subnet != (ipWas?.Subnet ?? 0) || dns != (ipWas?.Dns ?? 0);
            if (ipChanged)
                c.Ipv4Config = new Config.Types.NetworkConfig.Types.IpV4Config { Ip = ip, Gateway = gateway, Subnet = subnet, Dns = dns };
            bool staticNow = c.AddressMode == Config.Types.NetworkConfig.Types.AddressMode.Static;
            bool staticChanged = c.AddressMode != was.AddressMode || ipChanged;
            // STATIC without an address: the firmware then asks DHCP after all, and the page says "static"
            if (staticNow && staticChanged && (ip == 0 || gateway == 0 || subnet == 0))
                Fail("Network", "StrNcIpv4Header", Ipv4IpTextBox, "StrNcIpv4Incomplete");
            Add(plan, "Network", was, new Config { Network = c }, () => ShowNetwork(c));
        }

        // ── Display ──
        if (_loadedDisplay != null)
        {
            var was = _loadedDisplay;
            var c = was.Clone();
            c.ScreenOnSecs = ReadDur(ScreenOnSecsTextBox, was.ScreenOnSecs, "Display", "StrNcScreenOnSecs");
            c.AutoScreenCarouselSecs = ReadDur(AutoCarouselSecsTextBox, was.AutoScreenCarouselSecs, "Display", "StrNcAutoCarouselSecs");
            c.CompassNorthTop = CompassNorthTopCheckBox.IsChecked == true;
            c.FlipScreen = FlipScreenCheckBox.IsChecked == true;
            c.HeadingBold = HeadingBoldCheckBox.IsChecked == true;
            c.WakeOnTapOrMotion = WakeOnTapCheckBox.IsChecked == true;
            c.Use12HClock = Use12hClockCheckBox.IsChecked == true;
            c.UseLongNodeName = UseLongNodeNameCheckBox.IsChecked == true;
            c.EnableMessageBubbles = MessageBubblesCheckBox.IsChecked == true;
            c.BearingsViewRadar = BearingsRadarCheckBox.IsChecked == true;
            c.RadarFavoritesOnly = RadarFavoritesCheckBox.IsChecked == true;
            c.Units = Pick<Config.Types.DisplayConfig.Types.DisplayUnits>(DisplayUnitsComboBox);
            c.Displaymode = Pick<Config.Types.DisplayConfig.Types.DisplayMode>(DisplayModeComboBox);
            c.Oled = Pick<Config.Types.DisplayConfig.Types.OledType>(OledTypeComboBox);
            c.CompassOrientation = Pick<Config.Types.DisplayConfig.Types.CompassOrientation>(CompassOrientationComboBox);
            plan.DisplayColorOn = c.Displaymode == Config.Types.DisplayConfig.Types.DisplayMode.Color && was.Displaymode != c.Displaymode;
            Add(plan, "Display", was, new Config { Display = c }, () => ShowDisplay(c));
        }

        // ── Bluetooth ──
        if (_loadedBluetooth != null)
        {
            var was = _loadedBluetooth;
            var c = was.Clone();
            c.Enabled = BtEnabledCheckBox.IsChecked == true;
            c.Mode = Pick<Config.Types.BluetoothConfig.Types.PairingMode>(BtModeComboBox);
            bool fixedPin = c.Mode == Config.Types.BluetoothConfig.Types.PairingMode.FixedPin;
            string pinText = BtFixedPinTextBox.Text.Trim();
            if (Untouched(BtFixedPinTextBox)) { /* as the node has it */ }
            else if (pinText.Length == 0 && !fixedPin) { /* no fixed PIN wanted: the stored one stays */ }
            else if (SettingsNumber.TryPin(pinText, out uint pin)) c.FixedPin = pin;
            else FailValue("Bluetooth", "StrNcBtFixedPinLabel", BtFixedPinTextBox, "StrNcAllowedPin");
            // switching to a fixed PIN without one: nobody could pair any more
            if (fixedPin && was.Mode != c.Mode && c.FixedPin == 0)
                FailValue("Bluetooth", "StrNcBtFixedPinLabel", BtFixedPinTextBox, "StrNcAllowedPin");
            Add(plan, "Bluetooth", was, new Config { Bluetooth = c }, () => ShowBluetooth(c));
        }

        // ── MQTT ──
        if (_loadedMqtt != null)
        {
            var was = _loadedMqtt;
            var c = was.Clone();
            c.Enabled = MqttEnabledCheckBox.IsChecked == true;
            c.Address = ReadText(MqttAddressTextBox, was.Address, "Mqtt", "StrNcMqttServer", SettingsLimits.MqttAddress);
            c.Username = ReadText(MqttUsernameTextBox, was.Username, "Mqtt", "StrNcMqttUsername", SettingsLimits.MqttUsername);
            c.Password = ReadText(MqttPasswordBox, was.Password, "Mqtt", "StrNcMqttPassword", SettingsLimits.MqttPassword);
            c.EncryptionEnabled = MqttEncryptionCheckBox.IsChecked == true;
            c.JsonEnabled = MqttJsonCheckBox.IsChecked == true;
            c.TlsEnabled = MqttTlsCheckBox.IsChecked == true;
            c.Root = ReadText(MqttRootTextBox, was.Root, "Mqtt", "StrNcMqttRootTopic", SettingsLimits.MqttRoot);
            c.ProxyToClientEnabled = MqttProxyCheckBox.IsChecked == true;
            // Map report: the switch, the consent (should_report_location, FW 2.6.8+), precision and interval.
            // Only when one of the four was changed: applying them also normalises precision and interval,
            // and that alone is no reason to write the section.
            var mapForm = (MqttMapReportingCheckBox.IsChecked == true, MqttMapConsentCheckBox.IsChecked == true,
                (uint)GetComboBoxTag(MqttMapReportPrecisionComboBox), (uint)GetComboBoxTag(MqttMapIntervalComboBox));
            if (mapForm != MapReportOf(was))
                MapReportRules.Apply(c, mapForm.Item1, mapForm.Item2, mapForm.Item3, mapForm.Item4);
            if (MapReportRules.ConsentMissing(mapForm.Item1, mapForm.Item2) && _formError == null)
            {
                UpdateMapConsentPanel();
                _formError = new FormError(Loc("StrNcMqttMapConsentNeeded"), "Mqtt", MqttMapConsentCheckBox);
            }
            Add(plan, "Mqtt", was, new ModuleConfig { Mqtt = c }, () => ShowMqtt(c));
        }

        // ── Telemetry ──
        if (_loadedTelemetry != null)
        {
            var was = _loadedTelemetry;
            var c = was.Clone();
            c.DeviceTelemetryEnabled = DeviceTelemetryEnabledCheckBox.IsChecked == true;
            c.DeviceUpdateInterval = ReadDur(DeviceTelemetryIntervalTextBox, was.DeviceUpdateInterval, "Telemetry", "StrNcDeviceTelemetry");
            c.EnvironmentMeasurementEnabled = EnvironmentMeasurementCheckBox.IsChecked == true;
            c.EnvironmentUpdateInterval = ReadDur(EnvironmentIntervalTextBox, was.EnvironmentUpdateInterval, "Telemetry", "StrNcEnvironmentInterval");
            c.EnvironmentScreenEnabled = EnvironmentScreenCheckBox.IsChecked == true;
            c.EnvironmentDisplayFahrenheit = FahrenheitCheckBox.IsChecked == true;
            c.AirQualityEnabled = AirQualityEnabledCheckBox.IsChecked == true;
            c.AirQualityInterval = ReadDur(AirQualityIntervalTextBox, was.AirQualityInterval, "Telemetry", "StrNcAirQualityInterval");
            c.AirQualityScreenEnabled = AirQualityScreenCheckBox.IsChecked == true;
            c.PowerMeasurementEnabled = PowerMeasurementCheckBox.IsChecked == true;
            c.PowerUpdateInterval = ReadDur(PowerIntervalTextBox, was.PowerUpdateInterval, "Telemetry", "StrNcPowerInterval");
            c.PowerScreenEnabled = PowerScreenCheckBox.IsChecked == true;
            c.HealthMeasurementEnabled = HealthMeasurementCheckBox.IsChecked == true;
            c.HealthUpdateInterval = ReadDur(HealthIntervalTextBox, was.HealthUpdateInterval, "Telemetry", "StrNcHealthInterval");
            c.HealthScreenEnabled = HealthScreenCheckBox.IsChecked == true;
            Add(plan, "Telemetry", was, new ModuleConfig { Telemetry = c }, () => ShowTelemetry(c));
        }

        // ── Neighbor Info ──
        if (_loadedNeighborInfo != null)
        {
            var was = _loadedNeighborInfo;
            var c = was.Clone();
            c.Enabled = NiEnabledCheckBox.IsChecked == true;
            c.UpdateInterval = ReadDur(NiIntervalTextBox, was.UpdateInterval, "NeighborInfo", "StrNcNiInterval");
            c.TransmitOverLora = NiTransmitLoraCheckBox.IsChecked == true;
            Add(plan, "NeighborInfo", was, new ModuleConfig { NeighborInfo = c }, () => ShowNeighborInfo(c));
        }

        // ── Store & Forward ──
        if (_loadedStoreForward != null)
        {
            var was = _loadedStoreForward;
            var c = was.Clone();
            c.Enabled = SfEnabledCheckBox.IsChecked == true;
            c.IsServer = SfIsServerCheckBox.IsChecked == true;
            c.Heartbeat = SfHeartbeatCheckBox.IsChecked == true;
            c.Records = ReadU(SfRecordsTextBox, was.Records, "StoreForward", "StrNcSfRecords", 0, uint.MaxValue);
            c.HistoryReturnMax = ReadU(SfHistoryMaxTextBox, was.HistoryReturnMax, "StoreForward", "StrNcSfHistoryMax", 0, uint.MaxValue);
            c.HistoryReturnWindow = ReadU(SfHistoryWindowTextBox, was.HistoryReturnWindow, "StoreForward", "StrNcSfHistoryWindow", 0, uint.MaxValue);
            Add(plan, "StoreForward", was, new ModuleConfig { StoreForward = c }, () => ShowStoreForward(c));
        }

        // ── External Notification, and its ringtone ──
        if (_loadedExtNotif != null)
        {
            var was = _loadedExtNotif;
            var c = was.Clone();
            c.Enabled = EnEnabledCheckBox.IsChecked == true;
            c.Output = ReadU(EnOutputTextBox, was.Output, "ExtNotif", "StrNcEnOutput", 0, 255);
            c.OutputVibra = ReadU(EnOutputVibraTextBox, was.OutputVibra, "ExtNotif", "StrNcEnOutputVibra", 0, 255);
            c.OutputBuzzer = ReadU(EnOutputBuzzerTextBox, was.OutputBuzzer, "ExtNotif", "StrNcEnOutputBuzzer", 0, 255);
            c.OutputMs = ReadU(EnOutputMsTextBox, was.OutputMs, "ExtNotif", "StrNcEnOutputMs", 0, uint.MaxValue);
            c.Active = EnActiveCheckBox.IsChecked == true;
            c.UsePwm = EnUsePwmCheckBox.IsChecked == true;
            c.UseI2SAsBuzzer = EnUseI2sCheckBox.IsChecked == true;
            c.AlertMessage = EnAlertMessageCheckBox.IsChecked == true;
            c.AlertMessageVibra = EnAlertMessageVibraCheckBox.IsChecked == true;
            c.AlertMessageBuzzer = EnAlertMessageBuzzerCheckBox.IsChecked == true;
            c.AlertBell = EnAlertBellCheckBox.IsChecked == true;
            c.AlertBellVibra = EnAlertBellVibraCheckBox.IsChecked == true;
            c.AlertBellBuzzer = EnAlertBellBuzzerCheckBox.IsChecked == true;
            c.NagTimeout = ReadDur(EnNagTimeoutTextBox, was.NagTimeout, "ExtNotif", "StrNcEnNagTimeout", max: 65535);
            Add(plan, "ExtNotif", was, new ModuleConfig { ExternalNotification = c }, () => ShowExtNotif(c));

            if (_loadedRingtone != null && !Untouched(EnRingtoneTextBox))
            {
                string ringtone = EnRingtoneTextBox.Text.Trim();
                if (!SettingsLimits.Fits(ringtone, SettingsLimits.Ringtone))
                    Fail("ExtNotif", "StrNcEnRingtone", EnRingtoneTextBox, "StrNcTooLong", Utf8Text.ByteCount(ringtone).ToString(), SettingsLimits.Ringtone.ToString());
                plan.Sections.Add(new SettingsSection(Loc("StrNcEnRingtone"),
                    new Google.Protobuf.WellKnownTypes.StringValue { Value = _loadedRingtone },
                    new Google.Protobuf.WellKnownTypes.StringValue { Value = ringtone },
                    t => t.SetRingtoneAsync(ringtone), onWritten: () => ShowRingtone(ringtone)) { Page = "ExtNotif" });
            }
        }

        // ── Canned Messages, and the messages themselves ──
        if (_loadedCannedMsg != null)
        {
            var was = _loadedCannedMsg;
            var c = was.Clone();
            c.Enabled = CmEnabledCheckBox.IsChecked == true;
            c.SendBell = CmSendBellCheckBox.IsChecked == true;
            c.AllowInputSource = ReadText(CmAllowInputSourceTextBox, was.AllowInputSource, "CannedMsg", "StrNcCmAllowInputSource", SettingsLimits.AllowInputSource);
            c.Rotary1Enabled = CmRotary1CheckBox.IsChecked == true;
            c.Updown1Enabled = CmUpdown1CheckBox.IsChecked == true;
            c.InputbrokerPinA = ReadU(CmPinATextBox, was.InputbrokerPinA, "CannedMsg", "StrNcCmPins", 0, 255);
            c.InputbrokerPinB = ReadU(CmPinBTextBox, was.InputbrokerPinB, "CannedMsg", "StrNcCmPins", 0, 255);
            c.InputbrokerPinPress = ReadU(CmPinPressTextBox, was.InputbrokerPinPress, "CannedMsg", "StrNcCmPins", 0, 255);
            c.InputbrokerEventCw = Pick<ModuleConfig.Types.CannedMessageConfig.Types.InputEventChar>(CmEventCwCombo);
            c.InputbrokerEventCcw = Pick<ModuleConfig.Types.CannedMessageConfig.Types.InputEventChar>(CmEventCcwCombo);
            c.InputbrokerEventPress = Pick<ModuleConfig.Types.CannedMessageConfig.Types.InputEventChar>(CmEventPressCombo);
            Add(plan, "CannedMsg", was, new ModuleConfig { CannedMessage = c }, () => ShowCannedMsg(c));

            if (_loadedCannedMessages != null && !Untouched(CmMessagesTextBox))
            {
                if (!CannedMessagesText.TryToStored(CmMessagesTextBox.Text, out string stored))
                    Fail("CannedMsg", "StrNcCmMessages", CmMessagesTextBox, "StrNcCmNoPipe");
                else if (!SettingsLimits.Fits(stored, SettingsLimits.CannedMessages))
                    Fail("CannedMsg", "StrNcCmMessages", CmMessagesTextBox, "StrNcTooLong", Utf8Text.ByteCount(stored).ToString(), SettingsLimits.CannedMessages.ToString());
                plan.Sections.Add(new SettingsSection(Loc("StrNcCmMessages"),
                    new Google.Protobuf.WellKnownTypes.StringValue { Value = _loadedCannedMessages },
                    new Google.Protobuf.WellKnownTypes.StringValue { Value = stored },
                    t => t.SetCannedMessagesAsync(stored), onWritten: () => ShowCannedMessages(stored)) { Page = "CannedMsg" });
            }
        }

        // ── Range Test ──
        if (_loadedRangeTest != null)
        {
            var was = _loadedRangeTest;
            var c = was.Clone();
            c.Enabled = RtEnabledCheckBox.IsChecked == true;
            c.Sender = ReadDur(RtSenderTextBox, was.Sender, "RangeTest", "StrNcRtSender");
            c.Save = RtSaveCheckBox.IsChecked == true;
            c.ClearOnReboot = RtClearOnRebootCheckBox.IsChecked == true;
            Add(plan, "RangeTest", was, new ModuleConfig { RangeTest = c }, () => ShowRangeTest(c));
        }

        // ── Serial ──
        if (_loadedSerial != null)
        {
            var was = _loadedSerial;
            var c = was.Clone();
            c.Enabled = SerEnabledCheckBox.IsChecked == true;
            c.Echo = SerEchoCheckBox.IsChecked == true;
            c.Rxd = ReadU(SerRxdTextBox, was.Rxd, "Serial", "StrNcSerRxd", 0, 255);
            c.Txd = ReadU(SerTxdTextBox, was.Txd, "Serial", "StrNcSerTxd", 0, 255);
            c.Baud = Pick<ModuleConfig.Types.SerialConfig.Types.Serial_Baud>(SerBaudComboBox);
            c.Timeout = ReadU(SerTimeoutTextBox, was.Timeout, "Serial", "StrNcSerTimeout", 0, uint.MaxValue);
            c.Mode = Pick<ModuleConfig.Types.SerialConfig.Types.Serial_Mode>(SerModeComboBox);
            c.OverrideConsoleSerialPort = SerOverrideConsoleCheckBox.IsChecked == true;
            Add(plan, "Serial", was, new ModuleConfig { Serial = c }, () => ShowSerial(c));
        }

        // ── Mesh Beacon (FW 2.8): broadcast_targets stay untouched ──
        if (_loadedMeshBeacon != null)
        {
            var was = _loadedMeshBeacon;
            var c = was.Clone();
            uint flags = was.Flags & ~7u;
            if (MbListenCheckBox.IsChecked == true)      flags |= 1;
            if (MbBroadcastCheckBox.IsChecked == true)   flags |= 2;
            if (MbLegacySplitCheckBox.IsChecked == true) flags |= 4;
            c.Flags = flags;
            c.BroadcastMessage = ReadText(MbMessageTextBox, was.BroadcastMessage, "MeshBeacon", "StrNcMbMessage", SettingsLimits.BeaconMessage);
            if (!Untouched(MbIntervalTextBox))
            {
                if (DurationText.TryParse(MbIntervalTextBox.Text, out uint every, NeverWord) && every >= 3600) c.BroadcastIntervalSecs = every;
                else FailValue("MeshBeacon", "StrNcMbInterval", MbIntervalTextBox, "StrNcAllowedMin", Duration(3600));
            }

            int presetTag = GetComboBoxTag(MbOfferPresetCombo);
            if (presetTag != (was.HasBroadcastOfferPreset ? (int)was.BroadcastOfferPreset : -1))
            {
                if (presetTag >= 0) c.BroadcastOfferPreset = (ModemPreset)presetTag;
                else c.ClearBroadcastOfferPreset();
            }
            if (!Untouched(MbOfferSlotTextBox))
            {
                string slotText = MbOfferSlotTextBox.Text.Trim();
                if (slotText.Length == 0) c.ClearBroadcastOfferFrequencySlot();
                else if (SettingsNumber.TryUInt(slotText, out uint slot) && slot is >= 1 and <= 65535) c.BroadcastOfferFrequencySlot = slot;
                else FailValue("MeshBeacon", "StrNcMbOfferSlot", MbOfferSlotTextBox, "StrNcAllowedRange", "1", "65535");
            }
            if (MbOfferChannelCombo.SelectedIndex != _beaconOfferInitialIndex)
            {
                int chTag = MbOfferChannelCombo.SelectedItem is ComboBoxItem ci && ci.Tag is int t ? t : -1;
                c.BroadcastOfferChannel = chTag >= 0 && _loadedChannels[chTag]?.Settings is { } offer
                    ? new ChannelSettings { Name = offer.Name, Psk = offer.Psk }
                    : null;
            }
            Add(plan, "MeshBeacon", was, new ModuleConfig { MeshBeacon = c }, () => ShowMeshBeacon(c));
        }

        // ── Audio ──
        if (_loadedAudio != null)
        {
            var was = _loadedAudio;
            var c = was.Clone();
            c.Codec2Enabled = AuEnabledCheckBox.IsChecked == true;
            c.Bitrate = Pick<ModuleConfig.Types.AudioConfig.Types.Audio_Baud>(AuBitrateCombo);
            c.PttPin = ReadU(AuPttTextBox, was.PttPin, "Audio", "StrNcAuPtt", 0, 255);
            c.I2SWs  = ReadU(AuI2sWsTextBox, was.I2SWs, "Audio", "StrNcAuI2s", 0, 255);
            c.I2SSd  = ReadU(AuI2sSdTextBox, was.I2SSd, "Audio", "StrNcAuI2s", 0, 255);
            c.I2SDin = ReadU(AuI2sDinTextBox, was.I2SDin, "Audio", "StrNcAuI2s", 0, 255);
            c.I2SSck = ReadU(AuI2sSckTextBox, was.I2SSck, "Audio", "StrNcAuI2s", 0, 255);
            Add(plan, "Audio", was, new ModuleConfig { Audio = c }, () => ShowAudio(c));
        }

        // ── Remote Hardware: available_pins stay untouched via the clone ──
        if (_loadedRemoteHw != null)
        {
            var was = _loadedRemoteHw;
            var c = was.Clone();
            c.Enabled = RhEnabledCheckBox.IsChecked == true;
            c.AllowUndefinedPinAccess = RhUndefinedPinsCheckBox.IsChecked == true;
            Add(plan, "RemoteHardware", was, new ModuleConfig { RemoteHardware = c }, () => ShowRemoteHardware(c));
        }

        // ── Ambient Lighting ──
        if (_loadedAmbient != null)
        {
            var was = _loadedAmbient;
            var c = was.Clone();
            c.LedState = AlLedStateCheckBox.IsChecked == true;
            c.Current = ReadU(AlCurrentTextBox, was.Current, "AmbientLighting", "StrNcAlCurrent", 0, 31);
            c.Red   = ReadU(AlRedTextBox, was.Red, "AmbientLighting", "StrNcAlRgb", 0, 255);
            c.Green = ReadU(AlGreenTextBox, was.Green, "AmbientLighting", "StrNcAlRgb", 0, 255);
            c.Blue  = ReadU(AlBlueTextBox, was.Blue, "AmbientLighting", "StrNcAlRgb", 0, 255);
            Add(plan, "AmbientLighting", was, new ModuleConfig { AmbientLighting = c }, () => ShowAmbientLighting(c));
        }

        // ── Detection Sensor ──
        if (_loadedDetection != null)
        {
            var was = _loadedDetection;
            var c = was.Clone();
            c.Enabled = DsEnabledCheckBox.IsChecked == true;
            c.Name = ReadText(DsNameTextBox, was.Name, "DetectionSensor", "StrNcDsName", SettingsLimits.DetectionName);
            c.MonitorPin = ReadU(DsPinTextBox, was.MonitorPin, "DetectionSensor", "StrNcDsPin", 0, 255);
            c.DetectionTriggerType = Pick<ModuleConfig.Types.DetectionSensorConfig.Types.TriggerType>(DsTriggerCombo);
            c.UsePullup = DsPullupCheckBox.IsChecked == true;
            c.SendBell = DsBellCheckBox.IsChecked == true;
            c.MinimumBroadcastSecs = ReadDur(DsMinBroadcastTextBox, was.MinimumBroadcastSecs, "DetectionSensor", "StrNcDsMinBroadcast");
            c.StateBroadcastSecs = ReadDur(DsStateBroadcastTextBox, was.StateBroadcastSecs, "DetectionSensor", "StrNcDsStateBroadcast");
            Add(plan, "DetectionSensor", was, new ModuleConfig { DetectionSensor = c }, () => ShowDetectionSensor(c));
        }

        // ── Paxcounter ──
        if (_loadedPaxcounter != null)
        {
            var was = _loadedPaxcounter;
            var c = was.Clone();
            c.Enabled = PxEnabledCheckBox.IsChecked == true;
            c.PaxcounterUpdateInterval = ReadDur(PxIntervalTextBox, was.PaxcounterUpdateInterval, "Paxcounter", "StrNcPxInterval");
            c.WifiThreshold = ReadI(PxWifiTextBox, was.WifiThreshold, "Paxcounter", "StrNcPxWifiThreshold", -127, 0);
            c.BleThreshold = ReadI(PxBleTextBox, was.BleThreshold, "Paxcounter", "StrNcPxBleThreshold", -127, 0);
            Add(plan, "Paxcounter", was, new ModuleConfig { Paxcounter = c }, () => ShowPaxcounter(c));
        }

        // ── TAK (FW 2.8) ──
        if (_loadedTak != null)
        {
            var was = _loadedTak;
            var c = was.Clone();
            c.Team = Pick<Team>(TakTeamCombo);
            c.Role = Pick<MemberRole>(TakRoleCombo);
            Add(plan, "Tak", was, new ModuleConfig { Tak = c }, () => ShowTak(c));
        }

        // ── Traffic Management (FW 2.8): 0 switches a feature off, there is no "default" value ──
        if (_loadedTraffic != null)
        {
            var was = _loadedTraffic;
            var c = was.Clone();
            c.PositionMinIntervalSecs = ReadDur(TmPositionIntervalTextBox, was.PositionMinIntervalSecs, "TrafficManagement", "StrNcTmPositionInterval");
            c.NodeinfoDirectResponseMaxHops = ReadU(TmNodeinfoHopsTextBox, was.NodeinfoDirectResponseMaxHops, "TrafficManagement", "StrNcTmNodeinfoHops", 0, 3);
            c.RateLimitWindowSecs = ReadDur(TmRateWindowTextBox, was.RateLimitWindowSecs, "TrafficManagement", "StrNcTmRateWindow");
            c.RateLimitMaxPackets = ReadU(TmRatePacketsTextBox, was.RateLimitMaxPackets, "TrafficManagement", "StrNcTmRatePackets", 0, 60);
            c.UnknownPacketThreshold = ReadU(TmUnknownThresholdTextBox, was.UnknownPacketThreshold, "TrafficManagement", "StrNcTmUnknownThreshold", 0, 60);
            Add(plan, "TrafficManagement", was, new ModuleConfig { TrafficManagement = c }, () => ShowTrafficManagement(c));
        }

        // ── Channels: uplink, downlink and precision of the active ones. Name, key and role are never
        //    touched here, so the frequency slot and the keys of a remote node stay as they are. A remote
        //    list that was not read completely is not written at all. ──
        for (int i = 0; i < 8; i++)
        {
            var raw = _loadedChannels[i];
            if (PageByPage && StateOf("Channels") != PageState.Read) break;
            if (raw == null || raw.Role == ChannelRole.Disabled) continue;
            var row = ChannelRow(i);
            bool up = row.Up.IsChecked == true, down = row.Dn.IsChecked == true;
            uint precision = (uint)GetComboBoxTag(row.Prec);
            if (up == (raw.Settings?.UplinkEnabled ?? false) && down == (raw.Settings?.DownlinkEnabled ?? false)
                && precision == (raw.Settings?.ModuleSettings?.PositionPrecision ?? 0)) continue;
            // set_channel REPLACES the whole channel on the device. A proto rebuilt from the form wiped the
            // channel names (#69): the node's own channel is cloned and only these three fields are touched.
            var ch = ChannelEdit.WithUplinkDownlinkPrecision(raw, up, down, precision);
            plan.Sections.Add(new SettingsSection(Loc("StrChannelNumbered", i.ToString()), raw, ch,
                t => t.SetChannelAsync(ch), onWritten: () => ShowChannel(ch)) { Page = "Channels" });
        }

        // ── LoRa: after the channels, as the Android app's profile import does (it takes effect at once) ──
        if (_loadedLora != null)
        {
            var was = _loadedLora;
            var c = was.Clone();
            c.Region = Pick<Region>(LoraRegionComboBox);
            c.UsePreset = LoraUsePresetCheckBox.IsChecked == true;
            c.ModemPreset = Pick<ModemPreset>(LoraPresetComboBox);
            c.HopLimit = ReadU(HopLimitTextBox, was.HopLimit, "Lora", "StrNcHopLimit", 0, 7, emptyIs: null);
            c.TxEnabled = TxEnabledCheckBox.IsChecked == true;
            c.TxPower = ReadI(TxPowerTextBox, was.TxPower, "Lora", "StrNcTxPower", 0, 36);
            c.ChannelNum = ReadU(LoraChannelNumTextBox, was.ChannelNum, "Lora", "StrNcChannelNum", 0, 65535);
            c.OverrideDutyCycle = LoraOverrideDutyCycleCheckBox.IsChecked == true;
            c.Sx126XRxBoostedGain = LoraSx126xRxBoostedCheckBox.IsChecked == true;
            c.IgnoreMqtt = LoraIgnoreMqttCheckBox.IsChecked == true;
            c.ConfigOkToMqtt = LoraOkToMqttCheckBox.IsChecked == true;
            c.OverrideFrequency = ReadF(LoraOverrideFreqTextBox, was.OverrideFrequency, "Lora", "StrNcOverrideFreq", 100f, 6000f);
            c.FrequencyOffset = ReadF(LoraFreqOffsetTextBox, was.FrequencyOffset, "Lora", "StrNcLoraFreqOffset", -10f, 10f);
            c.FemLnaMode = Pick<Config.Types.LoRaConfig.Types.FEM_LNA_Mode>(LoraFemLnaComboBox);
            c.PaFanDisabled = LoraPaFanDisabledCheckBox.IsChecked == true;
            if (!c.UsePreset)
            {
                // without a preset the node needs all three; left at 0 it falls back to its own values
                // (LONG_FAST) and leaves a mesh that runs on something else
                c.Bandwidth = ReadU(LoraBandwidthTextBox, was.Bandwidth, "Lora", "StrNcLoraBandwidth", 1, 65535, emptyIs: null);
                c.SpreadFactor = ReadU(LoraSpreadFactorTextBox, was.SpreadFactor, "Lora", "StrNcLoraSpreadFactor", 5, 12, emptyIs: null);
                c.CodingRate = ReadU(LoraCodingRateTextBox, was.CodingRate, "Lora", "StrNcLoraCodingRate", 4, 8, emptyIs: null);
                if (was.UsePreset && (c.Bandwidth == 0 || c.SpreadFactor == 0 || c.CodingRate == 0))
                    Fail("Lora", "StrNcLoraManualHeader", LoraBandwidthTextBox, "StrNcLoraManualMissing");
            }
            else if ((c.Region != was.Region || c.ModemPreset != was.ModemPreset || !was.UsePreset) &&
                     !RegionPresetRules.IsLegal(PresetMap, (int)c.Region, (int)c.ModemPreset))
            {
                // the firmware would replace the preset by the region's default without a word (our own node),
                // or drop the whole section and still acknowledge it (a remote node)
                Fail("Lora", "StrNcModemPreset", LoraPresetComboBox, "StrNcPresetNotLegal",
                    PresetName((int)c.ModemPreset), RegionName((int)c.Region));
            }
            // A remote node drops a LoRa section with a region for licensed operators when its owner is not
            // licensed, and acknowledges the write all the same.
            if (!_target.IsLocal && c.Region != was.Region && RegionPresetRules.LicensedOnly(PresetMap, (int)c.Region))
            {
                if (_loadedOwner == null)
                    Fail("Lora", "StrDeviceRegion", LoraRegionComboBox, "StrRnRegionOwnerUnknown", RegionName((int)c.Region));
                else if (IsLicensedCheckBox.IsChecked != true || !_loadedOwner.IsLicensed)
                    Fail("Lora", "StrDeviceRegion", LoraRegionComboBox, "StrRnRegionNeedsLicence", RegionName((int)c.Region));
            }
            plan.RegionChanged = c.Region != was.Region;
            plan.RadioChanged = c.Region != was.Region || c.ModemPreset != was.ModemPreset || c.UsePreset != was.UsePreset ||
                                c.Bandwidth != was.Bandwidth || c.SpreadFactor != was.SpreadFactor || c.CodingRate != was.CodingRate ||
                                c.ChannelNum != was.ChannelNum || c.OverrideFrequency != was.OverrideFrequency ||
                                c.FrequencyOffset != was.FrequencyOffset;
            // A pinned frequency slot the band does not have with this preset: our own node would clear the
            // pin with a warning, a remote node drops the whole LoRa section and still acknowledges it. Only
            // when something the count depends on was changed, and not with an override frequency (the slot
            // is not used then).
            bool slotInputsChanged = c.Region != was.Region || c.UsePreset != was.UsePreset || c.ChannelNum != was.ChannelNum ||
                                     (c.UsePreset ? c.ModemPreset != was.ModemPreset : c.Bandwidth != was.Bandwidth);
            if (slotInputsChanged && c.ChannelNum > 0 && c.OverrideFrequency == 0 &&
                LoraSlotRules.SlotCount((int)c.Region, c.UsePreset, (int)c.ModemPreset, c.Bandwidth) is { } slots && c.ChannelNum > slots)
            {
                Fail("Lora", "StrNcChannelNum", LoraChannelNumTextBox, "StrRnSlotTooHigh",
                    Number(c.ChannelNum), RegionName((int)c.Region), Number(slots));
            }
            Add(plan, "Lora", was, new Config { Lora = c }, () => ShowLora(c));
        }

        // ── Security: last, a new key moves the node number on firmware 2.8.3 ──
        if (_loadedSecurity != null)
        {
            var was = _loadedSecurity;
            var c = was.Clone();
            c.SerialEnabled = SecSerialEnabledCheckBox.IsChecked == true;
            c.DebugLogApiEnabled = SecDebugLogCheckBox.IsChecked == true;
            c.IsManaged = SecIsManagedCheckBox.IsChecked == true;
            c.AdminChannelEnabled = SecAdminChannelCheckBox.IsChecked == true;
            c.PacketSignaturePolicy = Pick<Config.Types.SecurityConfig.Types.PacketSignaturePolicy>(SecSignaturePolicyCombo);

            // Admin keys: a box that holds no key stops the save; it used to be skipped, so a typo deleted the key
            var boxes = new[] { SecAdminKey1TextBox, SecAdminKey2TextBox, SecAdminKey3TextBox };
            if (boxes.All(Untouched)) { /* as the node has them */ }
            else if (!AdminKeyText.TryParse(boxes.Select(b => b.Text).ToList(), out var adminKeys, out int bad))
                FailValue("Security", bad switch { 0 => "StrNcSecAdminKey1", 1 => "StrNcSecAdminKey2", _ => "StrNcSecAdminKey3" }, boxes[bad], "StrNcAllowedKey");
            else if (!AdminKeyText.Same(was.AdminKey, adminKeys))
            {
                c.AdminKey.Clear();
                c.AdminKey.AddRange(adminKeys.Select(ByteString.CopyFrom));
            }

            // Managed mode without an admin key: the firmware refuses it (and the node would be locked otherwise)
            if (c.IsManaged && !was.IsManaged)
            {
                if (c.AdminKey.Count == 0) Fail("Security", "StrNcSecIsManaged", SecIsManagedCheckBox, "StrNcManagedNeedsKey");
                else plan.Warnings |= SaveWarning.ManagedOn;
            }

            // A remote node: is the key this client administers it with still on the list?
            bool removesOwnKey = false;
            if (!_target.IsLocal && _target.AdminPublicKey is { Length: 32 } mine)
            {
                bool had = was.AdminKey.Any(k => k.Span.SequenceEqual(mine));
                bool has = c.AdminKey.Any(k => k.Span.SequenceEqual(mine));
                if (had && !has)
                {
                    removesOwnKey = true;
                    plan.Warnings |= SaveWarning.RemovesOwnAdminKey;
                }
            }

            // Private key: only our own node, only when another one was typed. It goes out with the public key
            // that belongs to it: firmware 2.8 keeps a public key it is handed. For a remote node the box is
            // not read at all: the node sends no private key, and a security write without one keeps the key
            // pair (AdminModule.cpp, handleSetConfig, "Security set omitted private key").
            if (_target.IsLocal)
            {
                var keyEdit = KeyText.EditOf(SecPrivKeyBox.Text, was.PrivateKey?.ToByteArray(), out var typedKey);
                if (keyEdit == KeyText.Edit.Invalid && _formError == null)
                    _formError = new FormError(Loc("StrNcSecPrivKeyInvalid"), "Security", SecPrivKeyBox);
                else if (keyEdit == KeyText.Edit.Changed)
                {
                    KeyText.ApplyTo(c, typedKey);
                    plan.NewPrivateKey = typedKey;
                    plan.Warnings |= SaveWarning.NewPrivateKey;
                }
            }
            Add(plan, "Security", was, new Config { Security = c }, () => ShowSecurity(c), endsAccess: removesOwnKey);
        }

        error = _formError;
        return error == null ? plan : null;
    }

    /// <summary>After a save the position section is shown again; the coordinate boxes keep what was typed.</summary>
    private void ShowPositionKeepingCoords(PositionConfig written)
    {
        string lat = FixedLatTextBox.Text, lon = FixedLonTextBox.Text, alt = FixedAltTextBox.Text;
        var coords = _loadedFixedPosition;
        ShowPosition(written);
        _loadedFixedPosition = coords;
        Fill(FixedLatTextBox, lat);
        Fill(FixedLonTextBox, lon);
        Fill(FixedAltTextBox, alt);
    }

    // ========== Save ==========

    private async void Save_Click(object sender, RoutedEventArgs e) => await SaveNowAsync();

    /// <summary>What the Save button does.</summary>
    public Task SaveNowAsync() => RunAsync(PageByPage ? SaveRemoteCoreAsync : SaveLocalCoreAsync);

    /// <summary>Our own node: the changed sections inside one edit transaction.</summary>
    private async Task SaveLocalCoreAsync()
    {
        if (_linkDown || !_loadingDone || _deviceGone) return;   // nothing is sent into a connection that is gone
        var plan = BuildSavePlan(out var error);
        if (plan == null)
        {
            ShowFormError(error!);
            return;
        }
        if (plan.Sections.NothingToWrite)
        {
            UpdateStatus(Loc("StrNcNothingChanged"));
            Tell(Loc("StrNcNothingChanged"), Loc("StrSave"));
            return;
        }
        if (!ConfirmWarnings(plan)) return;

        var names = plan.Sections.ToWrite.Select(s => s.Name).ToList();
        if (!AskYes(Loc("StrNcSaveSections", string.Join(", ", names)) + "\n\n" + Loc("StrNcSaveRebootWarning"), Loc("StrNcSaveRebootTitle")))
            return;

        try
        {
            UpdateStatus(Loc("StrNcSaving"));
            var outcome = await plan.Sections.RunAsync(_target, Delay, name => UpdateStatus(Loc("StrNcSavingSection", name)));
            // the node restarts now: reading it again waits for the client's reconnect (RebindProtocolService)
            if (outcome.Committed) _restartExpected = true;
            ReportOutcome(outcome);
        }
        catch (Exception ex)
        {
            UpdateStatus(Loc("StrNcSaveError", ex.Message));
            Logger.Error($"NodeConfigWindow save error: {ex.Message}");
            Tell(Loc("StrNcSaveError", ex.Message), Loc("StrError"), MessageBoxImage.Error);
        }
    }

    private void ShowFormError(FormError error)
    {
        SelectPanel(error.Page);
        UpdateStatus(error.Message);
        Tell(error.Message, PageName(error.Page), MessageBoxImage.Warning);
        try
        {
            if (error.Field is TextBox { Visibility: Visibility.Visible } box) { box.Focus(); box.SelectAll(); }
            else error.Field?.BringIntoView();
        }
        catch { /* the field may sit on a collapsed panel */ }
    }

    /// <summary>What the save did, in the status line and, when something went wrong, in a message.</summary>
    private void ReportOutcome(SettingsSavePlan.Outcome outcome)
    {
        string written = outcome.Written.Count > 0 ? string.Join(", ", outcome.Written) : Loc("StrNcNoSection");
        if (outcome.FailedAt == null)
        {
            UpdateStatus(Loc("StrNcSavedSections", written));
            Logger.Info($"NodeConfigWindow: written and committed: {written}");
            return;
        }

        string reason = string.IsNullOrWhiteSpace(outcome.Reason) ? Loc("StrNcNoAnswer") : outcome.Reason!;
        string text = Loc("StrNcSaveFailedAt", outcome.FailedAt, reason) + "\n\n" +
                      Loc("StrNcSaveFailedWritten", written) + "\n\n" +
                      Loc(outcome.Committed ? "StrNcSaveFailedCommitted" : "StrNcSaveFailedNotCommitted");
        UpdateStatus(Loc("StrNcSaveFailedAt", outcome.FailedAt, reason));
        Logger.Error($"NodeConfigWindow: save stopped at {outcome.FailedAt} ({reason}); written: {written}; committed: {outcome.Committed}");
        Tell(text, Loc("StrError"), MessageBoxImage.Error);
    }

    // ========== Save to a remote node ==========

    private string RestartLine(RemoteReboot restart, bool afterwards) => Loc((restart, afterwards) switch
    {
        (RemoteReboot.Always, true) => "StrRa2RebootAlways",
        (RemoteReboot.Maybe, true) => "StrRa2RebootMaybe",
        (RemoteReboot.Never, true) => "StrRa2RebootNever",
        (RemoteReboot.Always, false) => "StrRnRestartAlways",
        (RemoteReboot.Maybe, false) => "StrRnRestartMaybe",
        _ => "StrRnRestartNever",
    });

    /// <summary>A remote node. One changed section goes out alone; several inside begin and commit, each
    /// waiting for the node's answer. A refused or unanswered begin sends nothing else. When a section is
    /// refused or stays unanswered half-way, no further section goes out and the commit is still sent: what
    /// the node acknowledged is in its memory already, and an edit that is never committed is saved by
    /// firmware from 2.8 only when another admin message arrives a minute later, by older firmware never.</summary>
    private async Task SaveRemoteCoreAsync()
    {
        string title = Loc("StrSave");
        if (!Connected)
        {
            Tell(Loc("StrRa2ReasonNotConnected") + "\n\n" + Loc("StrRa2NothingSent"), title, MessageBoxImage.Warning);
            return;
        }
        var plan = BuildSavePlan(out var error);
        if (plan == null)
        {
            ShowFormError(error!);
            return;
        }
        var todo = plan.Sections.ToWrite;
        if (todo.Count == 0)
        {
            // no begin, no commit: a commit would make the node save and restart for nothing
            UpdateStatus(Loc("StrNcNothingChanged"));
            Tell((Loc("StrNcNothingChanged") + "\n\n" + RemoteSummary(plan, Array.Empty<SettingsSection>())).TrimEnd(), title);
            return;
        }
        // A change that can end our access has to be the only one: once the node has taken it, it no longer
        // accepts the commit that would save the others.
        if (todo.Count > 1 && todo.Any(s => s.EndsAccess))
        {
            Tell(Loc(todo.Any(s => s.EndsAccess && s.Page == "User") ? "StrRa2AloneLicensed" : "StrRa2AloneAdminKey"),
                title, MessageBoxImage.Warning);
            return;
        }
        if (!ConfirmWarnings(plan)) return;

        bool transaction = todo.Count > 1;
        var restart = transaction ? RemoteReboot.Always : RemoteRestartRule.For(todo[0], _target.FirmwareVersion);
        string names = string.Join(", ", todo.Select(s => s.Name));
        if (!AskYes(Loc("StrRnSaveAsk", TargetLabel, names) + "\n\n" +
                    (transaction ? Loc("StrRnSaveSeveral") + " " : "") + RestartLine(restart, afterwards: false) + "\n\n" + Loc("StrRnSaveGoOn"),
                Loc("StrRnSaveTitle")))
            return;

        UpdateStatus(Loc("StrNcSaving"));
        var outcome = await plan.Sections.RunAsync(_target, Delay, name => UpdateStatus(Loc("StrNcSavingSection", name)), transaction);
        if (_closed) return;

        // What went out, acknowledged or not, is no longer what the pages show: the firmware corrects values,
        // and some changes rewrite other sections. All of that has to be read again before it is edited.
        var sent = outcome.WrittenSections.ToList();
        if (outcome.FailedSection != null && outcome.Failure?.Status == ConfigWriteStatus.NoAnswer) sent.Add(outcome.FailedSection);
        string summary = RemoteSummary(plan, outcome.WrittenSections);
        AfterRemoteWrite(plan, sent);
        ReportRemoteOutcome(plan, outcome, restart, summary);
    }

    /// <summary>The lines every remote save ends with: what was written, what was left alone because it is
    /// the same as on the node, and what was left alone because it was not read.</summary>
    private string RemoteSummary(SavePlan plan, IReadOnlyList<SettingsSection> written)
    {
        var lines = new List<string>();
        if (written.Count > 0) lines.Add(Loc("StrRa2SumWritten", string.Join(", ", written.Select(s => s.Name))));
        var changedPages = plan.Sections.ToWrite.Select(s => s.Page).ToHashSet();
        var unchanged = PageOrder.Where(p => StateOf(p) == PageState.Read && !changedPages.Contains(p)).Select(PageName).ToList();
        if (unchanged.Count > 0) lines.Add(Loc("StrRa2SumUnchanged", string.Join(", ", unchanged)));
        var notRead = PageOrder.Where(p => StateOf(p) is not (PageState.Read or PageState.Unsupported) && PageIsLoaded(p)).Select(PageName).ToList();
        if (notRead.Count > 0) lines.Add(Loc("StrRa2SumNotRead", string.Join(", ", notRead)));
        return string.Join("\n", lines);
    }

    private void AfterRemoteWrite(SavePlan plan, IReadOnlyList<SettingsSection> sent)
    {
        if (sent.Count == 0) return;
        bool Sent(string page) => sent.Any(s => s.Page == page);
        var pages = sent.Select(s => s.Page).Where(p => p != null).Select(p => p!).Distinct().ToList();

        // sections the firmware changes together with the one that was written
        var alsoChanged = new List<string>();
        if (plan.RoleChanged && Sent("Device")) alsoChanged.AddRange(new[] { "User", "Position", "Telemetry", "NeighborInfo", "StoreForward" });
        if (plan.Warnings.HasFlag(SaveWarning.LicensedOn) && Sent("User")) alsoChanged.AddRange(new[] { "Security", "Channels", "Lora" });
        if (plan.RegionChanged && Sent("Lora")) alsoChanged.Add("Mqtt");
        if (plan.DisplayColorOn && Sent("Display")) alsoChanged.Add("Bluetooth");
        foreach (var page in alsoChanged.Where(p => !pages.Contains(p))) MarkStale(page, "StrRnPageSideEffect");

        foreach (var page in pages) MarkStale(page, "StrRnPageWritten");
        // the remote administration window shows some of these sections too
        Session?.NotifyWritten(this);
    }

    private void ReportRemoteOutcome(SavePlan plan, SettingsSavePlan.Outcome outcome, RemoteReboot restart, string summary)
    {
        string title = Loc("StrSave");
        string Tail(bool applied)
        {
            string text = summary.Length > 0 ? "\n\n" + summary : "";
            if (applied)
            {
                text += "\n\n" + RestartLine(restart, afterwards: true);
                // an ACK from firmware before 2.8.3 only proves arrival: it acknowledged refused writes as well
                if (!FirmwareCaps.NaksRefusedAdminWrites(_target.FirmwareVersion)) text += "\n\n" + Loc("StrRaSaveLegacyNote");
            }
            return text;
        }
        string RadioNote() => plan.RadioChanged ? "\n\n" + Loc("StrRa2RadioChangedNote") : "";

        // ── everything went through ──
        if (outcome.FailedAt == null)
        {
            string written = string.Join(", ", outcome.Written);
            UpdateStatus(Loc("StrRnSavedRemote", written));
            Logger.Info($"NodeConfigWindow: !{_target.NodeNum:x8} acknowledged: {written}; transaction: {outcome.Transaction}");
            Tell(Loc("StrRaSaveConfirmedMsg") + Tail(applied: true), title);
            return;
        }

        var failure = outcome.Failure;
        string reason = failure is { } f ? WriteReason(f) : (string.IsNullOrWhiteSpace(outcome.Reason) ? Loc("StrNcNoAnswer") : outcome.Reason!);
        Logger.Error($"NodeConfigWindow: save to !{_target.NodeNum:x8} stopped at {outcome.FailedAt} ({failure?.Status}); " +
                     $"acknowledged: {string.Join(", ", outcome.Written)}; commit: {outcome.Commit?.Status.ToString() ?? "not sent"}");

        // ── the begin did not go through: nothing was written ──
        if (outcome.FailedAt == "begin_edit_settings")
        {
            UpdateStatus(Loc("StrRnStatusNothingWritten"));
            string text = failure?.Status switch
            {
                ConfigWriteStatus.Refused => string.Format(Loc("StrRaWriteRefused"), Loc("StrRaWriteBegin"), reason),
                ConfigWriteStatus.NoAnswer => Loc("StrRa2BeginUnanswered"),
                _ => reason,
            };
            Tell(text + "\n\n" + Loc("StrRa2NothingWritten"), title, MessageBoxImage.Warning);
            return;
        }

        // ── a single section on its own ──
        if (!outcome.Transaction)
        {
            string name = outcome.FailedAt;
            switch (failure?.Status)
            {
                case ConfigWriteStatus.NoAnswer:
                    UpdateStatus(Loc("StrRnStatusUnconfirmed", name));
                    Tell(string.Format(Loc("StrRaSaveUnconfirmedMsg"), name) + RadioNote() + Tail(applied: false), title, MessageBoxImage.Warning);
                    break;
                case ConfigWriteStatus.Refused:
                    UpdateStatus(Loc("StrRnStatusNothingWritten"));
                    Tell(string.Format(Loc("StrRaWriteRefused"), name, reason) + "\n\n" + Loc("StrRa2NothingWritten") + Tail(applied: false),
                        title, MessageBoxImage.Warning);
                    break;
                default:
                    UpdateStatus(Loc("StrRnStatusNothingWritten"));
                    Tell(reason + "\n\n" + Loc("StrRa2NothingWritten"), title, MessageBoxImage.Warning);
                    break;
            }
            return;
        }

        // ── several sections: say what the node did with each part ──
        var lines = new List<string>();
        if (outcome.FailedSection != null)
            lines.Add(Loc(failure?.Status == ConfigWriteStatus.NoAnswer ? "StrRnPartUnanswered" : "StrRnPartRefused", outcome.FailedAt, reason));
        else
            lines.Add(Loc("StrNcSaveFailedAt", Loc("StrRaWriteCommit"), reason));
        lines.Add(Loc("StrRnSumAcknowledged", outcome.Written.Count > 0 ? string.Join(", ", outcome.Written) : Loc("StrNcNoSection")));
        if (outcome.NotSent.Count > 0) lines.Add(Loc("StrRnSumNotSent", string.Join(", ", outcome.NotSent.Select(s => s.Name))));
        lines.Add(outcome.Commit?.Status switch
        {
            ConfigWriteStatus.Acknowledged => Loc("StrRnCommitAcknowledged"),
            ConfigWriteStatus.NoAnswer => Loc("StrRnCommitUnanswered"),
            ConfigWriteStatus.Refused => Loc("StrRnCommitRefused", outcome.Commit is { } refused ? WriteReason(refused) : ""),
            _ => Loc("StrRnCommitNotSent", outcome.Commit is { } unsent ? WriteReason(unsent) : Loc("StrRa2ReasonNotConnected")),
        });
        UpdateStatus(Loc("StrNcSaveFailedAt", outcome.FailedAt == "commit_edit_settings" ? Loc("StrRaWriteCommit") : outcome.FailedAt, reason));
        Tell(string.Join("\n\n", lines) + RadioNote() + "\n\n" + Loc("StrRnReadAgainAfter"), title, MessageBoxImage.Warning);
    }

    /// <summary>The questions that come before a save that does something hard to undo.</summary>
    private bool ConfirmWarnings(SavePlan plan)
    {
        bool Ask(string page, string titleKey, string text)
        {
            SelectPanel(page);
            return AskYes(text, Loc(titleKey), MessageBoxImage.Warning);
        }
        bool remote = !_target.IsLocal;

        // a remote node in licensed operation no longer takes encrypted commands: the question says so
        if (plan.Warnings.HasFlag(SaveWarning.LicensedOn) &&
            !Ask("User", "StrNcIsLicensed", Loc(remote ? "StrRa2AskLicensed" : plan.HamMode ? "StrRnConfirmHam" : "StrNcConfirmLicensed"))) return false;

        if (plan.Warnings.HasFlag(SaveWarning.RouterRole) &&
            !Ask("Device", "StrNcRole", Loc("StrNcConfirmRouter"))) return false;

        if (plan.Warnings.HasFlag(SaveWarning.RepeaterRole) &&
            !Ask("Device", "StrNcRole", Loc("StrNcConfirmRepeater"))) return false;

        if (plan.Warnings.HasFlag(SaveWarning.ManagedOn) &&
            !Ask("Security", "StrNcSecIsManaged", Loc("StrNcConfirmManaged"))) return false;

        if (plan.Warnings.HasFlag(SaveWarning.RemovesOwnAdminKey) &&
            !Ask("Security", "StrNcSecAdminKey1", Loc("StrRa2AskRemoveOwnKey"))) return false;

        if (plan.Warnings.HasFlag(SaveWarning.NewPrivateKey) && plan.NewPrivateKey is { } key)
        {
            // A new private key is a new identity
            var newPublic = KeyText.PublicKeyFor(key) ?? Array.Empty<byte>();
            string text = Loc("StrNcSecPrivKeyChangeWarning", Convert.ToBase64String(newPublic)) + "\n\n" +
                (FirmwareCaps.AtLeast(_target.FirmwareVersion, 2, 8, 3)
                    ? Loc("StrNcSecPrivKeyChangeNumberMoves", "!" + MeshhessenClient.Models.NodeIdentityRules.CanonicalNodeNum(newPublic).ToString("x8"))
                    : Loc("StrNcSecPrivKeyChangeNumberStays"));
            if (!Ask("Security", "StrNcSecPrivateKey", text)) return false;
        }
        return true;
    }
}
