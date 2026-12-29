using System.Net;
using Meshtastic.Protobufs;

namespace MeshhessenClient.Services;

/// <summary>How a line of the MQTT connection test is meant.</summary>
public enum MqttTestTone { Neutral, Ok, Warn, Fail }

/// <summary>One line of the result: a text key of the language files and what goes into its placeholders.</summary>
public sealed record MqttTestLine(MqttTestTone Tone, string Key, params string[] Args);

/// <summary>What the form of the MQTT settings says at the moment of the test.</summary>
public sealed record MqttTestInput(
    bool MqttEnabled, bool ProxyToClient, bool MapReporting, bool AnyChannelUsesMqtt, bool UnsavedChanges);

/// <summary>
/// Turns the raw answers of a connection test into the lines shown under the button. Two ways lead to the
/// broker and the test looks at the one that is set:
/// <list type="bullet">
/// <item>Proxy to client: this computer holds the connection, so the probe from here IS the path.</item>
/// <item>Direct: the node connects by itself over Wi-Fi or Ethernet. The probe from here only shows that the
/// broker and the credentials are good; whether the node got through is asked from the node
/// (<c>is_mqtt_connected</c> of its connection status).</item>
/// </list>
/// Kept free of the window so every branch can be checked without a broker and without a node.
/// </summary>
public static class MqttTestReport
{
    public static List<MqttTestLine> Build(
        MqttTestInput input, MqttProbeResult probe, DeviceConnectionStatus? nodeStatus, bool nodeAnswered, bool proxyConnected)
    {
        var lines = new List<MqttTestLine>();
        var ep = probe.Endpoint;
        string target = $"{ep.Host}:{ep.Port}";

        // ── the broker, seen from this computer ──────────────────────────────
        string ms = ((int)probe.Elapsed.TotalMilliseconds).ToString();
        switch (probe.Outcome)
        {
            case MqttProbeOutcome.Success:
                lines.Add(new(MqttTestTone.Ok, ep.Tls ? "StrNcMqttTestOkTls" : "StrNcMqttTestOk", target, ms));
                if (ep.IsDefaultServer && ep.Username == MqttEndpoint.DefaultUsername)
                    lines.Add(new(MqttTestTone.Neutral, "StrNcMqttTestPublicBroker"));
                if (probe.SubscribeAllowed == true)
                    lines.Add(new(MqttTestTone.Ok, "StrNcMqttTestSubOk", probe.SubscribeTopic ?? ""));
                else if (probe.SubscribeAllowed == false)
                    lines.Add(new(MqttTestTone.Fail, "StrNcMqttTestSubDenied", probe.SubscribeTopic ?? ""));
                break;
            case MqttProbeOutcome.DnsFailure:
                lines.Add(new(MqttTestTone.Fail, "StrNcMqttTestDns", ep.Host));
                break;
            case MqttProbeOutcome.TcpFailure:
                lines.Add(new(MqttTestTone.Fail, "StrNcMqttTestTcp", target, probe.Detail ?? ""));
                break;
            case MqttProbeOutcome.TlsFailure:
                lines.Add(new(MqttTestTone.Fail, "StrNcMqttTestTls", target, probe.Detail ?? ""));
                break;
            case MqttProbeOutcome.Rejected:
                lines.Add(new(MqttTestTone.Fail, RejectedKey(probe.Detail), target, probe.Detail ?? ""));
                break;
            case MqttProbeOutcome.Timeout:
                lines.Add(new(MqttTestTone.Fail, "StrNcMqttTestTimeout", target, ((int)Math.Round(probe.Elapsed.TotalSeconds)).ToString()));
                break;
            default:
                lines.Add(new(MqttTestTone.Fail, "StrNcMqttTestOther", target, probe.Detail ?? ""));
                break;
        }
        // The classic mix-up: the TLS port without TLS, or the plain port with it
        if (probe.Outcome is not (MqttProbeOutcome.Success or MqttProbeOutcome.DnsFailure or MqttProbeOutcome.Rejected))
        {
            if (ep.Port == MqttEndpoint.TlsPort && !ep.Tls) lines.Add(new(MqttTestTone.Warn, "StrNcMqttTestHintNeedsTls"));
            else if (ep.Port == MqttEndpoint.PlainPort && ep.Tls) lines.Add(new(MqttTestTone.Warn, "StrNcMqttTestHintNoTls"));
        }

        // ── the way the node takes ───────────────────────────────────────────
        if (input.ProxyToClient)
        {
            lines.Add(new(MqttTestTone.Neutral, "StrNcMqttTestModeProxy"));
            if (proxyConnected) lines.Add(new(MqttTestTone.Ok, "StrNcMqttTestProxyUp"));
            else lines.Add(new(input.UnsavedChanges ? MqttTestTone.Neutral : MqttTestTone.Warn,
                               input.UnsavedChanges ? "StrNcMqttTestProxyAfterSave" : "StrNcMqttTestProxyDown"));
        }
        else
        {
            lines.Add(new(MqttTestTone.Neutral, "StrNcMqttTestModeDirect"));
            if (!nodeAnswered || nodeStatus == null)
            {
                lines.Add(new(MqttTestTone.Warn, "StrNcMqttTestNodeSilent"));
            }
            else
            {
                var wifi = nodeStatus.Wifi;
                var eth = nodeStatus.Ethernet;
                if (wifi == null && eth == null)
                {
                    lines.Add(new(MqttTestTone.Fail, "StrNcMqttTestNodeNoNetwork"));
                }
                else
                {
                    bool online = false;
                    if (wifi != null)
                    {
                        if (wifi.Status?.IsConnected == true)
                        {
                            online = true;
                            lines.Add(new(MqttTestTone.Ok, "StrNcMqttTestWifiUp", wifi.Ssid ?? "", Ip(wifi.Status.IpAddress), wifi.Rssi.ToString()));
                        }
                        else if (eth?.Status?.IsConnected != true)
                        {
                            lines.Add(new(MqttTestTone.Fail, "StrNcMqttTestWifiDown", wifi.Ssid ?? ""));
                        }
                    }
                    if (eth?.Status?.IsConnected == true)
                    {
                        online = true;
                        lines.Add(new(MqttTestTone.Ok, "StrNcMqttTestEthUp", Ip(eth.Status.IpAddress)));
                    }
                    else if (eth != null && wifi == null)
                    {
                        lines.Add(new(MqttTestTone.Fail, "StrNcMqttTestEthDown"));
                    }

                    bool mqttUp = wifi?.Status?.IsMqttConnected == true || eth?.Status?.IsMqttConnected == true;
                    if (mqttUp) lines.Add(new(MqttTestTone.Ok, "StrNcMqttTestNodeMqttUp"));
                    // with MQTT switched off "not connected" is no finding; the line below says why
                    else if (online && input.MqttEnabled) lines.Add(new(MqttTestTone.Fail, "StrNcMqttTestNodeMqttDown"));
                }
                if (input.UnsavedChanges) lines.Add(new(MqttTestTone.Neutral, "StrNcMqttTestNodeSavedState"));
            }
        }

        // ── what keeps a working connection silent ───────────────────────────
        if (!input.MqttEnabled)
            lines.Add(new(MqttTestTone.Warn, "StrNcMqttTestDisabled"));
        else if (!input.AnyChannelUsesMqtt && !input.MapReporting)
            lines.Add(new(MqttTestTone.Warn, "StrNcMqttTestNoChannel"));
        return lines;
    }

    private static string RejectedKey(string? code) => code switch
    {
        "BadUserNameOrPassword" => "StrNcMqttTestBadLogin",
        "NotAuthorized" => "StrNcMqttTestNotAuthorized",
        _ => "StrNcMqttTestRejected",
    };

    /// <summary>The address as the firmware packs it (<c>WiFi.localIP()</c>): first octet in the low byte.</summary>
    public static string Ip(uint address) =>
        address == 0 ? "-" : new IPAddress(BitConverter.GetBytes(address)).ToString();
}
