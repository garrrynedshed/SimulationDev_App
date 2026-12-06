#:property PublishAot=false
using System.Text.Json;

if (args.Length is not (2 or 4) || args[0] != "--output" ||
    args.Length == 4 && args[2] != "--project" ||
    !Path.GetFileName(args[1]).Equals("tokens.json", StringComparison.OrdinalIgnoreCase))
{
    Console.Error.WriteLine("Usage: dotnet run --file tools/token-collector/CollectTokens.cs -- --output dashboard/tokens.json [--project REPOSITORY]");
    return 2;
}
try
{
    new Collector(Path.GetFullPath(args[1]), args.Length == 4 ? args[3] : null).Refresh();
    return 0;
}
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OverflowException or ArgumentException or JsonException or InvalidDataException)
{
    Console.Error.WriteLine($"Refresh failed ({ex.GetType().Name}). The previous snapshot is retained.");
    return 1;
}

record Counts(long Input, long Read, long Write, long Output, long Unclassified = 0)
{
    public long Total => checked(Input + Read + Write + Output + Unclassified);
    public Counts Plus(Counts rhs) => new(checked(Input + rhs.Input), checked(Read + rhs.Read),
        checked(Write + rhs.Write), checked(Output + rhs.Output), checked(Unclassified + rhs.Unclassified));
}

sealed class Provider(string name)
{
    public int Files, Issues, Duplicates, Forks, Outside, Records;
    public Counts? Usage;
    public readonly Dictionary<string,long> ByOwner = [];
    public void Add(Counts c, string owner = "")
    {
        Records++;
        Usage = Usage?.Plus(c) ?? c;
        ByOwner[owner] = checked(ByOwner.GetValueOrDefault(owner) + c.Total);
    }
    public object Summary() => new {
        provider = name, status = Usage == null ? "unavailable" : Issues + Forks > 0 ? "partial" : "observed",
        projectFiles = Files, usageRecords = Records, duplicates = Duplicates, excludedForkFiles = Forks,
        excludedOutsideScope = Outside, issues = Issues, inputTokens = Usage?.Input,
        cacheReadTokens = Usage?.Read, cacheWriteTokens = Usage?.Write, outputTokens = Usage?.Output,
        unclassifiedTokens = Usage?.Unclassified, totalTokens = Usage?.Total
    };
}

sealed class Collector
{
    readonly string output, project;
    readonly string[] owners;
    public Collector(string output, string? projectOverride)
    {
        this.output = output;
        var directory = new DirectoryInfo(Path.GetDirectoryName(output)!);
        var root = projectOverride == null ? directory.Parent?.FullName : Path.GetFullPath(projectOverride);
        if (root == null) throw new InvalidDataException("Missing project path.");
        if (projectOverride == null && !File.Exists(Path.Combine(root, "LineSimulator.slnx")))
        {
            // A deployed Dashboard folder may be outside its checkout.
            var current = new DirectoryInfo(Environment.CurrentDirectory);
            while (current != null && !File.Exists(Path.Combine(current.FullName, "LineSimulator.slnx"))) current = current.Parent;
            if (current == null) throw new InvalidDataException("Use --project for a deployed snapshot.");
            root = current.FullName;
        }
        project = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        using var ledger = JsonDocument.Parse(File.ReadAllText(Path.Combine(project, "dashboard/tasks.json")));
        if (ledger.RootElement.Get("tasks") is not { ValueKind: JsonValueKind.Array } tasks)
            throw new InvalidDataException("Missing task ledger.");
        owners = tasks.EnumerateArray().Select(t => t.Str("owner")).OfType<string>()
            .Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase).ToArray();
    }
    static readonly EnumerationOptions Logs = new() { RecurseSubdirectories = true, IgnoreInaccessible = false,
        AttributesToSkip = FileAttributes.ReparsePoint };
    bool InProject(string? cwd)
    {
        if (string.IsNullOrEmpty(cwd) || !Path.IsPathFullyQualified(cwd)) return false;
        var dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(cwd));
        return dir.Equals(project, StringComparison.OrdinalIgnoreCase) ||
            dir.StartsWith(project + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
    static StreamReader Open(string path) => new(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
    static bool FileError(Exception e) => e is IOException or UnauthorizedAccessException;
    static void Scan(string dir, Provider p, Action<string> read)
    {
        if (!Directory.Exists(dir)) return;
        try
        {
            foreach (string path in Directory.EnumerateFiles(dir, "*.jsonl", Logs))
                try { read(path); }
                catch (Exception e) when (FileError(e) || e is JsonException) { p.Issues++; }
        }
        catch (Exception e) when (FileError(e)) { p.Issues++; }
    }

    Provider Claude(string profile)
    {
        var p = new Provider("claude");
        var messages = new Dictionary<string,Counts>();
        var conflicts = new HashSet<string>();
        string folder = System.Text.RegularExpressions.Regex.Replace(project, "[^a-zA-Z0-9-]", "-");
        Scan(Path.Combine(profile, ".claude/projects", folder), p, path =>
        {
            p.Files++;
            using var reader = Open(path);
            while (reader.ReadLine() is {} line)
            {
                JsonDocument doc;
                try { doc = JsonDocument.Parse(line); } catch (JsonException) { p.Issues++; continue; }
                using (doc)
                {
                    var row = doc.RootElement;
                    var msg = row.Get("message");
                    if (row.Str("type") != "assistant" || msg.Str("model") == "<synthetic>") continue;
                    if (!InProject(row.Str("cwd"))) { p.Outside++; continue; }
                    var u = msg.Get("usage");
                    if (msg.Str("id") is not { Length: > 0 } id || u.Number("input_tokens") is not long input ||
                        u.Number("output_tokens") is not long output || u.Number("cache_read_input_tokens") is not long read ||
                        u.Number("cache_creation_input_tokens") is not long write) { p.Issues++; continue; }
                    var usage = new Counts(input, read, write, output);
                    if (messages.TryAdd(id, usage)) continue;
                    if (messages[id] == usage) p.Duplicates++;
                    else conflicts.Add(id);
                }
            }
        });
        p.Issues += conflicts.Count;
        foreach (var (id, c) in messages)
            if (!conflicts.Contains(id)) p.Add(c);
        return p;
    }

    Provider Codex(string profile)
    {
        var p = new Provider("codex");
        var sessions = new Dictionary<string,(string Owner, Counts Count)>();
        var conflicts = new HashSet<string>();
        void Read(string path)
        {
            using var reader = Open(path);
            using var header = JsonDocument.Parse(reader.ReadLine() ?? "{}");
            var meta = header.RootElement.Get("payload");
            if (header.RootElement.Str("type") != "session_meta" || !InProject(meta.Str("cwd"))) return;
            p.Files++;
            if (meta.Str("forked_from_id") != null) { p.Forks++; return; }
            if (meta.Str("id") is not { Length: > 0 } id) { p.Issues++; return; }
            string owner = owners.FirstOrDefault(x => x.Equals(meta.Str("agent_nickname"), StringComparison.OrdinalIgnoreCase)) ?? "";
            Counts? last = null;
            while (reader.ReadLine() is {} line)
            {
                // Parse structural fields only. Ignore message/response payloads.
                if (!line.Contains("token_count") && !line.Contains("turn_context") && !line.Contains("session_meta")) continue;
                JsonDocument parsed;
                try { parsed = JsonDocument.Parse(line); }
                catch (JsonException) when (reader.EndOfStream) { p.Issues++; break; }
                using var doc = parsed;
                var row = doc.RootElement;
                var payload = row.Get("payload");
                if (row.Str("type") is "session_meta" or "turn_context")
                {
                    if (!InProject(payload.Str("cwd")) || row.Str("type") == "session_meta" &&
                        (payload.Str("id") != id || payload.Str("forked_from_id") != null))
                    { p.Outside++; conflicts.Add(id); return; }
                }
                if (row.Str("type") != "event_msg" || payload.Str("type") != "token_count") continue;
                var info = payload.Get("info");
                if (info.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) continue;
                var u = info.Get("total_token_usage");
                if (u.Number("total_tokens") is not long total || u.Number("input_tokens") is not long input ||
                    u.Number("output_tokens") is not long output || u.Number("cached_input_tokens") is not long read ||
                    read > input || output > total || input > total - output ||
                    u.Number("cache_write_input_tokens") is > 0)
                { conflicts.Add(id); return; }
                var count = new Counts(input - read, read, 0, output, total - input - output);
                if (last != null && (count.Total < last.Total || count.Total == last.Total && count != last))
                { conflicts.Add(id); return; }
                if (count == last) p.Duplicates++;
                last = count;
            }
            if (last == null) { p.Issues++; return; }
            if (sessions.TryGetValue(id, out var prior))
            {
                if (prior.Owner != owner || prior.Count.Total == last.Total && prior.Count != last) conflicts.Add(id);
                p.Duplicates++;
                if (prior.Count.Total >= last.Total) return;
            }
            sessions[id] = (owner,last);
        }
        foreach (string folder in new[] { "sessions", "archived_sessions" })
            Scan(Path.Combine(profile, ".codex", folder), p, Read);
        p.Issues += conflicts.Count;
        foreach (var (id, s) in sessions)
            if (!conflicts.Contains(id)) p.Add(s.Count,s.Owner);
        return p;
    }

    public void Refresh()
    {
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var providers = new[] { Claude(profile), Codex(profile) };
        var tokens = owners.Append("").Select(name => {
            var observed = providers.Where(p => p.ByOwner.ContainsKey(name)).ToList();
            return new { owner = name == "" ? null : name, total = observed.Count == 0 ? (long?)null :
                observed.Sum(p => p.ByOwner[name]) };
        }).ToArray();
        var snapshot = new {
            schemaVersion = 1, asOfUtc = DateTimeOffset.UtcNow, projectPath = project,
            coverage = "Local observed usage only. Claude counts unique project assistant messages, including subagents, with cache reads and writes. Codex counts one cumulative total per project session, with cached input included once. Forked and mixed-workspace sessions are excluded. Only Codex nicknames matched to the task ledger receive named totals. Use Update token usage in Agent View Hub Management to regenerate.",
            tokens, providers = providers.Select(p => p.Summary())
        };
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        string staging = output + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(staging, JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = true }) + Environment.NewLine);
            File.Move(staging, output, true);
        }
        finally { File.Delete(staging); }
        Console.WriteLine($"Refreshed {output}. " + (providers.All(p => p.Usage == null) ?
            "Usage unavailable." : $"Observed tokens: {tokens.Sum(row => row.total)}."));
    }
}

static class Metadata
{
    internal static JsonElement Get(this JsonElement e, string key) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var child) ? child : default;
    internal static string? Str(this JsonElement e, string key) => e.Get(key) is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;
    internal static long? Number(this JsonElement e, string key) => e.Get(key) is { ValueKind: JsonValueKind.Number } v &&
        v.TryGetInt64(out long n) && n >= 0 ? n : null;
}
