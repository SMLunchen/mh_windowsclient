using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace MeshhessenClient.Services;

/// <summary>A service instance answered by a node on the local network.</summary>
public sealed record MdnsService(string Instance, string Host, int Port, IReadOnlyDictionary<string, string> Txt)
{
    /// <summary>"KURZ (!id)" from what a Meshtastic node announces about itself; either part may be missing.</summary>
    public string DisplayName
    {
        get
        {
            Txt.TryGetValue("shortname", out var shortName);
            Txt.TryGetValue("id", out var id);
            shortName = shortName?.Trim();
            id = id?.Trim();
            if (!string.IsNullOrEmpty(shortName) && !string.IsNullOrEmpty(id)) return $"{shortName} ({id})";
            if (!string.IsNullOrEmpty(shortName)) return shortName;
            return string.IsNullOrEmpty(id) ? string.Empty : id;
        }
    }
}

/// <summary>
/// One-shot DNS-SD lookup over multicast DNS, enough to find Meshtastic nodes on the local network the way
/// the phone apps do. The firmware announces <c>_meshtastic._tcp</c> on its API port with the TXT entries
/// <c>shortname</c>, <c>id</c> and <c>pio_env</c>. The query goes out from an ephemeral port with the
/// unicast-response bit set, so responders answer directly to us and no listener on port 5353 is needed.
/// Everything received is untrusted network input: the parser checks every length and never throws.
/// </summary>
public static class MdnsDiscovery
{
    public const string MeshtasticService = "_meshtastic._tcp.local";

    private static readonly IPEndPoint MulticastGroup = new(IPAddress.Parse("224.0.0.251"), 5353);
    private const ushort TypeA = 1, TypePtr = 12, TypeTxt = 16, TypeSrv = 33;
    private const int MaxNameJumps = 16;
    private const int MaxRecords = 256;

    /// <summary>A PTR question for <paramref name="serviceType"/> asking for a unicast answer.</summary>
    public static byte[] BuildQuery(string serviceType)
    {
        var packet = new List<byte>
        {
            0, 0,       // id
            0, 0,       // flags: standard query
            0, 1,       // one question
            0, 0, 0, 0, 0, 0,
        };
        foreach (var label in serviceType.Trim('.').Split('.'))
        {
            var bytes = Encoding.UTF8.GetBytes(label);
            if (bytes.Length is 0 or > 63) throw new ArgumentException("invalid service type", nameof(serviceType));
            packet.Add((byte)bytes.Length);
            packet.AddRange(bytes);
        }
        packet.Add(0);
        packet.Add(0); packet.Add((byte)TypePtr);
        packet.Add(0x80); packet.Add(0x01);     // class IN + "unicast response wanted"
        return packet.ToArray();
    }

    /// <summary>Extracts the instances of <paramref name="serviceType"/> from one response packet. A node that
    /// sends no address record is reachable at the address the packet came from.</summary>
    public static List<MdnsService> ParseResponse(byte[] packet, IPAddress source, string serviceType)
    {
        var services = new List<MdnsService>();
        try
        {
            if (packet.Length < 12) return services;
            if ((packet[2] & 0x80) == 0) return services;                  // a query, not a response
            int questions = (packet[4] << 8) | packet[5];
            int records = ((packet[6] << 8) | packet[7]) + ((packet[8] << 8) | packet[9]) + ((packet[10] << 8) | packet[11]);
            if (records > MaxRecords) records = MaxRecords;
            int pos = 12;
            for (int i = 0; i < questions; i++)
            {
                if (ReadName(packet, ref pos) == null) return services;
                pos += 4;
            }

            var type = serviceType.Trim('.');
            var instances = new List<string>();
            var srv = new Dictionary<string, (string Target, int Port)>(StringComparer.OrdinalIgnoreCase);
            var txt = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            var addresses = new Dictionary<string, IPAddress>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < records; i++)
            {
                var name = ReadName(packet, ref pos);
                if (name == null || pos + 10 > packet.Length) break;
                int rrType = (packet[pos] << 8) | packet[pos + 1];
                int length = (packet[pos + 8] << 8) | packet[pos + 9];
                pos += 10;
                int end = pos + length;
                if (end > packet.Length) break;

                switch (rrType)
                {
                    case TypePtr:
                    {
                        int p = pos;
                        var instance = ReadName(packet, ref p);
                        if (instance != null && string.Equals(name, type, StringComparison.OrdinalIgnoreCase))
                            instances.Add(instance);
                        break;
                    }
                    case TypeSrv when length >= 7:
                    {
                        int port = (packet[pos + 4] << 8) | packet[pos + 5];
                        int p = pos + 6;
                        var target = ReadName(packet, ref p);
                        if (target != null && port > 0) srv[name] = (target, port);
                        break;
                    }
                    case TypeTxt:
                    {
                        var entries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        int p = pos;
                        while (p < end)
                        {
                            int len = packet[p++];
                            if (len == 0 || p + len > end) break;
                            var entry = Encoding.UTF8.GetString(packet, p, len);
                            p += len;
                            int eq = entry.IndexOf('=');
                            if (eq > 0) entries[entry[..eq]] = entry[(eq + 1)..];
                        }
                        txt[name] = entries;
                        break;
                    }
                    case TypeA when length == 4:
                        addresses[name] = new IPAddress(new ReadOnlySpan<byte>(packet, pos, 4));
                        break;
                }
                pos = end;
            }

            // A responder may leave the PTR out when it answers with the instance records directly.
            foreach (var key in srv.Keys)
                if (key.EndsWith("." + type, StringComparison.OrdinalIgnoreCase)
                    && !instances.Contains(key, StringComparer.OrdinalIgnoreCase))
                    instances.Add(key);

            foreach (var instance in instances.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!srv.TryGetValue(instance, out var where)) continue;
                var host = addresses.TryGetValue(where.Target, out var a) ? a : source;
                services.Add(new MdnsService(instance, host.ToString(), where.Port,
                    txt.TryGetValue(instance, out var t) ? t : new Dictionary<string, string>()));
            }
        }
        catch (Exception ex)
        {
            Logger.WriteLine($"[mDNS] malformed response from {source}: {ex.Message}");
            services.Clear();
        }
        return services;
    }

    /// <summary>Reads a possibly compressed DNS name at <paramref name="pos"/> and moves past it. Null when the
    /// name runs out of the packet or the compression pointers loop.</summary>
    private static string? ReadName(byte[] packet, ref int pos)
    {
        var name = new StringBuilder();
        int cursor = pos;
        int jumps = 0;
        bool jumped = false;
        while (true)
        {
            if (cursor >= packet.Length) return null;
            int len = packet[cursor];
            if (len == 0)
            {
                if (!jumped) pos = cursor + 1;
                return name.ToString();
            }
            if ((len & 0xC0) == 0xC0)
            {
                if (cursor + 1 >= packet.Length || ++jumps > MaxNameJumps) return null;
                int target = ((len & 0x3F) << 8) | packet[cursor + 1];
                if (!jumped) pos = cursor + 2;
                jumped = true;
                if (target >= packet.Length) return null;
                cursor = target;
                continue;
            }
            if ((len & 0xC0) != 0 || cursor + 1 + len > packet.Length || name.Length > 255) return null;
            if (name.Length > 0) name.Append('.');
            name.Append(Encoding.UTF8.GetString(packet, cursor + 1, len));
            cursor += 1 + len;
        }
    }

    /// <summary>Asks on every active IPv4 interface and collects the answers for <paramref name="timeout"/>.
    /// Never throws; an empty list means nobody answered (or multicast is blocked on this network).</summary>
    public static async Task<IReadOnlyList<MdnsService>> DiscoverAsync(string serviceType, TimeSpan timeout, CancellationToken ct)
    {
        var found = new Dictionary<string, MdnsService>(StringComparer.OrdinalIgnoreCase);
        var sockets = new List<UdpClient>();
        try
        {
            foreach (var address in LocalIPv4Addresses())
            {
                try
                {
                    var udp = new UdpClient(new IPEndPoint(address, 0));
                    udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 255);
                    sockets.Add(udp);
                }
                catch (Exception ex)
                {
                    Logger.WriteLine($"[mDNS] cannot use {address}: {ex.Message}");
                }
            }
            if (sockets.Count == 0)
            {
                Logger.WriteLine("[mDNS] no usable IPv4 interface");
                return Array.Empty<MdnsService>();
            }

            var query = BuildQuery(serviceType);
            using var window = CancellationTokenSource.CreateLinkedTokenSource(ct);
            window.CancelAfter(timeout);
            var receivers = sockets.Select(s => ReceiveAsync(s, serviceType, found, window.Token)).ToList();

            // Twice: the first packet can be lost while the switch or access point still learns the group.
            for (int round = 0; round < 2 && !window.IsCancellationRequested; round++)
            {
                foreach (var udp in sockets)
                {
                    try { await udp.SendAsync(query, query.Length, MulticastGroup); }
                    catch (Exception ex) { Logger.WriteLine($"[mDNS] send failed: {ex.Message}"); }
                }
                try { await Task.Delay(TimeSpan.FromSeconds(1), window.Token); }
                catch (OperationCanceledException) { break; }
            }
            await Task.WhenAll(receivers);
        }
        catch (Exception ex)
        {
            Logger.WriteLine($"[mDNS] discovery failed: {ex.Message}");
        }
        finally
        {
            foreach (var udp in sockets)
                try { udp.Dispose(); } catch { }
        }
        ct.ThrowIfCancellationRequested();
        Logger.WriteLine($"[mDNS] {serviceType}: {found.Count} answer(s)");
        lock (found) return found.Values.ToList();
    }

    private static async Task ReceiveAsync(UdpClient udp, string serviceType, Dictionary<string, MdnsService> found, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            UdpReceiveResult result;
            try { result = await udp.ReceiveAsync(ct); }
            catch (OperationCanceledException) { return; }
            catch (ObjectDisposedException) { return; }
            catch (SocketException) { continue; }   // e.g. an ICMP "port unreachable" echoed back on Windows

            foreach (var service in ParseResponse(result.Buffer, result.RemoteEndPoint.Address, serviceType))
                lock (found) found[$"{service.Host}:{service.Port}"] = service;
        }
    }

    private static IEnumerable<IPAddress> LocalIPv4Addresses()
    {
        NetworkInterface[] interfaces;
        try { interfaces = NetworkInterface.GetAllNetworkInterfaces(); }
        catch { yield break; }
        foreach (var nic in interfaces)
        {
            if (nic.OperationalStatus != OperationalStatus.Up) continue;
            if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback || !nic.SupportsMulticast) continue;
            IPInterfaceProperties properties;
            try { properties = nic.GetIPProperties(); }
            catch { continue; }
            foreach (var unicast in properties.UnicastAddresses)
                if (unicast.Address.AddressFamily == AddressFamily.InterNetwork)
                    yield return unicast.Address;
        }
    }
}
