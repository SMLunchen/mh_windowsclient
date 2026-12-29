using MQTTnet.Client;

namespace MeshhessenClient.Services;

/// <summary>
/// Where an MQTT configuration of a node points: host, port, TLS and the credentials that are really used.
/// One place for the proxy and for the connection test, so the test cannot pass where the proxy fails.
/// </summary>
public sealed record MqttEndpoint(string Host, int Port, bool Tls, string? Username, string? Password, bool IsDefaultServer)
{
    // The firmware's own defaults (src/mqtt/MQTT.h / Default.h): an empty address means the public broker
    // with its public credentials.
    public const string DefaultServer = "mqtt.meshtastic.org";
    public const string DefaultUsername = "meshdev";
    public const string DefaultPassword = "large4cats";
    public const int PlainPort = 1883, TlsPort = 8883;

    /// <summary>Reads the address field of the MQTT settings: <c>host</c>, <c>host:port</c>, an IPv6 literal
    /// in brackets, with or without a scheme in front. TLS is taken as given; the port follows it when none
    /// is named.</summary>
    public static MqttEndpoint Resolve(string? address, bool tls, string? username, string? password)
    {
        string text = (address ?? string.Empty).Trim();
        bool isDefault = text.Length == 0;
        if (isDefault)
        {
            // As the firmware does it: no address, so its default server and that server's credentials
            return new MqttEndpoint(DefaultServer, tls ? TlsPort : PlainPort, tls, DefaultUsername, DefaultPassword, true);
        }

        int scheme = text.IndexOf("://", StringComparison.Ordinal);
        if (scheme >= 0) text = text[(scheme + 3)..];
        int slash = text.IndexOf('/');
        if (slash >= 0) text = text[..slash];

        string host = text;
        int port = tls ? TlsPort : PlainPort;
        if (text.StartsWith('['))
        {
            int close = text.IndexOf(']');
            if (close > 0)
            {
                host = text[1..close];
                if (close + 1 < text.Length && text[close + 1] == ':' && int.TryParse(text[(close + 2)..], out var p6) && p6 is > 0 and < 65536)
                    port = p6;
            }
        }
        else if (text.Count(c => c == ':') == 1)
        {
            int idx = text.IndexOf(':');
            host = text[..idx];
            if (int.TryParse(text[(idx + 1)..], out var p) && p is > 0 and < 65536) port = p;
        }

        return new MqttEndpoint(host.Trim(), port, tls,
            string.IsNullOrEmpty(username) ? null : username,
            string.IsNullOrEmpty(username) ? null : password,
            string.Equals(host.Trim(), DefaultServer, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The root topic as the firmware uses it: "msh" when the field is empty, no slash at the end.</summary>
    public static string RootTopic(string? root) =>
        string.IsNullOrWhiteSpace(root) ? "msh" : root.Trim().TrimEnd('/');

    /// <summary>Client options for this endpoint.</summary>
    public MqttClientOptions BuildOptions(string clientId, TimeSpan? timeout = null)
    {
        var builder = new MqttClientOptionsBuilder()
            .WithClientId(clientId)
            .WithTcpServer(Host, Port)
            .WithCleanSession(true)
            .WithKeepAlivePeriod(TimeSpan.FromSeconds(60));
        if (timeout is { } t) builder = builder.WithTimeout(t);
        if (Tls) builder = builder.WithTlsOptions(o => o.UseTls());
        if (!string.IsNullOrEmpty(Username)) builder = builder.WithCredentials(Username, Password ?? string.Empty);
        return builder.Build();
    }
}
