using MeshhessenClient.Models;

namespace MeshhessenClient.Tests;

/// <summary>
/// "Direct link" follows OUR OWN memory of a node (NodeInfo.Link), not the last packet: a copy that arrived via
/// MQTT or a relay does not demote a neighbour heard directly within NodeInfo.RfMemory; a node that only reaches
/// us via MQTT rotates out after that window; an unknown hop count is never direct (as in the Android app);
/// the device NodeDB's last-packet view only fills in when it is recent. The SNR column keeps showing the last
/// packet's path ("7,5", "2 Hops", "x / MQTT", "? Hops") — the tooltip explains the classification.
/// </summary>
public class LinkClassTests
{
    private static DateTime Ago(double hours) => DateTime.Now.AddHours(-hours);

    [Fact]
    public void Unknown_hop_count_is_not_direct_and_shows_no_signal_values()
    {
        var n = new NodeInfo { HopsToReach = null, LastSeenDateTime = DateTime.Now, Snr = "7,5", Rssi = "-80" };
        Assert.Equal(LinkClass.Unknown, n.Link);
        Assert.False(n.IsDirectLink);
        Assert.False(n.ShowLinkQuality);
        Assert.Equal("? Hops", n.SnrDisplay);
        Assert.Equal(string.Empty, n.RssiDisplay);
    }

    [Fact]
    public void Last_packet_direct_per_device_counts_only_while_recent()
    {
        Assert.Equal(LinkClass.Direct, new NodeInfo { HopsToReach = 0, LastSeenDateTime = Ago(1) }.Link);
        Assert.Equal(LinkClass.Unknown, new NodeInfo { HopsToReach = 0, LastSeenDateTime = Ago(72) }.Link);
        Assert.Equal(LinkClass.Rf, new NodeInfo { HopsToReach = 2, LastSeenDateTime = Ago(1) }.Link);
        // via_mqtt on the device row: whatever hops_away says, that is not our radio
        Assert.Equal(LinkClass.MqttOnly, new NodeInfo { HopsToReach = 0, IsViaMqtt = true, LastSeenDateTime = Ago(1) }.Link);
    }

    [Fact]
    public void Mqtt_or_relayed_copy_does_not_demote_a_neighbour_heard_directly()
    {
        var viaMqtt = new NodeInfo { DirectNeighborAt = Ago(1), DirectNeighborSnr = 6.5f, IsViaMqtt = true, HopsToReach = 0, LastSeenDateTime = DateTime.Now };
        Assert.Equal(LinkClass.Direct, viaMqtt.Link);
        Assert.Equal("6,5 / MQTT", viaMqtt.SnrDisplay.Replace('.', ','));   // the column still shows the last packet's path
        Assert.False(viaMqtt.ShowLinkQuality);

        var relayed = new NodeInfo { DirectNeighborAt = Ago(1), HopsToReach = 2, LastRfAt = DateTime.Now, LastRfHops = 2, LastSeenDateTime = DateTime.Now };
        Assert.Equal(LinkClass.Direct, relayed.Link);
        Assert.Equal("2 Hops", relayed.SnrDisplay);
    }

    [Fact]
    public void Memory_expires_after_the_window_and_mqtt_only_nodes_rotate_out()
    {
        var stale = new NodeInfo { DirectNeighborAt = Ago(49), LastRfAt = Ago(49), IsViaMqtt = true, LastSeenDateTime = DateTime.Now };
        Assert.Equal(LinkClass.MqttOnly, stale.Link);

        var mqttHistoryOnly = new NodeInfo { LastMqttAt = Ago(3), HopsToReach = null, LastSeenDateTime = Ago(3) };
        Assert.Equal(LinkClass.MqttOnly, mqttHistoryOnly.Link);

        Assert.Equal(LinkClass.Unknown, new NodeInfo().Link);
    }

    [Fact]
    public void Relayed_rf_contact_is_rf_not_direct_and_a_heard_us_report_is_direct()
    {
        Assert.Equal(LinkClass.Rf, new NodeInfo { LastRfAt = Ago(2), LastRfHops = 2 }.Link);
        Assert.Equal(LinkClass.Direct, new NodeInfo { HeardUsDirectAt = Ago(1), HeardUsSnr = 4f, LastRfAt = Ago(2), LastRfHops = 1 }.Link);
    }

    [Fact]
    public void Heard_on_current_lora_is_rf_evidence_not_a_direct_link()
    {
        var n = new NodeInfo { HeardOnCurrentLora = true, HopsToReach = null, LastSeenDateTime = Ago(1) };
        Assert.Equal(LinkClass.Rf, n.Link);
        Assert.False(n.IsDirectLink);
    }

    [Fact]
    public void Tile_and_avatar_colour_only_for_a_current_direct_neighbour()
    {
        NodeInfo.ShowSignalColors = true;
        NodeInfo.FancyColorful    = true;
        var fresh = new NodeInfo { SnrValue = 8f, DirectNeighborAt = Ago(1) };
        Assert.Equal("#4CAF50", fresh.TileColor);
        Assert.Equal("#4CAF50", fresh.AvatarColor);

        var expired = new NodeInfo { SnrValue = 8f, DirectNeighborAt = Ago(60) };
        Assert.Equal("#546E7A", expired.TileColor);
        Assert.Equal("#546E7A", expired.AvatarColor);
    }

    [Fact]
    public void Sort_groups_put_unknown_hops_with_nothing_known()
    {
        Assert.Equal(4, NodeSortKeys.SnrGroup(new NodeInfo { HopsToReach = null, Snr = "7,5" }));
        Assert.Equal(4, NodeSortKeys.RssiGroup(new NodeInfo { HopsToReach = null, Rssi = "-80" }));
        Assert.Equal(0, NodeSortKeys.SnrGroup(new NodeInfo { HopsToReach = 0, Snr = "7,5" }));
    }

    // The tooltip goes through the WPF string resources. Other tests in this process may have created the
    // shared Application with the German dictionary, so expect whatever Loc() resolves to: the text before the
    // first placeholder of the resource, or the bare key when no Application exists.
    private static string Head(string key)
    {
        var text = System.Windows.Application.Current?.TryFindResource(key) as string ?? key;
        int brace = text.IndexOf('{');
        return (brace > 0 ? text[..brace] : text).Trim();
    }

    [Fact]
    public void Tooltip_names_the_evidence_behind_the_classification()
    {
        var n = new NodeInfo { DirectNeighborAt = Ago(1), DirectNeighborSnr = 7.5f, HeardUsDirectAt = Ago(2), IsViaMqtt = true };
        var tip = n.LinkTooltip;
        Assert.Contains(Head("StrLinkDirectHeard"), tip);
        Assert.Contains(Head("StrLinkHeardUs"), tip);
        Assert.Contains(Head("StrLinkLastViaMqtt"), tip);
        Assert.Contains(Head("StrLinkMemory"), tip);
        Assert.Equal(4, tip.Split('\n').Length);

        Assert.Contains(Head("StrLinkHopsUnknown"), new NodeInfo { HopsToReach = null }.LinkTooltip);
        Assert.Contains(Head("StrLinkMqttOnlyLastRf"), new NodeInfo { LastRfAt = Ago(70), IsViaMqtt = true }.LinkTooltip);
        Assert.Contains(Head("StrLinkRf"), new NodeInfo { LastRfAt = Ago(2), LastRfHops = 2 }.LinkTooltip);
    }
}
