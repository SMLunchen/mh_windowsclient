using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using MQTTnet;
using MQTTnet.Adapter;
using MQTTnet.Client;
using MQTTnet.Exceptions;

namespace MeshhessenClient.Services;

/// <summary>How far a connection test got.</summary>
public enum MqttProbeOutcome
{
    /// <summary>The broker accepted the connection and the credentials.</summary>
    Success,
    /// <summary>The host name does not resolve.</summary>
    DnsFailure,
    /// <summary>The name resolves, but nobody answers on that port.</summary>
    TcpFailure,
    /// <summary>The port answers, the TLS handshake fails (certificate, or no TLS on that port).</summary>
    TlsFailure,
    /// <summary>The broker answered and said no (user name, password, client id).</summary>
    Rejected,
    /// <summary>No answer within the time limit.</summary>
    Timeout,
    /// <summary>Anything else.</summary>
    Other,
}

/// <summary>Result of one connection test. <see cref="SubscribeAllowed"/> is null when the test did not get
/// that far or no topic was given.</summary>
public sealed record MqttProbeResult(
    MqttProbeOutcome Outcome, MqttEndpoint Endpoint, string? Detail, TimeSpan Elapsed,
    string? SubscribeTopic = null, bool? SubscribeAllowed = null);

/// <summary>
/// One-shot test of an MQTT broker from this computer, the counterpart of "Test connection" in the Meshtastic
/// Android app: resolve the name, open the port, do the TLS handshake, log in. Each step that fails is named,
/// because "does not work" has four quite different causes. On success the test also asks for a subscription
/// to the topic the proxy would use, so a broker with per-user rights shows whether they are enough.
/// Nothing is published and nothing is sent to the mesh.
/// </summary>
public static class MqttProbe
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

    /// <summary>A client id of its own, with a random tail: it must not push the running proxy or the node
    /// itself off the broker (same id = taken over), and it does not carry the node number.</summary>
    public static string NewClientId() => $"meshhessenclient-probe-{Guid.NewGuid():N}"[..36];

    public static async Task<MqttProbeResult> RunAsync(
        MqttEndpoint endpoint, string? subscribeTopic = null, TimeSpan? timeout = null,
        CancellationToken cancellationToken = default,
        Func<string, CancellationToken, Task<IPAddress[]>>? resolver = null)
    {
        var limit = timeout ?? DefaultTimeout;
        var watch = Stopwatch.StartNew();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(limit);
        MqttProbeResult Result(MqttProbeOutcome outcome, string? detail = null, bool? subscribed = null) =>
            new(outcome, endpoint, detail, watch.Elapsed, subscribed == null ? null : subscribeTopic, subscribed);

        if (string.IsNullOrWhiteSpace(endpoint.Host))
            return Result(MqttProbeOutcome.DnsFailure);

        // ── 1. name ──────────────────────────────────────────────────────────
        IPAddress[] addresses;
        try
        {
            addresses = IPAddress.TryParse(endpoint.Host, out var literal)
                ? new[] { literal }
                : await (resolver ?? Dns.GetHostAddressesAsync)(endpoint.Host, cts.Token);
            if (addresses.Length == 0) return Result(MqttProbeOutcome.DnsFailure);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Result(MqttProbeOutcome.Timeout);
        }
        catch (SocketException ex)
        {
            return Result(MqttProbeOutcome.DnsFailure, ex.Message);
        }

        // ── 2. port ──────────────────────────────────────────────────────────
        try
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(addresses, endpoint.Port, cts.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Result(MqttProbeOutcome.Timeout);
        }
        catch (SocketException ex)
        {
            return Result(MqttProbeOutcome.TcpFailure, ex.Message);
        }

        // ── 3. TLS and login ─────────────────────────────────────────────────
        var remaining = limit - watch.Elapsed;
        if (remaining < TimeSpan.FromSeconds(1)) remaining = TimeSpan.FromSeconds(1);
        using var client = new MqttFactory().CreateMqttClient();
        try
        {
            await client.ConnectAsync(endpoint.BuildOptions(NewClientId(), remaining), cts.Token);
        }
        catch (Exception ex)
        {
            return Classify(ex, cancellationToken, timedOut: cts.IsCancellationRequested, Result);
        }

        // ── 4. may we listen where the proxy would? ──────────────────────────
        bool? subscribed = null;
        if (!string.IsNullOrWhiteSpace(subscribeTopic))
        {
            try
            {
                var answer = await client.SubscribeAsync(
                    new MqttClientSubscribeOptionsBuilder().WithTopicFilter(f => f.WithTopic(subscribeTopic)).Build(), cts.Token);
                subscribed = answer.Items.Count > 0 && answer.Items.All(i => (int)i.ResultCode <= 2);   // granted QoS 0..2
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                subscribed = false;
            }
        }
        try { await client.DisconnectAsync(new MqttClientDisconnectOptions(), CancellationToken.None); } catch { /* best effort */ }
        return Result(MqttProbeOutcome.Success, null, subscribed);
    }

    private static MqttProbeResult Classify(Exception ex, CancellationToken callerToken, bool timedOut,
        Func<MqttProbeOutcome, string?, bool?, MqttProbeResult> result)
    {
        if (callerToken.IsCancellationRequested) throw new OperationCanceledException(callerToken);

        for (Exception? e = ex; e != null; e = e.InnerException)
        {
            switch (e)
            {
                // Only an answer of the broker is a refusal. The library wraps a timeout or a broken line
                // during the login into the same exception, without a result.
                case MqttConnectingFailedException { Result: not null, ResultCode: not MqttClientConnectResultCode.Success } refused:
                    return result(MqttProbeOutcome.Rejected, refused.ResultCode.ToString(), null);
                case AuthenticationException tls:
                    return result(MqttProbeOutcome.TlsFailure, tls.Message, null);
            }
        }
        // Our own time limit ran out: the library then reports "connection closed", which says nothing
        if (timedOut) return result(MqttProbeOutcome.Timeout, null, null);
        for (Exception? e = ex; e != null; e = e.InnerException)
        {
            switch (e)
            {
                case MqttCommunicationTimedOutException:
                case OperationCanceledException:
                case TimeoutException:
                    return result(MqttProbeOutcome.Timeout, null, null);
                case SocketException socket:
                    return result(MqttProbeOutcome.TcpFailure, socket.Message, null);
            }
        }
        return result(MqttProbeOutcome.Other, ex.GetBaseException().Message, null);
    }
}
