using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ClaudeLimits;

public sealed record LimitRow(string Kind, string? Scope, int Percent, DateTimeOffset? ResetsAt, string Severity)
{
    public string Label => Kind switch
    {
        "session" => Strings.Get("Session"),
        "weekly_all" => Strings.Get("Weekly"),
        _ => Strings.F("WeeklyScoped", Scope ?? Strings.Get("Other")),
    };

    /// <summary>0 normal, 1 close to the limit, 2 at it: the server's severity or the percentage, whichever is worse.</summary>
    public int Level => Math.Max(Severity switch
    {
        "critical" or "exceeded" or "blocked" or "limited" => 2,
        "warning" or "high" or "elevated" => 1,
        _ => 0,
    }, Percent >= 95 ? 2 : Percent >= 80 ? 1 : 0);

    public string ShortLabel => Kind switch
    {
        "session" => Strings.Get("Short5h"),
        "weekly_all" => Strings.Get("ShortWeekly"),
        _ => Scope ?? Strings.Get("Other"),
    };
}

public sealed record UsageSnapshot(string? Plan, IReadOnlyList<LimitRow> Rows, DateTimeOffset FetchedAt);

public enum UsageError { None, NotSignedIn, SignInExpired, Network, RateLimited }

/// <summary>
/// Reads Claude Code's own sign-in (~/.claude/.credentials.json) and asks Anthropic for the
/// same usage numbers Claude shows. When the access token has expired it is refreshed the way
/// Claude Code does it and written back in place; Claude Code watches that file's mtime and
/// reloads it, so a running CLI keeps working.
/// </summary>
public sealed class UsageClient
{
    const string ClientId = "9d1c250a-e61b-44d9-88ed-5944d1962f5e";
    const string TokenUrl = "https://platform.claude.com/v1/oauth/token";
    const string UsageUrl = "https://api.anthropic.com/api/oauth/usage?skip_spend=1";
    static readonly string CredPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", ".credentials.json");

    readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(20) };
    static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>Set after a 429: when the server said to come back (or a default of five minutes).</summary>
    public DateTimeOffset RetryAt { get; private set; }

    public UsageClient() => _http.DefaultRequestHeaders.UserAgent.ParseAdd("claude-limits-tray/1.0");

    public async Task<(UsageSnapshot? Data, UsageError Error)> FetchAsync()
    {
        await Gate.WaitAsync();
        try
        {
            var cred = ReadCred();
            if (cred is null) return (null, UsageError.NotSignedIn);
            var (oauth, plan) = cred.Value;

            if (Expired(oauth))
            {
                var ok = await RefreshAsync();
                if (ok == UsageError.SignInExpired) return (null, ok);
                if (ok != UsageError.None) return (null, ok);
                cred = ReadCred();
                if (cred is null) return (null, UsageError.NotSignedIn);
                oauth = cred.Value.Oauth;
            }

            var res = await GetUsageAsync(oauth["accessToken"]!.GetValue<string>());
            if (res.StatusCode == HttpStatusCode.Unauthorized)
            {
                // Claude Code may hold a newer token than ours, or ours was revoked: refresh once.
                if (await RefreshAsync() != UsageError.None) return (null, UsageError.SignInExpired);
                oauth = ReadCred()!.Value.Oauth;
                res = await GetUsageAsync(oauth["accessToken"]!.GetValue<string>());
            }
            if (res.StatusCode == HttpStatusCode.TooManyRequests)
            {
                RetryAt = DateTimeOffset.Now + (res.Headers.RetryAfter?.Delta ?? TimeSpan.FromMinutes(5));
                return (null, UsageError.RateLimited);
            }
            if (!res.IsSuccessStatusCode) return (null, UsageError.Network);

            var body = JsonNode.Parse(await res.Content.ReadAsStringAsync())!;
            return (new UsageSnapshot(plan, ParseRows(body), DateTimeOffset.Now), UsageError.None);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException)
        {
            return (null, UsageError.Network);
        }
        finally { Gate.Release(); }
    }

    static bool Expired(JsonObject oauth)
    {
        var exp = oauth["expiresAt"]?.GetValue<long>() ?? 0;
        return DateTimeOffset.FromUnixTimeMilliseconds(exp) < DateTimeOffset.UtcNow.AddMinutes(2);
    }

    static (JsonObject Oauth, string? Plan)? ReadCred()
    {
        if (!File.Exists(CredPath)) return null;
        try
        {
            var root = JsonNode.Parse(File.ReadAllText(CredPath)) as JsonObject;
            if (root?["claudeAiOauth"] is not JsonObject o || o["accessToken"] is null) return null;
            return (o, o["subscriptionType"]?.GetValue<string>());
        }
        catch (JsonException) { return null; }
    }

    Task<HttpResponseMessage> GetUsageAsync(string token)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, UsageUrl);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Add("anthropic-beta", "oauth-2025-04-20");
        return _http.SendAsync(req);
    }

    async Task<UsageError> RefreshAsync()
    {
        // Re-read right before refreshing: another Claude Code process may have just done it.
        var text = File.ReadAllText(CredPath);
        var root = (JsonObject)JsonNode.Parse(text)!;
        var o = (JsonObject)root["claudeAiOauth"]!;
        if (!Expired(o) && File.GetLastWriteTimeUtc(CredPath) > DateTime.UtcNow.AddMinutes(-1)) return UsageError.None;

        var scopes = o["scopes"] is JsonArray a ? string.Join(' ', a.Select(s => s!.GetValue<string>())) : "user:inference user:profile";
        var payload = new JsonObject
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = o["refreshToken"]?.GetValue<string>(),
            ["client_id"] = ClientId,
            ["scope"] = scopes,
        };
        using var res = await _http.PostAsync(TokenUrl,
            new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json"));
        if (res.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized) return UsageError.SignInExpired;
        if (!res.IsSuccessStatusCode) return UsageError.Network;

        var t = JsonNode.Parse(await res.Content.ReadAsStringAsync())!;
        o["accessToken"] = t["access_token"]!.GetValue<string>();
        if (t["refresh_token"] is JsonNode rt) o["refreshToken"] = rt.GetValue<string>();
        o["expiresAt"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + t["expires_in"]!.GetValue<long>() * 1000;

        var tmp = CredPath + ".claude-limits.tmp";
        File.WriteAllText(tmp, root.ToJsonString());
        File.Move(tmp, CredPath, overwrite: true);
        return UsageError.None;
    }

    static List<LimitRow> ParseRows(JsonNode body)
    {
        var rows = new List<LimitRow>();
        if (body["limits"] is JsonArray limits)
        {
            foreach (var l in limits.OfType<JsonObject>())
            {
                var kind = l["kind"]?.GetValue<string>() ?? "";
                var scope = l["scope"]?["model"]?["display_name"]?.GetValue<string>()
                            ?? l["scope"]?["surface"]?.ToString();
                rows.Add(new LimitRow(kind, scope,
                    (int)Math.Round(l["percent"]?.GetValue<double>() ?? 0),
                    ParseTime(l["resets_at"]),
                    l["severity"]?.GetValue<string>() ?? "normal"));
            }
        }
        if (rows.Count == 0)
        {
            // Older answer shape without the `limits` list.
            void Add(string key, string kind)
            {
                if (body[key] is JsonObject w)
                    rows.Add(new LimitRow(kind, null, (int)Math.Round(w["utilization"]?.GetValue<double>() ?? 0),
                        ParseTime(w["resets_at"]), "normal"));
            }
            Add("five_hour", "session");
            Add("seven_day", "weekly_all");
        }
        return rows;
    }

    static DateTimeOffset? ParseTime(JsonNode? n) =>
        n is JsonValue v && v.TryGetValue<string>(out var s) && DateTimeOffset.TryParse(s, out var d) ? d : null;
}
