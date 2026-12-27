using System.IO;
using System.Net.Http;
using System.Reflection;

namespace MeshhessenClient.Services.Observatory;

public sealed record MapImportResult(bool Ok, int Nodes, int Links, int Skipped, string? Error, DateTime AtUtc);

/// <summary>
/// Optional online source of the observatory: the node file of the Meshhessen community map. It covers
/// Hesse, more exactly what reaches the Hessian MQTT systems, so it is OFF unless the user switches it on.
/// The client only downloads; nothing is sent besides the request itself. The map keeps link entries for
/// a few hours only, so every download is added to the local store, which builds the history.
/// </summary>
public sealed class MeshMapImportService : IDisposable
{
    public const string SourceId   = "meshhessen-map";
    public const string DefaultUrl = "https://map.meshhessen.de/nodes.json";
    /// <summary>The file is about 200 KB today; anything far beyond that is not the node file.</summary>
    public const int MaxBytes = 16 * 1024 * 1024;
    /// <summary>The server rewrites the file once a minute; asking more often than this gains nothing.</summary>
    public static readonly TimeSpan MinInterval = TimeSpan.FromMinutes(5);

    private readonly TelemetryDatabaseService _db;
    private readonly HttpClient _http;
    private readonly string _url;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public MapImportResult? Last { get; private set; }

    public MeshMapImportService(TelemetryDatabaseService db, HttpMessageHandler? handler = null, string url = DefaultUrl)
    {
        _db = db;
        _url = url;
        _http = handler == null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = TimeSpan.FromSeconds(30);
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0";
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"MeshhessenClient/{version}");
    }

    /// <summary>Downloads the node file and adds it to the local store. Never throws: the result says
    /// what happened. <paramref name="force"/> skips the minimum interval (the user pressed the button).</summary>
    public async Task<MapImportResult> FetchAsync(bool force = false, DateTime? nowUtc = null, CancellationToken ct = default)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        if (!force && Last is { Ok: true } last && now - last.AtUtc < MinInterval) return last;
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var resp = await _http.GetAsync(_url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return Last = new MapImportResult(false, 0, 0, 0, $"HTTP {(int)resp.StatusCode}", now);
            if (resp.Content.Headers.ContentLength is long len && len > MaxBytes)
                return Last = new MapImportResult(false, 0, 0, 0, "file too large", now);

            await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(chunk, ct).ConfigureAwait(false)) > 0)
            {
                if (buffer.Length + read > MaxBytes)
                    return Last = new MapImportResult(false, 0, 0, 0, "file too large", now);
                buffer.Write(chunk, 0, read);
            }

            var snap = MeshMapSnapshot.Parse(buffer.GetBuffer().AsSpan(0, (int)buffer.Length), now);
            _db.StoreMapSnapshot(SourceId, snap, now);
            Logger.Info($"[Observatory] map file: {snap.Nodes.Count} nodes, {snap.Links.Count} links, {snap.Skipped} skipped");
            await FetchAntennasAsync(now, ct).ConfigureAwait(false);
            return Last = new MapImportResult(true, snap.Nodes.Count, snap.Links.Count, snap.Skipped, null, now);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return new MapImportResult(false, 0, 0, 0, "cancelled", now);
        }
        catch (Exception ex)
        {
            Logger.Warn($"[Observatory] map file could not be loaded: {ex.Message}");
            return Last = new MapImportResult(false, 0, 0, 0, ex.Message, now);
        }
        finally { _gate.Release(); }
    }

    /// <summary>How long an antenna entry is taken as current. Antennas change rarely.</summary>
    public static readonly TimeSpan AntennaMaxAge = TimeSpan.FromDays(7);
    public const int MaxAntennaRequestsPerRun = 40;

    /// <summary>The largest antenna list that is read (the list is a few kilobytes per hundred entries).</summary>
    public const int MaxAntennaListBytes = 4 * 1024 * 1024;

    /// <summary>Loads the antennas the map has on record. First the list of all of them in one request
    /// (<c>/api/antennas</c>): it replaces what is stored, so an entry made or changed at the map arrives
    /// with the next download. A map that does not know the list yet (404) is asked node by node as
    /// before: the gateways and the nodes that take part in a link, 404 = no entry, remembered for
    /// <see cref="AntennaMaxAge"/>. Any other failure ends the run: a server in trouble is left alone.</summary>
    private async Task FetchAntennasAsync(DateTime now, CancellationToken ct)
    {
        try
        {
            string root = new Uri(_url).GetLeftPart(UriPartial.Authority);
            using (var all = await _http.GetAsync($"{root}/api/antennas", HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                if (all.IsSuccessStatusCode)
                {
                    if (all.Content.Headers.ContentLength is long len && len > MaxAntennaListBytes) return;
                    var bytes = await all.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
                    if (bytes.Length > MaxAntennaListBytes) return;
                    var list = MeshMapSnapshot.ParseAntennaList(bytes);
                    if (list == null) { Logger.Warn("[Observatory] antenna list: not the expected answer, antennas left as they are"); return; }
                    _db.StoreAntennaList(SourceId, list, now);
                    Logger.Info($"[Observatory] antennas: {list.Count} in the map's list");
                    return;
                }
                if (all.StatusCode != System.Net.HttpStatusCode.NotFound) return;
            }
            int found = 0, asked = 0;
            foreach (uint id in _db.GetNodesNeedingAntenna(SourceId, now - AntennaMaxAge, MaxAntennaRequestsPerRun))
            {
                using var resp = await _http.GetAsync($"{root}/api/nodes/!{id:x8}/antenna", ct).ConfigureAwait(false);
                asked++;
                if (resp.StatusCode == System.Net.HttpStatusCode.NotFound) { _db.StoreAntenna(SourceId, id, null, now); continue; }
                if (!resp.IsSuccessStatusCode) break;
                var body = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
                if (body.Length > 64 * 1024) break;
                var antenna = MeshMapSnapshot.ParseAntenna(body);
                _db.StoreAntenna(SourceId, id, antenna, now);
                if (antenna != null) found++;
            }
            if (asked > 0) Logger.Info($"[Observatory] antennas: asked for {asked} nodes, {found} with an entry");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Logger.Warn($"[Observatory] antenna data could not be loaded: {ex.Message}");
        }
    }

    public void Dispose() { _http.Dispose(); _gate.Dispose(); }
}
