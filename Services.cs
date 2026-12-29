using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AnalysisServices.AdomdClient;

namespace PbiGateway;

// ---------------- 配置 ----------------

public sealed class UserConfig
{
    public string Username { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Role { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public List<GrantConfig> Grants { get; set; } = new();
}

public sealed class GrantConfig
{
    public string Alias { get; set; } = "";
    public bool AllData { get; set; } = true;
    public List<string> Roles { get; set; } = new();
    public string? CustomData { get; set; }
}

public sealed class RoleConfig
{
    public string Title { get; set; } = "";
    public List<string> Pages { get; set; } = new();
    public bool IsAdmin { get; set; }
    public bool AllowCustomDax { get; set; }
    public List<string> Templates { get; set; } = new();
}

public sealed class TemplateConfig
{
    public string Title { get; set; } = "";
    public string Dax { get; set; } = "";
}

public sealed class AppConfig
{
    public int Port { get; set; } = 5090;
    public string Host { get; set; } = "0.0.0.0";
    public int SessionHours { get; set; } = 8;
    public int DefaultMaxRows { get; set; } = 1000;
    public int MaxRowsLimit { get; set; } = 100000;
    public int MaxConcurrencyPerModel { get; set; } = 3;
    public int QueueTimeoutSeconds { get; set; } = 10;
    public List<UserConfig> Users { get; set; } = new();
    public Dictionary<string, RoleConfig> Roles { get; set; } = new();
    public Dictionary<string, string> Aliases { get; set; } = new();
    public Dictionary<string, TemplateConfig> Templates { get; set; } = new();
    public Dictionary<string, PageMetaConfig> Pages { get; set; } = new();
    public SemanticConfig Semantic { get; set; } = new();
}

public sealed class SemanticMeasure
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string Format { get; set; } = "money";
}

public sealed class SemanticDimension
{
    public string Key { get; set; } = "";
    public string Title { get; set; } = "";
    public string Table { get; set; } = "";
    public string Column { get; set; } = "";
}

public sealed class SemanticConfig
{
    public List<SemanticMeasure> Measures { get; set; } = new();
    public List<SemanticDimension> Dimensions { get; set; } = new();
}

public sealed class PageMetaConfig
{
    public string Title { get; set; } = "";
    public string? Model { get; set; }
    public List<string> Measures { get; set; } = new();
    public List<string> Templates { get; set; } = new();
}

public static class ConfigStore
{
    public static string Root = "";
    public static string PathFile => System.IO.Path.Combine(Root, "config.json");
    public static AppConfig Cfg = new();

    public static void Load(string root)
    {
        Root = root;
        var json = File.ReadAllText(PathFile);
        Cfg = JsonSerializer.Deserialize<AppConfig>(json, JsonOpts) ?? new AppConfig();
    }

    public static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static void Save()
    {
        var tmp = PathFile + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(Cfg, JsonOpts));
        File.Move(tmp, PathFile, true);
    }

    public static string AliasFor(string instanceName)
    {
        if (Cfg.Aliases.TryGetValue(instanceName, out var a) && !string.IsNullOrWhiteSpace(a)) return a;
        return instanceName;
    }

    public static string? InstanceForAlias(string alias)
    {
        foreach (var kv in Cfg.Aliases)
            if (string.Equals(kv.Value, alias, StringComparison.OrdinalIgnoreCase)) return kv.Key;
        return null;
    }
}

// ---------------- 口令与会话 ----------------

public static class Passwords
{
    const int Iterations = 100000;

    public static bool Verify(string password, string stored)
    {
        var parts = (stored ?? "").Split('$');
        if (parts.Length != 3 || parts[0] != "pbkdf2") return false;
        try
        {
            var salt = Convert.FromHexString(parts[1]);
            var expect = Convert.FromHexString(parts[2]);
            var got = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, expect.Length);
            return got.Length == expect.Length && CryptographicOperations.FixedTimeEquals(got, expect);
        }
        catch { return false; }
    }

    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
        return "pbkdf2$" + Convert.ToHexString(salt).ToLowerInvariant() + "$" + Convert.ToHexString(hash).ToLowerInvariant();
    }
}

public sealed class SessionInfo
{
    public string Sid { get; set; } = "";
    public string Username { get; set; } = "";
    public DateTime Expires { get; set; }
}

public sealed class SessionStore
{
    readonly ConcurrentDictionary<string, SessionInfo> _map = new();
    public int Hours { get; set; } = 8;

    public SessionInfo Create(string username)
    {
        var sid = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        var s = new SessionInfo { Sid = sid, Username = username, Expires = DateTime.UtcNow.AddHours(Hours) };
        _map[sid] = s;
        return s;
    }
    public SessionInfo? Get(string? sid)
    {
        if (string.IsNullOrEmpty(sid)) return null;
        if (!_map.TryGetValue(sid, out var s)) return null;
        if (s.Expires < DateTime.UtcNow) { _map.TryRemove(sid, out _); return null; }
        return s;
    }
    public void Remove(string? sid) { if (!string.IsNullOrEmpty(sid)) _map.TryRemove(sid, out _); }
    public void KillUser(string username)
    {
        foreach (var kv in _map) if (kv.Value.Username == username) _map.TryRemove(kv.Key, out _);
    }
}

// ---------------- 审计 ----------------

public static class Audit
{
    static readonly object Lock = new();
    static readonly JsonSerializerOptions Compact = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static void Write(object entry)
    {
        try
        {
            var dir = System.IO.Path.Combine(ConfigStore.Root, "logs");
            Directory.CreateDirectory(dir);
            var json = JsonSerializer.Serialize(entry, Compact);
            var dict = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json) ?? new();
            var flat = new Dictionary<string, object?> { ["ts"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ") };
            foreach (var kv in dict) flat[kv.Key] = kv.Value;
            lock (Lock) File.AppendAllText(System.IO.Path.Combine(dir, "audit.log"), JsonSerializer.Serialize(flat, Compact) + "\n");
        }
        catch { }
    }

    public static List<Dictionary<string, JsonElement>> Tail(int limit)
    {
        var file = System.IO.Path.Combine(ConfigStore.Root, "logs", "audit.log");
        if (!File.Exists(file)) return new();
        var lines = File.ReadAllLines(file).Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
        var res = new List<Dictionary<string, JsonElement>>();
        foreach (var l in lines.Skip(Math.Max(0, lines.Count - limit)).Reverse())
        {
            try { res.Add(JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(l) ?? new()); } catch { }
        }
        return res;
    }
}


// ---------------- AI 辅助 ----------------

public sealed class LlmMessage
{
    public string Role { get; set; } = "user";
    public string Content { get; set; } = "";
}

public sealed class LlmRequest
{
    public string Provider { get; set; } = "openai";
    public string BaseUrl { get; set; } = "";
    public string ApiKey { get; set; } = "";
    public string Model { get; set; } = "";
    public double? Temperature { get; set; }
    public int? MaxTokens { get; set; }
    public bool JsonMode { get; set; }
}

public static class AiCore
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(90) };

    public static async Task<(string? text, string? error)> ChatAsync(LlmRequest r, List<LlmMessage> messages)
    {
        if (string.IsNullOrWhiteSpace(r.BaseUrl) || string.IsNullOrWhiteSpace(r.ApiKey) || string.IsNullOrWhiteSpace(r.Model))
            return (null, "AI 配置不完整：需要接口地址、API Key、模型名");
        var baseUrl = r.BaseUrl.Trim().TrimEnd('/');
        if (!baseUrl.StartsWith("http://") && !baseUrl.StartsWith("https://"))
            return (null, "接口地址必须以 http:// 或 https:// 开头");
        var provider = (r.Provider ?? "openai").ToLowerInvariant();
        var temp = r.Temperature ?? 0.2;
        var maxTokens = r.MaxTokens ?? 1200;
        try
        {
            if (provider == "anthropic") return await ChatAnthropic(baseUrl, r, messages, temp, maxTokens);
            if (provider == "gemini" || provider == "google") return await ChatGemini(baseUrl, r, messages, temp, maxTokens);
            return await ChatOpenAi(baseUrl, r, messages, temp, maxTokens);
        }
        catch (TaskCanceledException) { return (null, "AI 接口超时"); }
        catch (Exception ex) { return (null, "AI 调用失败：" + ex.Message); }
    }

    static async Task<(string?, string?)> ChatOpenAi(string baseUrl, LlmRequest r, List<LlmMessage> messages, double temp, int maxTokens)
    {
        var url = baseUrl.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase) ? baseUrl : baseUrl + "/chat/completions";
        async Task<(string?, string?, int)> Call(bool json)
        {
            var body = new Dictionary<string, object?>
            {
                ["model"] = r.Model,
                ["messages"] = messages.Select(m => new Dictionary<string, string> { ["role"] = m.Role, ["content"] = m.Content }).ToList(),
                ["temperature"] = temp,
                ["max_tokens"] = maxTokens,
            };
            if (json) body["response_format"] = new Dictionary<string, string> { ["type"] = "json_object" };
            using var req = new HttpRequestMessage(HttpMethod.Post, url);
            req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", r.ApiKey);
            req.Content = new StringContent(JsonSerializer.Serialize(body, ConfigStore.JsonOpts), System.Text.Encoding.UTF8, "application/json");
            using var resp = await Http.SendAsync(req);
            var text = await resp.Content.ReadAsStringAsync();
            if (!resp.IsSuccessStatusCode) return (null, Truncate(text, 400), (int)resp.StatusCode);
            try
            {
                using var doc = JsonDocument.Parse(text);
                var root = doc.RootElement;
                if (root.TryGetProperty("choices", out var choices) && choices.GetArrayLength() > 0)
                {
                    var msg = choices[0].GetProperty("message");
                    if (msg.TryGetProperty("content", out var content))
                    {
                        if (content.ValueKind == JsonValueKind.String) return (content.GetString(), null, 200);
                        if (content.ValueKind == JsonValueKind.Array)
                        {
                            var sb = new System.Text.StringBuilder();
                            foreach (var part in content.EnumerateArray())
                                if (part.TryGetProperty("text", out var pt)) sb.Append(pt.GetString());
                            return (sb.ToString(), null, 200);
                        }
                    }
                }
                return (null, "响应格式无法解析：" + Truncate(text, 300), 502);
            }
            catch (Exception ex) { return (null, "响应解析失败：" + ex.Message, 502); }
        }
        var first = await Call(r.JsonMode);
        if (first.Item1 != null || !r.JsonMode || first.Item3 != 400) return (first.Item1, first.Item2);
        var second = await Call(false);
        return (second.Item1, second.Item2);
    }

    static async Task<(string?, string?)> ChatAnthropic(string baseUrl, LlmRequest r, List<LlmMessage> messages, double temp, int maxTokens)
    {
        var url = baseUrl.EndsWith("/messages", StringComparison.OrdinalIgnoreCase) ? baseUrl
            : (baseUrl.EndsWith("/v1") ? baseUrl + "/messages" : baseUrl + "/v1/messages");
        var sys = string.Join("\n\n", messages.Where(m => m.Role == "system").Select(m => m.Content));
        var chat = messages.Where(m => m.Role != "system").Select(m => new Dictionary<string, string> { ["role"] = m.Role == "assistant" ? "assistant" : "user", ["content"] = m.Content }).ToList();
        var body = new Dictionary<string, object?> { ["model"] = r.Model, ["max_tokens"] = maxTokens, ["temperature"] = temp, ["messages"] = chat };
        if (!string.IsNullOrWhiteSpace(sys)) body["system"] = sys;
        using var req = new HttpRequestMessage(HttpMethod.Post, url);
        req.Headers.Add("x-api-key", r.ApiKey);
        req.Headers.Add("anthropic-version", "2023-06-01");
        req.Content = new StringContent(JsonSerializer.Serialize(body, ConfigStore.JsonOpts), System.Text.Encoding.UTF8, "application/json");
        using var resp = await Http.SendAsync(req);
        var text = await resp.Content.ReadAsStringAsync();
        if (!resp.IsSuccessStatusCode) return (null, Truncate(text, 400));
        try
        {
            using var doc = JsonDocument.Parse(text);
            var sb = new System.Text.StringBuilder();
            if (doc.RootElement.TryGetProperty("content", out var arr))
                foreach (var part in arr.EnumerateArray())
                    if (part.TryGetProperty("text", out var t)) sb.Append(t.GetString());
            return (sb.ToString(), null);
        }
        catch (Exception ex) { return (null, "响应解析失败：" + ex.Message); }
    }

    static async Task<(string?, string?)> ChatGemini(string baseUrl, LlmRequest r, List<LlmMessage> messages, double temp, int maxTokens)
    {
        var url = baseUrl.EndsWith(":generateContent", StringComparison.OrdinalIgnoreCase)
            ? baseUrl + "?key=" + Uri.EscapeDataString(r.ApiKey)
            : baseUrl + "/models/" + Uri.EscapeDataString(r.Model) + ":generateContent?key=" + Uri.EscapeDataString(r.ApiKey);
        var sys = string.Join("\n\n", messages.Where(m => m.Role == "system").Select(m => m.Content));
        var contents = messages.Where(m => m.Role != "system").Select(m => new Dictionary<string, object?>
        {
            ["role"] = m.Role == "assistant" ? "model" : "user",
            ["parts"] = new[] { new Dictionary<string, string> { ["text"] = m.Content } },
        }).ToList();
        var gen = new Dictionary<string, object?> { ["temperature"] = temp, ["maxOutputTokens"] = maxTokens };
        if (r.JsonMode) gen["responseMimeType"] = "application/json";
        var body = new Dictionary<string, object?> { ["contents"] = contents, ["generationConfig"] = gen };
        if (!string.IsNullOrWhiteSpace(sys)) body["systemInstruction"] = new Dictionary<string, object> { ["parts"] = new[] { new Dictionary<string, string> { ["text"] = sys } } };
        using var req = new HttpRequestMessage(HttpMethod.Post, url);
        req.Content = new StringContent(JsonSerializer.Serialize(body, ConfigStore.JsonOpts), System.Text.Encoding.UTF8, "application/json");
        using var resp = await Http.SendAsync(req);
        var text = await resp.Content.ReadAsStringAsync();
        if (!resp.IsSuccessStatusCode) return (null, Truncate(text, 400));
        try
        {
            using var doc = JsonDocument.Parse(text);
            var sb = new System.Text.StringBuilder();
            if (doc.RootElement.TryGetProperty("candidates", out var cands) && cands.GetArrayLength() > 0)
                if (cands[0].TryGetProperty("content", out var c) && c.TryGetProperty("parts", out var parts))
                    foreach (var p in parts.EnumerateArray())
                        if (p.TryGetProperty("text", out var t)) sb.Append(t.GetString());
            return (sb.ToString(), null);
        }
        catch (Exception ex) { return (null, "响应解析失败：" + ex.Message); }
    }

    static string Truncate(string s, int n) => s.Length <= n ? s : s[..n];

    public static string ExtractJson(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var t = text.Trim();
        if (t.StartsWith("```"))
        {
            var firstNl = t.IndexOf('\n');
            if (firstNl >= 0) t = t[(firstNl + 1)..];
            if (t.EndsWith("```")) t = t[..^3];
            t = t.Trim();
        }
        var a = t.IndexOf('{');
        var b = t.LastIndexOf('}');
        if (a >= 0 && b > a) return t[a..(b + 1)];
        return t;
    }

    static readonly System.Text.RegularExpressions.Regex NumRx = new(@"-?\d[\d,]*\.?\d*\s*(?:万亿|万|亿|%|％)?", System.Text.RegularExpressions.RegexOptions.Compiled);

    static double? ParseToken(string raw)
    {
        var s = raw.Trim();
        double mult = 1;
        if (s.EndsWith("亿")) { mult = 1e8; s = s[..^1]; }
        else if (s.EndsWith("万")) { mult = 1e4; s = s[..^1]; }
        var pct = s.EndsWith("%") || s.EndsWith("％");
        if (pct) s = s[..^1];
        s = s.Replace(",", "").Trim();
        if (!double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)) return null;
        return v * mult;
    }

    static bool Matches(double v, List<double> data, bool pctToken)
    {
        foreach (var d in data)
        {
            var cands = pctToken ? new[] { d, d * 100 } : new[] { d };
            foreach (var c in cands)
            {
                if (Math.Abs(c - v) <= Math.Max(0.011, Math.Abs(c) * 0.012)) return true;
                if (Math.Abs(Math.Round(c) - v) < 1e-6) return true;
                if (Math.Abs(Math.Round(c, 1) - v) < 1e-6) return true;
                if (Math.Abs(Math.Round(c, 2) - v) < 1e-6) return true;
            }
        }
        return false;
    }

    // 从回答中抽取数字，返回未能与数据对应的原始数字片段
    public static List<string> UnverifiedNumbers(string answer, IEnumerable<object?> dataValues)
    {
        var data = new List<double>();
        foreach (var v in dataValues)
        {
            if (v == null) continue;
            if (v is double d) { if (!double.IsNaN(d) && !double.IsInfinity(d)) data.Add(d); }
            else if (v is float f) data.Add(f);
            else if (v is decimal m) data.Add((double)m);
            else if (v is int i) data.Add(i);
            else if (v is long l) data.Add(l);
            else if (v is string s)
            {
                foreach (System.Text.RegularExpressions.Match mm in NumRx.Matches(s))
                {
                    var pv = ParseToken(mm.Value);
                    if (pv.HasValue) data.Add(pv.Value);
                }
            }
        }
        var unverified = new List<string>();
        foreach (System.Text.RegularExpressions.Match mx in NumRx.Matches(answer ?? ""))
        {
            var raw = mx.Value.Trim();
            if (raw.Length == 0) continue;
            var v = ParseToken(raw);
            if (!v.HasValue) continue;
            var pct = raw.EndsWith("%") || raw.EndsWith("％");
            if (Matches(v.Value, data, pct)) continue;
            // 忽略常见的序号/年份类小数字（如 1、2、3、2024 年）
            if (!pct && v.Value >= 1 && v.Value <= 12 && raw.Length <= 2) continue;
            if (!unverified.Contains(raw)) unverified.Add(raw);
        }
        return unverified;
    }
}

// ---------------- 实例发现 ----------------

public sealed record Instance(string Name, int Port, string? Catalog, DateTime StartTime);

public static class Discovery
{
    static readonly Regex CatalogRx = new(@"^([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\.\d+\.db$", RegexOptions.Compiled);

    public static List<Instance> FindInstances()
    {
        var result = new List<Instance>();
        var wsRoot = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "Power BI Desktop", "AnalysisServicesWorkspaces");
        if (!Directory.Exists(wsRoot)) return result;

        var desktops = new List<(DateTime Start, string Title)>();
        foreach (var p in Process.GetProcessesByName("PBIDesktop"))
        {
            try { desktops.Add((p.StartTime, (p.MainWindowTitle ?? "").Trim())); } catch { }
        }

        foreach (var dir in Directory.GetDirectories(wsRoot, "AnalysisServicesWorkspace_*"))
        {
            try
            {
                var dataDir = System.IO.Path.Combine(dir, "Data");
                var portFile = System.IO.Path.Combine(dataDir, "msmdsrv.port.txt");
                if (!File.Exists(portFile)) continue;
                var raw = File.ReadAllText(portFile);
                var digits = new string(raw.Where(char.IsDigit).ToArray());
                if (!int.TryParse(digits, out var port) || port <= 0) continue;

                string? catalog = null;
                if (Directory.Exists(dataDir))
                {
                    foreach (var d in Directory.GetDirectories(dataDir, "*.db"))
                    {
                        var m = CatalogRx.Match(System.IO.Path.GetFileName(d));
                        if (m.Success) { catalog = m.Groups[1].Value; break; }
                    }
                    if (catalog == null)
                    {
                        foreach (var f in Directory.GetFiles(dataDir, "*.db.xml"))
                        {
                            var m = CatalogRx.Match(System.IO.Path.GetFileName(f)[..^4]);
                            if (m.Success) { catalog = m.Groups[1].Value; break; }
                        }
                    }
                }

                var created = Directory.GetCreationTime(dir);
                var name = "";
                var bestDelta = TimeSpan.MaxValue;
                foreach (var (start, title) in desktops)
                {
                    var delta = (start - created).Duration();
                    if (delta < bestDelta) { bestDelta = delta; name = title; }
                }
                if (string.IsNullOrEmpty(name) || bestDelta > TimeSpan.FromSeconds(90))
                    name = "PowerBI-" + port;

                result.Add(new Instance(name, port, catalog, created));
            }
            catch { }
        }
        return result.OrderBy(x => x.Port).ToList();
    }
}

// ---------------- 连接池与并发闸门 ----------------

public sealed record PoolKey(int Port, string[]? Roles, string? CustomData)
{
    public string ToConnectionString()
    {
        var cs = $"Data Source=localhost:{Port};Application Name=PbiGateway;Connect Timeout=15";
        if (Roles is { Length: > 0 }) cs += ";Roles=" + string.Join(",", Roles);
        if (!string.IsNullOrEmpty(CustomData)) cs += ";CustomData=" + CustomData;
        return cs;
    }
    public string Key => $"{Port}|{string.Join(",", Roles ?? Array.Empty<string>())}|{CustomData}";
}

public static class QueryEngine
{
    const int MaxPerKey = 8;
    public static int MaxConcurrency = 3;
    static readonly ConcurrentDictionary<int, SemaphoreSlim> Gates = new();
    static readonly ConcurrentDictionary<string, ConcurrentBag<AdomdConnection>> Pools = new();

    public static SemaphoreSlim Gate(int port) => Gates.GetOrAdd(port, _ => new SemaphoreSlim(MaxConcurrency, MaxConcurrency));

    public static AdomdConnection Rent(PoolKey key)
    {
        var bag = Pools.GetOrAdd(key.Key, _ => new ConcurrentBag<AdomdConnection>());
        while (bag.TryTake(out var c))
        {
            if (c.State == System.Data.ConnectionState.Open) return c;
            try { c.Dispose(); } catch { }
        }
        var conn = new AdomdConnection(key.ToConnectionString());
        conn.Open();
        return conn;
    }

    public static void Return(PoolKey key, AdomdConnection conn, bool healthy)
    {
        if (healthy && conn.State == System.Data.ConnectionState.Open)
        {
            var bag = Pools.GetOrAdd(key.Key, _ => new ConcurrentBag<AdomdConnection>());
            if (bag.Count < MaxPerKey) { bag.Add(conn); return; }
        }
        try { conn.Dispose(); } catch { }
    }

    public static object? Normalize(object? v)
    {
        if (v is null) return null;
        if (v is double d) return double.IsNaN(d) || double.IsInfinity(d) ? null : d;
        if (v is float f) return float.IsNaN(f) || float.IsInfinity(f) ? null : (double)f;
        if (v is decimal m) return (double)m;
        if (v is DateTime dt) return dt.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
        if (v is DateTimeOffset dto) return dto.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
        return v;
    }
}

// ---------------- Schema ----------------

public sealed record TableInfo(string Name, string Description, bool Hidden);
public sealed record ColumnInfo(string Table, string Name, string Type, bool Hidden);
public sealed record MeasureInfo(string Table, string Name, string DataType, string Expression, string Description, string DisplayFolder, string FormatString, bool Hidden);
public sealed record RelInfo(string Name, string FromTable, string FromColumn, string ToTable, string ToColumn, bool Active, string CrossFilter);
public sealed record SchemaInfo(List<TableInfo> Tables, List<ColumnInfo> Columns, List<MeasureInfo> Measures, List<RelInfo> Relationships);

public static class SchemaService
{
    static readonly TimeSpan Ttl = TimeSpan.FromSeconds(60);
    static readonly ConcurrentDictionary<string, (DateTime Exp, SchemaInfo Schema)> Cache = new();

    public static async Task<SchemaInfo> GetAsync(Instance inst, bool refresh)
    {
        var key = $"{inst.Port}|{inst.Catalog}";
        if (!refresh && Cache.TryGetValue(key, out var hit) && hit.Exp > DateTime.UtcNow) return hit.Schema;

        var gate = QueryEngine.Gate(inst.Port);
        await gate.WaitAsync();
        try
        {
            if (!refresh && Cache.TryGetValue(key, out hit) && hit.Exp > DateTime.UtcNow) return hit.Schema;
            var pk = new PoolKey(inst.Port, null, null);
            var schema = await Task.Run(() =>
            {
                var conn = QueryEngine.Rent(pk);
                var healthy = false;
                try
                {
                    var tables = Read(conn,
                        "EVALUATE SELECTCOLUMNS(INFO.VIEW.TABLES(), \"name\", [Name], \"description\", [Description], \"hidden\", [IsHidden])",
                        r => new TableInfo(Str(r, 0), Str(r, 1), Bool(r, 2)));
                    var cols = Read(conn,
                        "EVALUATE SELECTCOLUMNS(INFO.VIEW.COLUMNS(), \"table\", [Table], \"name\", [Name], \"type\", [DataType], \"hidden\", [IsHidden])",
                        r => new ColumnInfo(Str(r, 0), Str(r, 1), Str(r, 2), Bool(r, 3)));
                    var meas = Read(conn,
                        "EVALUATE SELECTCOLUMNS(INFO.VIEW.MEASURES(), \"table\", [Table], \"name\", [Name], \"dataType\", [DataType], \"expression\", [Expression], \"description\", [Description], \"displayFolder\", [DisplayFolder], \"formatString\", [FormatString], \"hidden\", [IsHidden])",
                        r => new MeasureInfo(Str(r, 0), Str(r, 1), Str(r, 2), Str(r, 3), Str(r, 4), Str(r, 5), Str(r, 6), Bool(r, 7)));
                    var rels = Read(conn,
                        "EVALUATE SELECTCOLUMNS(INFO.VIEW.RELATIONSHIPS(), \"name\", [Relationship], \"fromTable\", [FromTable], \"fromColumn\", [FromColumn], \"toTable\", [ToTable], \"toColumn\", [ToColumn], \"active\", [IsActive], \"crossFilter\", [CrossFilteringBehavior])",
                        r => new RelInfo(Str(r, 0), Str(r, 1), Str(r, 2), Str(r, 3), Str(r, 4), Bool(r, 5), Str(r, 6)));
                    healthy = true;
                    return new SchemaInfo(tables, cols, meas, rels);
                }
                finally
                {
                    QueryEngine.Return(pk, conn, healthy);
                }
            });
            Cache[key] = (DateTime.UtcNow.Add(Ttl), schema);
            return schema;
        }
        finally { gate.Release(); }
    }

    static List<T> Read<T>(AdomdConnection conn, string dax, Func<AdomdDataReader, T> map)
    {
        var list = new List<T>();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = dax;
        cmd.CommandTimeout = 30;
        using var rd = cmd.ExecuteReader();
        while (rd.Read()) list.Add(map(rd));
        return list;
    }

    static string Str(AdomdDataReader r, int i) => r.IsDBNull(i) ? "" : Convert.ToString(r.GetValue(i), CultureInfo.InvariantCulture) ?? "";
    static bool Bool(AdomdDataReader r, int i) => !r.IsDBNull(i) && Convert.ToBoolean(r.GetValue(i));
}
