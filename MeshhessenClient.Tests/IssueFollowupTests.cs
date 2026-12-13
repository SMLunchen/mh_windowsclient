using System.Net;
using System.Text;
using MeshhessenClient.Models;
using MeshhessenClient.Services;

namespace MeshhessenClient.Tests;

/// <summary>
/// Issues #113 (network nodes: favourites, recently used addresses, search on the local network) and #107
/// (where "here" comes from). The mDNS parser reads untrusted network input, so besides a well-formed answer
/// it is fed every truncation of one and a compression loop.
/// </summary>
public class IssueFollowupTests
{
    // ── Addresses ────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("192.168.1.50", "192.168.1.50", 4403)]
    [InlineData(" meshnode.local ", "meshnode.local", 4403)]
    [InlineData("192.168.1.50:4404", "192.168.1.50", 4404)]
    [InlineData("[fe80::1]", "fe80::1", 4403)]
    [InlineData("[fe80::1]:4500", "fe80::1", 4500)]
    [InlineData("fe80::1", "fe80::1", 4403)]
    public void Address_parses_with_and_without_port(string text, string host, int port)
    {
        Assert.True(TcpEndpoint.TryParseAddress(text, out var h, out var p));
        Assert.Equal((host, port), (h, p));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(":4403")]
    [InlineData("host:")]
    [InlineData("host:0")]
    [InlineData("host:70000")]
    [InlineData("host:44o3")]
    [InlineData("[fe80::1")]
    [InlineData("[fe80::1]4403")]
    public void Address_rejects_what_is_no_address(string text) =>
        Assert.False(TcpEndpoint.TryParseAddress(text, out _, out _));

    [Fact]
    public void Endpoint_line_keeps_any_name()
    {
        var named = new TcpEndpoint("192.168.1.50", 4403, "Dach | Süd = Solar");
        Assert.Equal(named, TcpEndpoint.Parse(named.Serialize()));
        Assert.Equal(new TcpEndpoint("fe80::1", 4500, ""), TcpEndpoint.Parse(new TcpEndpoint("fe80::1", 4500).Serialize()));
        Assert.Equal("[fe80::1]:4500", new TcpEndpoint("fe80::1", 4500).Address);
        Assert.Equal(new TcpEndpoint("host", 4403, ""), TcpEndpoint.Parse("host"));
        Assert.Null(TcpEndpoint.Parse("|name only"));
        Assert.Null(TcpEndpoint.Parse(null));
    }

    [Fact]
    public void Recent_addresses_are_newest_first_without_doubles()
    {
        var recent = new List<TcpEndpoint>();
        TcpEndpointLists.Remember(recent, new TcpEndpoint("a", 4403, "Alpha"));
        TcpEndpointLists.Remember(recent, new TcpEndpoint("b", 4403));
        TcpEndpointLists.Remember(recent, new TcpEndpoint("A", 4403));          // same address, no name this time
        Assert.Equal(new[] { "A", "b" }, recent.Select(e => e.Host));
        Assert.Equal("Alpha", recent[0].Name);                                   // the known name stays

        TcpEndpointLists.Remember(recent, new TcpEndpoint("a", 4404));           // another port is another node
        Assert.Equal(3, recent.Count);

        for (int i = 0; i < 20; i++) TcpEndpointLists.Remember(recent, new TcpEndpoint($"h{i}", 4403));
        Assert.Equal(TcpEndpointLists.MaxRecent, recent.Count);
        Assert.Equal("h19", recent[0].Host);
    }

    [Fact]
    public void Host_list_shows_favourites_then_recent_then_found_each_address_once()
    {
        var favorites = new List<TcpEndpoint>();
        TcpEndpointLists.SetFavorite(favorites, new TcpEndpoint("10.0.0.2", 4403, "Turm"));
        TcpEndpointLists.SetFavorite(favorites, new TcpEndpoint("10.0.0.1", 4403, "Dach"));
        TcpEndpointLists.SetFavorite(favorites, new TcpEndpoint("10.0.0.2", 4403, "Kirchturm"));   // rename
        Assert.Equal(new[] { "Dach", "Kirchturm" }, favorites.Select(f => f.Name));

        var recent = new List<TcpEndpoint> { new("10.0.0.1", 4403, "DACH"), new("10.0.0.9", 4403) };
        var found = new List<TcpEndpoint> { new("10.0.0.9", 4403, "X"), new("10.0.0.7", 4403, "NEU (!a1b2c3d4)") };

        var choices = TcpEndpointLists.BuildChoices(favorites, recent, found);
        Assert.Equal(new[] { TcpHostKind.Favorite, TcpHostKind.Favorite, TcpHostKind.Recent, TcpHostKind.Discovered },
            choices.Select(c => c.Kind));
        Assert.Equal(new[] { "10.0.0.1", "10.0.0.2", "10.0.0.9", "10.0.0.7" }, choices.Select(c => c.Host));
        Assert.Contains("Dach", choices[0].Label);
        Assert.Contains("10.0.0.1:4403", choices[0].Label);
        Assert.Equal("10.0.0.7", choices[3].ToString());                          // what lands in the editable field

        Assert.True(TcpEndpointLists.RemoveFavorite(favorites, new TcpEndpoint("10.0.0.1", 4403)));
        Assert.False(TcpEndpointLists.RemoveFavorite(favorites, new TcpEndpoint("10.0.0.1", 4403)));
    }

    [Fact]
    public void Settings_keep_network_nodes_and_the_position_source()
    {
        var original = new AppSettings
        {
            OwnPositionSource = "node",
            TcpRecentHosts = new() { new("192.168.1.50", 4403, "Dach"), new("meshnode.local", 4404) },
            TcpFavoriteHosts = new() { new("10.0.0.2", 4403, "Turm | Nord"), new("fe80::1", 4403, "v6") },
        };
        SettingsService.Save(original);
        var loaded = SettingsService.Load();

        Assert.Equal("node", loaded.OwnPositionSource);
        Assert.Equal(original.TcpRecentHosts, loaded.TcpRecentHosts);             // order is part of the meaning
        Assert.Equal(original.TcpFavoriteHosts, loaded.TcpFavoriteHosts);

        SettingsService.Save(new AppSettings());
        var fresh = SettingsService.Load();
        Assert.Equal("client", fresh.OwnPositionSource);
        Assert.Empty(fresh.TcpRecentHosts);
        Assert.Empty(fresh.TcpFavoriteHosts);
    }

    // ── mDNS ─────────────────────────────────────────────────────────────────

    private const string Service = "_meshtastic._tcp.local";

    private static byte[] Name(string name)
    {
        var bytes = new List<byte>();
        foreach (var label in name.Split('.'))
        {
            var l = Encoding.UTF8.GetBytes(label);
            bytes.Add((byte)l.Length);
            bytes.AddRange(l);
        }
        bytes.Add(0);
        return bytes.ToArray();
    }

    private static byte[] Record(byte[] name, ushort type, byte[] data)
    {
        var bytes = new List<byte>(name)
        {
            (byte)(type >> 8), (byte)type,
            0x80, 0x01,                 // cache flush + IN
            0, 0, 0, 120,               // ttl
            (byte)(data.Length >> 8), (byte)data.Length,
        };
        bytes.AddRange(data);
        return bytes.ToArray();
    }

    private static byte[] Txt(params string[] entries)
    {
        var bytes = new List<byte>();
        foreach (var e in entries)
        {
            var b = Encoding.UTF8.GetBytes(e);
            bytes.Add((byte)b.Length);
            bytes.AddRange(b);
        }
        return bytes.ToArray();
    }

    /// <summary>What an ESP32 node answers: PTR, then SRV, TXT and (optionally) A as additional records.
    /// The PTR target uses a compression pointer back to the service name at offset 12.</summary>
    private static byte[] Answer(bool withAddress = true)
    {
        const string instance = "Meshtastic._meshtastic._tcp.local";
        var ptrTarget = new List<byte> { 10 };
        ptrTarget.AddRange(Encoding.UTF8.GetBytes("Meshtastic"));
        ptrTarget.Add(0xC0); ptrTarget.Add(12);

        var srvData = new List<byte> { 0, 0, 0, 0, 0x11, 0x33 };   // priority, weight, port 4403
        srvData.AddRange(Name("Meshtastic.local"));

        var packet = new List<byte>
        {
            0, 0, 0x84, 0x00,           // response, authoritative
            0, 0,                       // no question
            0, 1,                       // one answer
            0, 0,
            0, (byte)(withAddress ? 3 : 2),
        };
        packet.AddRange(Record(Name(Service), 12, ptrTarget.ToArray()));
        packet.AddRange(Record(Name(instance), 33, srvData.ToArray()));
        packet.AddRange(Record(Name(instance), 16, Txt("shortname=DACH", "id=!a1b2c3d4", "pio_env=heltec-v3")));
        if (withAddress)
            packet.AddRange(Record(Name("Meshtastic.local"), 1, new byte[] { 192, 168, 1, 50 }));
        return packet.ToArray();
    }

    [Fact]
    public void Query_asks_for_the_service_and_a_unicast_answer()
    {
        var query = MdnsDiscovery.BuildQuery(Service);
        Assert.Equal(new byte[] { 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0 }, query[..12]);
        Assert.Equal(Name(Service), query[12..^4]);
        Assert.Equal(new byte[] { 0, 12, 0x80, 0x01 }, query[^4..]);              // PTR, IN + unicast response
        Assert.Throws<ArgumentException>(() => MdnsDiscovery.BuildQuery("a..b"));
    }

    [Fact]
    public void Answer_of_a_node_yields_address_port_and_what_it_says_about_itself()
    {
        var found = MdnsDiscovery.ParseResponse(Answer(), IPAddress.Parse("192.168.1.99"), Service);
        var node = Assert.Single(found);
        Assert.Equal("192.168.1.50", node.Host);                                  // the A record, not the sender
        Assert.Equal(4403, node.Port);
        Assert.Equal("DACH", node.Txt["shortname"]);
        Assert.Equal("heltec-v3", node.Txt["pio_env"]);
        Assert.Equal("DACH (!a1b2c3d4)", node.DisplayName);

        // Without an address record the node is where the packet came from.
        var bare = Assert.Single(MdnsDiscovery.ParseResponse(Answer(withAddress: false), IPAddress.Parse("192.168.1.99"), Service));
        Assert.Equal("192.168.1.99", bare.Host);

        // Another service on the network is none of ours.
        Assert.Empty(MdnsDiscovery.ParseResponse(Answer(), IPAddress.Loopback, "_http._tcp.local"));
    }

    [Fact]
    public void Display_name_copes_with_missing_parts()
    {
        MdnsService With(params (string, string)[] txt) =>
            new("i", "h", 4403, txt.ToDictionary(t => t.Item1, t => t.Item2));
        Assert.Equal("DACH", With(("shortname", "DACH")).DisplayName);
        Assert.Equal("!a1b2c3d4", With(("id", "!a1b2c3d4")).DisplayName);
        Assert.Equal("", With().DisplayName);
    }

    [Fact]
    public void Broken_packets_never_throw()
    {
        var good = Answer();
        var source = IPAddress.Parse("192.168.1.99");

        // Every truncation of a valid answer.
        for (int length = 0; length < good.Length; length++)
            _ = MdnsDiscovery.ParseResponse(good[..length], source, Service);

        // A query is no answer.
        Assert.Empty(MdnsDiscovery.ParseResponse(MdnsDiscovery.BuildQuery(Service), source, Service));

        // A name that points at itself.
        var loop = new byte[] { 0, 0, 0x84, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0xC0, 12, 0, 12, 0, 1, 0, 0, 0, 1, 0, 0 };
        Assert.Empty(MdnsDiscovery.ParseResponse(loop, source, Service));

        // A record length that runs past the packet, and a record count nobody could deliver.
        var lying = (byte[])good.Clone();
        lying[6] = 0xFF; lying[7] = 0xFF;
        _ = MdnsDiscovery.ParseResponse(lying, source, Service);

        // Random bytes with a response header.
        var random = new Random(113);
        for (int i = 0; i < 500; i++)
        {
            var noise = new byte[random.Next(12, 200)];
            random.NextBytes(noise);
            noise[2] |= 0x80;
            _ = MdnsDiscovery.ParseResponse(noise, source, Service);
        }
    }
}
