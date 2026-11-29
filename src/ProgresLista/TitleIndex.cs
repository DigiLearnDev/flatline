using System.IO;
using System.Text.Json;

namespace ProgresLista;

/// <summary>
/// Mapuje CLI session ID (co dostává hook) na název session z levého panelu desktop aplikace Claude.
/// Desktop app ukládá metadata do %LOCALAPPDATA%\Claude-Data\*\claude-code-sessions\**\local_*.json
/// (pole title, cliSessionId, lastAssistantCliSessionId). Soubory se čtou znovu jen při změně.
/// Z pole spawnedFrom zjistí i umbrellu, která session spustila (kromě sessions, které uživatel
/// od umbrelly odpojil: lineageDetached) a zda je session archivovaná (isArchived).
/// </summary>
public sealed class TitleIndex
{
    private readonly Dictionary<string, (DateTime Stamp, string? Title, string[] CliIds, string? Parent, bool Archived)> _files = new();
    private readonly Dictionary<string, string> _titles = new();

    private readonly Dictionary<string, string> _localIds = new();
    private readonly Dictionary<string, string> _spawnedBy = new();        // local id → local id session, která ji spustila
    private readonly Dictionary<string, string[]> _cliIdsOfLocal = new();  // local id → jeho CLI ID
    private readonly HashSet<string> _archived = new();                    // CLI ID archivovaných sessions

    /// <summary>Session je v desktop aplikaci archivovaná.</summary>
    public bool IsArchived(string cliSessionId) => _archived.Contains(cliSessionId);

    /// <summary>
    /// Sessions, které tuto session spustily, od nejbližší po nejvzdálenější; každá jako sada svých CLI ID
    /// (může jich být víc, např. po rewindu). Prázdné, když session nikdo nespustil.
    /// </summary>
    public IEnumerable<string[]> SpawnChain(string cliSessionId)
    {
        if (!_localIds.TryGetValue(cliSessionId, out var local)) yield break;
        var seen = new HashSet<string> { local };
        while (_spawnedBy.TryGetValue(local, out var up) && seen.Add(up))
        {
            local = up;
            if (_cliIdsOfLocal.TryGetValue(local, out var ids)) yield return ids;
        }
    }

    /// <summary>Odkaz, který otevře session v desktop aplikaci Claude; null pro sessions z CLI.</summary>
    public string? AppLink(string cliSessionId) =>
        _localIds.TryGetValue(cliSessionId, out var l) ? "claude://claude.ai/epitaxy/" + l : null;

    public string? Lookup(string cliSessionId) =>
        _titles.TryGetValue(cliSessionId, out var t) ? t : null;

    public void Refresh()
    {
        var root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Claude-Data");
        if (!Directory.Exists(root)) return;

        var seen = new HashSet<string>();
        foreach (var dir in Directory.EnumerateDirectories(root))
        {
            var sessions = Path.Combine(dir, "claude-code-sessions");
            if (!Directory.Exists(sessions)) continue;
            foreach (var file in Directory.EnumerateFiles(sessions, "local_*.json", SearchOption.AllDirectories))
            {
                seen.Add(file);
                var stamp = File.GetLastWriteTimeUtc(file);
                if (_files.TryGetValue(file, out var cached) && cached.Stamp == stamp) continue;
                _files[file] = (stamp, ReadTitle(file, out var ids, out var parent, out var archived), ids, parent, archived);
            }
        }
        foreach (var gone in _files.Keys.Where(k => !seen.Contains(k)).ToList()) _files.Remove(gone);

        _titles.Clear();
        _localIds.Clear();
        _spawnedBy.Clear();
        _cliIdsOfLocal.Clear();
        _archived.Clear();
        foreach (var (file, (_, title, ids, parent, archived)) in _files)
        {
            var local = Path.GetFileNameWithoutExtension(file);
            _cliIdsOfLocal[local] = ids;
            if (parent != null) _spawnedBy[local] = parent;
            foreach (var id in ids)
            {
                // Název souboru je ID session v desktop aplikaci (local_…), z něj vzniká odkaz.
                _localIds[id] = local;
                if (archived) _archived.Add(id);
                if (!string.IsNullOrWhiteSpace(title)) _titles[id] = title;
            }
        }
    }

    private static string? ReadTitle(string file, out string[] cliIds, out string? parent, out bool archived)
    {
        cliIds = Array.Empty<string>();
        parent = null;
        archived = false;
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var doc = JsonDocument.Parse(stream);
            var r = doc.RootElement;
            cliIds = new[] { "cliSessionId", "lastAssistantCliSessionId" }
                .Select(p => r.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null)
                .Where(s => !string.IsNullOrEmpty(s)).Select(s => s!).Distinct().ToArray();
            archived = r.TryGetProperty("isArchived", out var a) && a.ValueKind == JsonValueKind.True;
            bool detached = r.TryGetProperty("lineageDetached", out var d) && d.ValueKind == JsonValueKind.True;
            if (!detached && r.TryGetProperty("spawnedFrom", out var sf) && sf.ValueKind == JsonValueKind.Object
                && sf.TryGetProperty("sessionId", out var ps) && ps.ValueKind == JsonValueKind.String)
                parent = ps.GetString();
            return r.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
        }
        catch { return null; } // soubor se právě zapisuje, načte se příště
    }
}
