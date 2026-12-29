using System.Net;
using System.Text;
using System.Drawing.Drawing2D;
using System.Security.Cryptography;
using System.Text.Json;

namespace RbxManager;

public class Account
{
    public string Username { get; set; } = "";
    public string Description { get; set; } = "";
    public string Cookie { get; set; } = "";
    public long UserId { get; set; }
    public string Tags { get; set; } = "";
    public bool Pinned { get; set; }
    public DateTime? LastUsed { get; set; }

    // Runtime-only state (public fields, so the serializer does not write them)
    public long Robux = -1;
    public string Status = "—";
    public int Pid;
    public bool WantRunning;
    public string Tracker;               // browserTrackerId of the last launch, used to find the client process
    public string CurrentGame = "";      // the game the account is in right now (from its Roblox status)
    public string CurrentPlace = "";     // Place ID of that game, when known
    public string LaunchPlace = "";      // Place ID of the last launch from this app
    public int OutOfGame;
    public int Hung;
    public bool Valid = true;
}

public class Settings
{
    public int W { get; set; } = 900;
    public int H { get; set; } = 540;
    public int X { get; set; } = -1;
    public int Y { get; set; } = -1;
    public bool Max { get; set; }
    public string Place { get; set; } = "";
    public string Job { get; set; } = "";
    public int Delay { get; set; } = 5;
    public bool LowPriority { get; set; }
    public int MaxCores { get; set; }
    public bool PreventDup { get; set; } = true;
    public bool FpsUnlock { get; set; }
    public int FpsValue { get; set; } = 240;
    public bool WatchHung { get; set; }
    public bool WatchDisc { get; set; }
    public List<RecentGame> Recent { get; set; } = new();
    public Dictionary<string, int> ThemeColors { get; set; } = new();
    public string WebhookSecret { get; set; } = "";
    public bool NotifyLaunch { get; set; }
    public bool NotifyProblem { get; set; } = true;
    public bool NotifyCookie { get; set; } = true;
    public bool Compact { get; set; }
    public int ServerMode { get; set; }   // 0 = Roblox picks the server, 1 = one shared server, 2 = a random server per account

    // The webhook URL works like a password, so it is stored encrypted (DPAPI, tied to the Windows user)
    public string GetWebhook()
    {
        try
        {
            if (string.IsNullOrEmpty(WebhookSecret)) return "";
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(WebhookSecret), null, DataProtectionScope.CurrentUser));
        }
        catch { return ""; }
    }

    public void SetWebhook(string url)
    {
        WebhookSecret = string.IsNullOrEmpty(url) ? "" :
            Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(url), null, DataProtectionScope.CurrentUser));
    }
    public List<Fav> Favorites { get; set; } = new();

    static string P => Path.Combine(Paths.Dir, "settings.json");
    public static Settings Load() { try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(P)) ?? new(); } catch { return new(); } }
    public void Save() { try { Directory.CreateDirectory(Paths.Dir); File.WriteAllText(P, JsonSerializer.Serialize(this)); } catch { } }
}

static class Paths
{
    public static readonly string Dir = ResolveDir();

    // RbxManager data folder; if a folder from an older version (AccountManager) exists, it is moved over so no accounts are lost
    static string ResolveDir()
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var dir = Path.Combine(root, "RbxManager");
        var old = Path.Combine(root, "AccountManager");
        try { if (!Directory.Exists(dir) && Directory.Exists(old)) Directory.Move(old, dir); }
        catch { if (!Directory.Exists(dir) && Directory.Exists(old)) return old; }
        return dir;
    }
}

// Storage: DPAPI (tied to the Windows user) plus a legacy password layer that is only read, never written (AES-GCM, PBKDF2)
static class Store
{
    static readonly string FilePath = Path.Combine(Paths.Dir, "accounts.dat");

    // Only for files created by older versions with a password: it is asked once and then removed
    public static bool NeedsPassword()
    {
        try
        {
            if (!File.Exists(FilePath)) return false;
            var p = ProtectedData.Unprotect(File.ReadAllBytes(FilePath), null, DataProtectionScope.CurrentUser);
            return p.Length > 0 && p[0] == 1;
        }
        catch { return false; }
    }

    // Throws CryptographicException on a wrong password or an unreadable file
    public static List<Account> Load(string pw)
    {
        if (!File.Exists(FilePath)) return new();
        var p = ProtectedData.Unprotect(File.ReadAllBytes(FilePath), null, DataProtectionScope.CurrentUser);
        byte[] json;
        if (p[0] == 0) json = p[1..];
        else
        {
            var salt = p[1..17]; var nonce = p[17..29]; var tag = p[29..45]; var cipher = p[45..];
            var key = Rfc2898DeriveBytes.Pbkdf2(pw ?? "", salt, 100000, HashAlgorithmName.SHA256, 32);
            json = new byte[cipher.Length];
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(nonce, cipher, tag, json);
        }
        return JsonSerializer.Deserialize<List<Account>>(json) ?? new();
    }

    public static void Save(List<Account> list)
    {
        Directory.CreateDirectory(Paths.Dir);
        var plain = JsonSerializer.SerializeToUtf8Bytes(list);
        var payload = new byte[] { 0 }.Concat(plain).ToArray();
        var tmp = FilePath + ".tmp";
        File.WriteAllBytes(tmp, ProtectedData.Protect(payload, null, DataProtectionScope.CurrentUser));
        File.Move(tmp, FilePath, true);
    }
}

public class Pres { public int Type; public long PlaceId; public string GameId; public string Location; }

static class Roblox
{
    static readonly HttpClient Http = new(new HttpClientHandler { UseCookies = false });

    static async Task<(HttpResponseMessage res, string body)> Send(HttpMethod m, string url, string cookie, string json = null, string referer = null)
    {
        string csrf = null;
        for (int attempt = 0; ; attempt++)
        {
            var r = new HttpRequestMessage(m, url);
            if (cookie != null) r.Headers.Add("Cookie", ".ROBLOSECURITY=" + cookie);
            r.Headers.Add("User-Agent", "Mozilla/5.0");
            if (referer != null) r.Headers.Add("Referer", referer);
            if (csrf != null) r.Headers.Add("X-CSRF-TOKEN", csrf);
            if (json != null) r.Content = new StringContent(json, Encoding.UTF8, "application/json");
            var res = await Http.SendAsync(r);
            if (res.StatusCode == HttpStatusCode.Forbidden && attempt == 0 && res.Headers.TryGetValues("x-csrf-token", out var v))
            {
                csrf = v.First();
                continue;
            }
            return (res, await res.Content.ReadAsStringAsync());
        }
    }

    public static async Task<(string name, long id)?> Info(string cookie)
    {
        var (res, body) = await Send(HttpMethod.Get, "https://users.roblox.com/v1/users/authenticated", cookie);
        if (res.StatusCode == HttpStatusCode.Unauthorized) return null;
        if (!res.IsSuccessStatusCode) throw new HttpRequestException("Roblox returned " + (int)res.StatusCode);
        using var d = JsonDocument.Parse(body);
        return (d.RootElement.GetProperty("name").GetString(), d.RootElement.GetProperty("id").GetInt64());
    }

    public static async Task<long> Robux(string cookie, long id)
    {
        try
        {
            var (res, body) = await Send(HttpMethod.Get, $"https://economy.roblox.com/v1/users/{id}/currency", cookie);
            if (!res.IsSuccessStatusCode) return -1;
            using var d = JsonDocument.Parse(body);
            return d.RootElement.GetProperty("robux").GetInt64();
        }
        catch { return -1; }
    }

    public static async Task<Dictionary<long, Pres>> Presence(string cookie, List<long> ids)
    {
        try
        {
            var json = JsonSerializer.Serialize(new { userIds = ids });
            var (res, body) = await Send(HttpMethod.Post, "https://presence.roblox.com/v1/presence/users", cookie, json);
            if (!res.IsSuccessStatusCode) return null;
            var dict = new Dictionary<long, Pres>();
            using var d = JsonDocument.Parse(body);
            foreach (var e in d.RootElement.GetProperty("userPresences").EnumerateArray())
            {
                long place = 0;
                if (e.TryGetProperty("placeId", out var pe) && pe.ValueKind == JsonValueKind.Number) place = pe.GetInt64();
                else if (e.TryGetProperty("rootPlaceId", out var re) && re.ValueKind == JsonValueKind.Number) place = re.GetInt64();
                string game = e.TryGetProperty("gameId", out var ge) && ge.ValueKind == JsonValueKind.String ? ge.GetString() : null;
                string loc = e.TryGetProperty("lastLocation", out var le) && le.ValueKind == JsonValueKind.String ? le.GetString() : null;
                dict[e.GetProperty("userId").GetInt64()] = new Pres { Type = e.GetProperty("userPresenceType").GetInt32(), PlaceId = place, GameId = game, Location = loc };
            }
            return dict;
        }
        catch { return null; }
    }

    // Statuses in batches of 50 users. null if no batch succeeded
    public static async Task<Dictionary<long, Pres>> PresenceAll(string cookie, List<long> ids)
    {
        var all = new Dictionary<long, Pres>(); bool any = false;
        for (int i = 0; i < ids.Count; i += 50)
        {
            var part = await Presence(cookie, ids.Skip(i).Take(50).ToList());
            if (part == null) continue;
            any = true;
            foreach (var kv in part) all[kv.Key] = kv.Value;
        }
        return any || ids.Count == 0 ? all : null;
    }

    // Friends of an account (null on error, for example when the cookie has expired)
    public static async Task<List<FriendInfo>> Friends(string cookie, long userId)
    {
        try
        {
            var (res, body) = await Send(HttpMethod.Get, $"https://friends.roblox.com/v1/users/{userId}/friends", cookie);
            if (!res.IsSuccessStatusCode) return null;
            using var d = JsonDocument.Parse(body);
            var list = new List<FriendInfo>();
            foreach (var e in d.RootElement.GetProperty("data").EnumerateArray())
            {
                if (e.TryGetProperty("isDeleted", out var del) && del.ValueKind == JsonValueKind.True) continue;
                var f = new FriendInfo { Id = e.GetProperty("id").GetInt64() };
                if (e.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String) f.Name = n.GetString();
                if (e.TryGetProperty("displayName", out var dn) && dn.ValueKind == JsonValueKind.String) f.Display = dn.GetString();
                list.Add(f);
            }

            // The friends endpoint can return only ids, so usernames and display names are looked up separately
            var need = list.Where(f => string.IsNullOrEmpty(f.Name) || string.IsNullOrEmpty(f.Display)).Select(f => f.Id).ToList();
            var byId = list.GroupBy(f => f.Id).ToDictionary(g => g.Key, g => g.First());
            for (int i = 0; i < need.Count; i += 100)
            {
                try
                {
                    var json = JsonSerializer.Serialize(new { userIds = need.Skip(i).Take(100).ToList(), excludeBannedUsers = false });
                    var (r2, b2) = await Send(HttpMethod.Post, "https://users.roblox.com/v1/users", cookie, json);
                    if (!r2.IsSuccessStatusCode) continue;
                    using var d2 = JsonDocument.Parse(b2);
                    foreach (var u in d2.RootElement.GetProperty("data").EnumerateArray())
                    {
                        if (!byId.TryGetValue(u.GetProperty("id").GetInt64(), out var fr)) continue;
                        if (u.TryGetProperty("name", out var un) && un.ValueKind == JsonValueKind.String) fr.Name = un.GetString();
                        if (u.TryGetProperty("displayName", out var ud) && ud.ValueKind == JsonValueKind.String) fr.Display = ud.GetString();
                    }
                }
                catch { }
            }
            foreach (var f in list)
                if (string.IsNullOrEmpty(f.Name)) f.Name = string.IsNullOrEmpty(f.Display) ? f.Id.ToString() : f.Display;
            return list;
        }
        catch { return null; }
    }

    public static async Task<Dictionary<long, Image>> Headshots(List<long> ids)
    {
        var result = new Dictionary<long, Image>();
        for (int i = 0; i < ids.Count; i += 100)
        {
            try
            {
                var chunk = string.Join(",", ids.Skip(i).Take(100));
                var (res, body) = await Send(HttpMethod.Get, $"https://thumbnails.roblox.com/v1/users/avatar-headshot?userIds={chunk}&size=48x48&format=Png&isCircular=false", null);
                if (!res.IsSuccessStatusCode) continue;
                using var d = JsonDocument.Parse(body);
                foreach (var e in d.RootElement.GetProperty("data").EnumerateArray())
                {
                    if (e.TryGetProperty("imageUrl", out var u) && u.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(u.GetString()))
                    {
                        var bytes = await Http.GetByteArrayAsync(u.GetString());
                        using var ms = new MemoryStream(bytes);
                        using var img = Image.FromStream(ms);
                        result[e.GetProperty("targetId").GetInt64()] = new Bitmap(img);
                    }
                }
            }
            catch { }
        }
        return result;
    }

    public static async Task<long> UserIdByName(string name)
    {
        var json = JsonSerializer.Serialize(new { usernames = new[] { name }, excludeBannedUsers = true });
        var (res, body) = await Send(HttpMethod.Post, "https://users.roblox.com/v1/usernames/users", null, json);
        if (!res.IsSuccessStatusCode) return 0;
        using var d = JsonDocument.Parse(body);
        var arr = d.RootElement.GetProperty("data");
        return arr.GetArrayLength() > 0 ? arr[0].GetProperty("id").GetInt64() : 0;
    }

    // Public servers of a game (no sign-in needed). smallFirst: fewest players first
    public static string LastServersError = "";

    // cookie is optional but recommended: signed-in requests are far less likely to be refused or rate limited
    public static async Task<List<Srv>> Servers(string placeId, bool smallFirst, int pages = 1, bool excludeFull = true, string cookie = null)
    {
        LastServersError = "";
        try
        {
            var order = smallFirst ? "Asc" : "Desc";
            var full = excludeFull ? "true" : "false";
            var list = new List<Srv>();
            string cursor = null;
            for (int pg = 0; pg < pages; pg++)
            {
                var url = $"https://games.roblox.com/v1/games/{placeId}/servers/Public?sortOrder={order}&excludeFullGames={full}&limit=100";
                if (cursor != null) url += "&cursor=" + Uri.EscapeDataString(cursor);

                HttpResponseMessage res = null; string body = null;
                for (int attempt = 0; attempt < 4; attempt++)
                {
                    (res, body) = await Send(HttpMethod.Get, url, cookie);
                    int code = (int)res.StatusCode;
                    if (code != 429 && code < 500) break;      // rate limited or server error: wait and try again
                    await Task.Delay(1500 * (attempt + 1));
                }
                if (!res.IsSuccessStatusCode)
                {
                    LastServersError = "HTTP " + (int)res.StatusCode + ((int)res.StatusCode == 429 ? ", Roblox is rate limiting requests, try again in a minute" : "");
                    if (list.Count == 0) return null;
                    break;
                }
                using var d = JsonDocument.Parse(body);
                foreach (var e in d.RootElement.GetProperty("data").EnumerateArray())
                {
                    var sv = new Srv { Id = e.GetProperty("id").GetString(), Playing = e.GetProperty("playing").GetInt32(), Max = e.GetProperty("maxPlayers").GetInt32() };
                    if (e.TryGetProperty("ping", out var pn) && pn.ValueKind == JsonValueKind.Number) sv.Ping = (int)pn.GetDouble();
                    if (e.TryGetProperty("fps", out var fp) && fp.ValueKind == JsonValueKind.Number) sv.Fps = fp.GetDouble();
                    list.Add(sv);
                }
                if (d.RootElement.TryGetProperty("nextPageCursor", out var nc) && nc.ValueKind == JsonValueKind.String) cursor = nc.GetString();
                else break;
                if (pg + 1 < pages) await Task.Delay(300);
            }
            return list;
        }
        catch (Exception ex) { LastServersError = ex.Message; return null; }
    }

    static void CollectUniverseIds(JsonElement e, List<long> ids)
    {
        if (e.ValueKind == JsonValueKind.Object)
        {
            if (e.TryGetProperty("universeId", out var u) && u.ValueKind == JsonValueKind.Number) ids.Add(u.GetInt64());
            foreach (var p in e.EnumerateObject()) CollectUniverseIds(p.Value, ids);
        }
        else if (e.ValueKind == JsonValueKind.Array)
        {
            foreach (var x in e.EnumerateArray()) CollectUniverseIds(x, ids);
        }
    }

    // Game search by keyword: omni-search returns universe ids, then the games are requested in a batch
    public static async Task<List<GameInfo>> SearchGames(string keyword)
    {
        try
        {
            var url = $"https://apis.roblox.com/search-api/omni-search?searchQuery={Uri.EscapeDataString(keyword)}&pageType=all&sessionId={Guid.NewGuid()}";
            var (res, body) = await Send(HttpMethod.Get, url, null);
            if (!res.IsSuccessStatusCode) return null;
            var ids = new List<long>();
            using (var d = JsonDocument.Parse(body)) CollectUniverseIds(d.RootElement, ids);
            ids = ids.Distinct().Take(40).ToList();
            if (ids.Count == 0) return new List<GameInfo>();
            var joined = string.Join(",", ids);

            var (r2, b2) = await Send(HttpMethod.Get, $"https://games.roblox.com/v1/games?universeIds={joined}", null);
            if (!r2.IsSuccessStatusCode) return null;
            var list = new List<GameInfo>();
            using (var d2 = JsonDocument.Parse(b2))
            {
                foreach (var e in d2.RootElement.GetProperty("data").EnumerateArray())
                {
                    if (!e.TryGetProperty("rootPlaceId", out var rp) || rp.ValueKind != JsonValueKind.Number) continue;
                    var g = new GameInfo { UniverseId = e.GetProperty("id").GetInt64(), PlaceId = rp.GetInt64().ToString(), Name = e.GetProperty("name").GetString() };
                    if (e.TryGetProperty("playing", out var pl) && pl.ValueKind == JsonValueKind.Number) g.Playing = pl.GetInt64();
                    list.Add(g);
                }
            }
            var pos = new Dictionary<long, int>();
            for (int i = 0; i < ids.Count; i++) pos[ids[i]] = i;
            return list.OrderBy(g => pos.TryGetValue(g.UniverseId, out var i) ? i : 999).ToList();
        }
        catch { return null; }
    }

    // Place names by Place ID (needs a valid cookie)
    public static async Task<Dictionary<string, string>> PlaceNames(string cookie, List<string> ids)
    {
        var dict = new Dictionary<string, string>();
        try
        {
            var q = string.Join("&", ids.Select(i => "placeIds=" + i));
            var (res, body) = await Send(HttpMethod.Get, "https://games.roblox.com/v1/games/multiget-place-details?" + q, cookie);
            if (!res.IsSuccessStatusCode) return dict;
            using var d = JsonDocument.Parse(body);
            foreach (var e in d.RootElement.EnumerateArray())
                dict[e.GetProperty("placeId").GetInt64().ToString()] = e.GetProperty("name").GetString();
        }
        catch { }
        return dict;
    }

    // IP address of a game server: sends a join request (a slot is held briefly, the game is not launched)
    public static async Task<string> ServerAddress(string cookie, string placeId, string jobId)
    {
        try
        {
            for (int i = 0; i < 6; i++)
            {
                var json = JsonSerializer.Serialize(new { placeId = long.Parse(placeId), isTeleport = false, gameId = jobId, gameJoinAttemptId = Guid.NewGuid().ToString() });
                var (res, body) = await Send(HttpMethod.Post, "https://gamejoin.roblox.com/v1/join-game-instance", cookie, json);
                if ((int)res.StatusCode == 429) { await Task.Delay(2500); continue; } // rate limited: wait and try again
                if (!res.IsSuccessStatusCode) return null;
                using var d = JsonDocument.Parse(body);
                if (d.RootElement.TryGetProperty("joinScript", out var js) && js.ValueKind == JsonValueKind.Object)
                {
                    if (js.TryGetProperty("UdmuxEndpoints", out var ue) && ue.ValueKind == JsonValueKind.Array && ue.GetArrayLength() > 0
                        && ue[0].TryGetProperty("Address", out var ad) && ad.ValueKind == JsonValueKind.String) return ad.GetString();
                    if (js.TryGetProperty("MachineAddress", out var ma) && ma.ValueKind == JsonValueKind.String) return ma.GetString();
                }
                await Task.Delay(800);
            }
        }
        catch { }
        return null;
    }

    // Country and city by IP (third-party service ip-api.com, only the game server IP is sent to it)
    // Servers of one datacenter share an address range, so the result is cached per /24 subnet (far fewer requests to the service)
    static readonly Dictionary<string, string> GeoCache = new();

    public static async Task<string> Geo(string ip)
    {
        var parts = ip.Split('.');
        var key = parts.Length == 4 ? string.Join('.', parts.Take(3)) : ip;
        lock (GeoCache) if (GeoCache.TryGetValue(key, out var hit)) return hit;
        try
        {
            var r = await Http.GetStringAsync($"http://ip-api.com/json/{ip}?fields=status,country,city");
            using var d = JsonDocument.Parse(r);
            if (d.RootElement.GetProperty("status").GetString() != "success") return null;
            var city = d.RootElement.TryGetProperty("city", out var c) ? c.GetString() : "";
            var country = d.RootElement.TryGetProperty("country", out var k) ? k.GetString() : "";
            var res = string.IsNullOrEmpty(city) ? country : city + ", " + country;
            lock (GeoCache) GeoCache[key] = res;
            return res;
        }
        catch { return null; }
    }

    // Invite link like roblox.com/share?code=...&type=Server -> (placeId, linkCode)
    public static async Task<(string place, string code)?> ResolveShare(string cookie, string linkId)
    {
        var json = JsonSerializer.Serialize(new { linkId, linkType = "Server" });
        var (res, body) = await Send(HttpMethod.Post, "https://apis.roblox.com/sharelinks/v1/resolve-link", cookie, json);
        if (!res.IsSuccessStatusCode) return null;
        using var d = JsonDocument.Parse(body);
        if (!d.RootElement.TryGetProperty("privateServerInviteData", out var p)) return null;
        return (p.GetProperty("placeId").GetInt64().ToString(), p.GetProperty("linkCode").GetString());
    }

    public static async Task<bool> Launch(string cookie, string placeId, string jobId, string linkCode = null, long tracker = 0)
    {
        var (res, _) = await Send(HttpMethod.Post, "https://auth.roblox.com/v1/authentication-ticket", cookie, "{}", "https://www.roblox.com/games/" + placeId);
        if (!res.Headers.TryGetValues("rbx-authentication-ticket", out var t)) return false;
        var ticket = t.First();

        if (tracker == 0) tracker = Random.Shared.NextInt64(100000000000, 175000000000);
        string launcher;
        if (!string.IsNullOrEmpty(linkCode))
            launcher = $"https://assetgame.roblox.com/game/PlaceLauncher.ashx?request=RequestPrivateGame&browserTrackerId={tracker}&placeId={placeId}&linkCode={linkCode}&isPlayTogetherGame=false";
        else if (string.IsNullOrWhiteSpace(jobId))
            launcher = $"https://assetgame.roblox.com/game/PlaceLauncher.ashx?request=RequestGame&browserTrackerId={tracker}&placeId={placeId}&isPlayTogetherGame=false";
        else
            launcher = $"https://assetgame.roblox.com/game/PlaceLauncher.ashx?request=RequestGameJob&browserTrackerId={tracker}&placeId={placeId}&gameId={jobId}&isPlayTogetherGame=false";
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var uri = $"roblox-player:1+launchmode:play+gameinfo:{ticket}+launchtime:{now}" +
                  $"+placelauncherurl:{WebUtility.UrlEncode(launcher)}+browsertrackerid:{tracker}" +
                  "+robloxLocale:en_us+gameLocale:en_us+channel:+LaunchExp:InApp";
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri) { UseShellExecute = true });
        return true;
    }
}

static class Theme
{
    public static Color Bg = Color.FromArgb(45, 45, 48), Panel = Color.FromArgb(37, 37, 38),
        Ctl = Color.FromArgb(63, 63, 70), Border = Color.FromArgb(85, 85, 96), Sel = Color.FromArgb(14, 99, 156),
        Header = Color.FromArgb(51, 51, 55), Muted = Color.FromArgb(154, 154, 165), TitleBar = Color.FromArgb(30, 31, 34),
        Accent = Color.FromArgb(0, 122, 204), Text = Color.FromArgb(255, 255, 255);

    public static readonly string[] Keys = { "Bg", "Panel", "Ctl", "Border", "Sel", "Header", "Muted", "TitleBar", "Accent", "Text" };

    public static Dictionary<string, Color> Snapshot() => new()
    {
        ["Bg"] = Bg, ["Panel"] = Panel, ["Ctl"] = Ctl, ["Border"] = Border, ["Sel"] = Sel,
        ["Header"] = Header, ["Muted"] = Muted, ["TitleBar"] = TitleBar, ["Accent"] = Accent, ["Text"] = Text
    };

    public static void Set(Dictionary<string, Color> c)
    {
        if (c.TryGetValue("Bg", out var v)) Bg = v;
        if (c.TryGetValue("Panel", out v)) Panel = v;
        if (c.TryGetValue("Ctl", out v)) Ctl = v;
        if (c.TryGetValue("Border", out v)) Border = v;
        if (c.TryGetValue("Sel", out v)) Sel = v;
        if (c.TryGetValue("Header", out v)) Header = v;
        if (c.TryGetValue("Muted", out v)) Muted = v;
        if (c.TryGetValue("TitleBar", out v)) TitleBar = v;
        if (c.TryGetValue("Accent", out v)) Accent = v;
        if (c.TryGetValue("Text", out v)) Text = v;
    }

    public static void Load(Dictionary<string, int> saved)
    {
        if (saved == null || saved.Count == 0) return;
        var cur = Snapshot();
        foreach (var kv in saved) if (cur.ContainsKey(kv.Key)) cur[kv.Key] = Color.FromArgb(kv.Value);
        Set(cur);
    }

    public static readonly Icon AppIcon = LoadIcon();

    static Icon LoadIcon()
    {
        try
        {
            using var s = typeof(Theme).Assembly.GetManifestResourceStream("app.ico");
            if (s != null) return new Icon(s);
        }
        catch { }
        return MakeIcon();
    }

    static Icon MakeIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            using var b = new SolidBrush(Sel);
            g.FillRectangle(b, 1, 1, 30, 30);
            using var f = new Font("Segoe UI", 16f, FontStyle.Bold, GraphicsUnit.Pixel);
            var sz = g.MeasureString("A", f);
            g.DrawString("A", f, Brushes.White, (32 - sz.Width) / 2, (32 - sz.Height) / 2);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }
}

class DarkColors : ProfessionalColorTable
{
    public override Color MenuItemSelected => Theme.Ctl;
    public override Color MenuItemSelectedGradientBegin => Theme.Ctl;
    public override Color MenuItemSelectedGradientEnd => Theme.Ctl;
    public override Color MenuItemBorder => Theme.Border;
    public override Color MenuItemPressedGradientBegin => Theme.Ctl;
    public override Color MenuItemPressedGradientMiddle => Theme.Ctl;
    public override Color MenuItemPressedGradientEnd => Theme.Ctl;
    public override Color ButtonSelectedHighlight => Theme.Ctl;
    public override Color ButtonSelectedGradientBegin => Theme.Ctl;
    public override Color ButtonSelectedGradientMiddle => Theme.Ctl;
    public override Color ButtonSelectedGradientEnd => Theme.Ctl;
    public override Color ToolStripBorder => Theme.Border;
    public override Color ToolStripDropDownBackground => Theme.Panel;
    public override Color ImageMarginGradientBegin => Theme.Panel;
    public override Color ImageMarginGradientMiddle => Theme.Panel;
    public override Color ImageMarginGradientEnd => Theme.Panel;
    public override Color MenuBorder => Theme.Border;
    public override Color MenuStripGradientBegin => Theme.Header;
    public override Color MenuStripGradientEnd => Theme.Header;
    public override Color SeparatorDark => Theme.Border;
}

static class Dlg
{
    public static string Input(IWin32Window owner, string title, string text, bool password, string initial = "")
    {
        using var f = new Form
        {
            Text = title, ClientSize = new Size(410, 115), FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = owner == null ? FormStartPosition.CenterScreen : FormStartPosition.CenterParent,
            MaximizeBox = false, MinimizeBox = false, BackColor = Theme.Bg, ForeColor = Theme.Text, Icon = Theme.AppIcon
        };
        var l = new Label { Text = text, Left = 10, Top = 10, AutoSize = true };
        var t = new TextBox { Left = 10, Top = 34, Width = 390, Text = initial, BackColor = Theme.Ctl, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, UseSystemPasswordChar = password };
        var ok = new Button { Text = "OK", Left = 240, Top = 75, Width = 75, DialogResult = DialogResult.OK, FlatStyle = FlatStyle.Flat, BackColor = Theme.Ctl };
        var no = new Button { Text = "Cancel", Left = 325, Top = 75, Width = 75, DialogResult = DialogResult.Cancel, FlatStyle = FlatStyle.Flat, BackColor = Theme.Ctl };
        ok.FlatAppearance.BorderColor = Theme.Border; no.FlatAppearance.BorderColor = Theme.Border;
        f.Controls.AddRange(new Control[] { l, t, ok, no });
        f.HandleCreated += (_, _) => ThemeApply.Skin(f);
        f.AcceptButton = ok; f.CancelButton = no;
        return f.ShowDialog(owner) == DialogResult.OK ? t.Text : null;
    }
}

static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        var cfg = Settings.Load();
        Theme.Load(cfg.ThemeColors);
        List<Account> list;
        bool legacy = false;
        try
        {
            if (Store.NeedsPassword())
            {
                while (true)
                {
                    var p = Dlg.Input(null, "RbxManager", "This list was protected by an older version. Enter the old password (it will be removed):", true);
                    if (p == null) return;
                    try { list = Store.Load(p); legacy = true; break; }
                    catch (CryptographicException) { MessageBox.Show("Wrong password", "RbxManager"); }
                }
            }
            else list = Store.Load("");
        }
        catch (Exception ex)
        {
            MessageBox.Show("Could not read the storage (" + ex.Message + ").\nIf the file is damaged, delete %APPDATA%\\RbxManager\\accounts.dat", "RbxManager");
            return;
        }
        if (legacy) { try { Store.Save(list); } catch { } }
        Application.Run(new MainForm(list, cfg));
    }
}
