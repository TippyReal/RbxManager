using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RbxManager;

public class Fav
{
    public string Name { get; set; } = "";
    public string PlaceId { get; set; } = "";
    public override string ToString() => Name + " (" + PlaceId + ")";
}

public class FriendInfo { public long Id; public string Name = ""; public string Display = ""; }

public class Srv { public string Id; public int Playing; public int Max; public int Ping = -1; public double Fps = -1; }
public class GameInfo { public string PlaceId = ""; public string Name = ""; public long UniverseId; public long Playing; }
public class RecentGame { public string PlaceId { get; set; } = ""; public string Name { get; set; } = ""; public DateTime Time { get; set; } }

// FPS unlock: writes DFIntTaskSchedulerTargetFps to ClientSettings\ClientAppSettings.json of the latest Roblox version
static class Fps
{
    const string Key = "DFIntTaskSchedulerTargetFps";

    static string LatestVersionDir()
    {
        var roots = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "Versions"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Roblox", "Versions"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Roblox", "Versions")
        };
        string best = null; var bestTime = DateTime.MinValue;
        foreach (var root in roots)
        {
            if (!Directory.Exists(root)) continue;
            foreach (var d in Directory.GetDirectories(root))
            {
                var exe = Path.Combine(d, "RobloxPlayerBeta.exe");
                if (!File.Exists(exe)) continue;
                var t = File.GetLastWriteTime(exe);
                if (t > bestTime) { bestTime = t; best = d; }
            }
        }
        return best;
    }

    // fps == null: remove our setting
    public static bool Apply(int? fps)
    {
        try
        {
            var dir = LatestVersionDir();
            if (dir == null) return false;
            var folder = Path.Combine(dir, "ClientSettings");
            var file = Path.Combine(folder, "ClientAppSettings.json");
            JsonObject obj = new();
            if (File.Exists(file))
            {
                try { obj = JsonNode.Parse(File.ReadAllText(file)) as JsonObject ?? new(); } catch { }
            }
            if (fps.HasValue) obj[Key] = Math.Clamp(fps.Value, 30, 9999);
            else obj.Remove(Key);
            if (obj.Count == 0) { if (File.Exists(file)) File.Delete(file); return true; }
            Directory.CreateDirectory(folder);
            File.WriteAllText(file, obj.ToJsonString());
            return true;
        }
        catch { return false; }
    }
}

static class Native
{
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern bool ReleaseCapture();
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);
    public static void DarkTitle(IntPtr h)
    {
        try { int v = 1; DwmSetWindowAttribute(h, 20, ref v, 4); DwmSetWindowAttribute(h, 19, ref v, 4); } catch { }
    }
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, int msg, int wParam, int lParam);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] public static extern int SetWindowTheme(IntPtr h, string app, string idList);
}

static class Log
{
    static readonly string P = Path.Combine(Paths.Dir, "launch.log");

    public static void Write(string s)
    {
        try
        {
            Directory.CreateDirectory(Paths.Dir);
            File.AppendAllText(P, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + s + Environment.NewLine);
        }
        catch { }
    }

    public static string Tail(int n = 300)
    {
        try
        {
            if (!File.Exists(P)) return "";
            var lines = File.ReadAllLines(P);
            return string.Join(Environment.NewLine, lines.Skip(Math.Max(0, lines.Length - n)));
        }
        catch { return ""; }
    }

    public static void Clear() { try { File.Delete(P); } catch { } }

    // Entries that are not plain English (written by very old versions) are dropped, so the whole log reads in English
    static readonly System.Text.RegularExpressions.Regex NotEnglish = new(@"[\u0400-\u04FF]");

    public static void Trim()
    {
        try
        {
            if (!File.Exists(P)) return;
            var lines = File.ReadAllLines(P);
            var kept = lines.Where(l => !NotEnglish.IsMatch(l)).ToArray();
            bool changed = kept.Length != lines.Length;
            if (kept.Length > 2000) { kept = kept.Skip(kept.Length - 1000).ToArray(); changed = true; }
            if (changed) File.WriteAllLines(P, kept);
        }
        catch { }
    }
}

// Encrypted backup (AES-GCM, key derived from the password with PBKDF2). Not tied to the Windows user.
static class Backup
{
    static readonly byte[] Magic = Encoding.ASCII.GetBytes("AMBK");
    static readonly byte[] OldMagic = Encoding.ASCII.GetBytes("RAMB"); // backups in the old format can still be opened

    public static byte[] Encrypt(List<Account> list, string pw)
    {
        var plain = JsonSerializer.SerializeToUtf8Bytes(list);
        var salt = RandomNumberGenerator.GetBytes(16);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var tag = new byte[16];
        var cipher = new byte[plain.Length];
        var key = Rfc2898DeriveBytes.Pbkdf2(pw, salt, 200000, HashAlgorithmName.SHA256, 32);
        using var aes = new AesGcm(key, 16);
        aes.Encrypt(nonce, plain, cipher, tag);
        return Magic.Concat(salt).Concat(nonce).Concat(tag).Concat(cipher).ToArray();
    }

    public static List<Account> Decrypt(byte[] data, string pw)
    {
        if (data.Length < 48 || !(data.Take(4).SequenceEqual(Magic) || data.Take(4).SequenceEqual(OldMagic))) throw new InvalidDataException("This is not a backup file");
        var salt = data[4..20]; var nonce = data[20..32]; var tag = data[32..48]; var cipher = data[48..];
        var key = Rfc2898DeriveBytes.Pbkdf2(pw, salt, 200000, HashAlgorithmName.SHA256, 32);
        var plain = new byte[cipher.Length];
        using var aes = new AesGcm(key, 16);
        aes.Decrypt(nonce, cipher, tag, plain);
        return JsonSerializer.Deserialize<List<Account>>(plain) ?? new();
    }
}

class LogForm : Form
{
    public LogForm()
    {
        Text = "Activity Log"; Icon = Theme.AppIcon; Size = new Size(760, 460);
        BackColor = Theme.Bg; ForeColor = Theme.Text; Font = new Font("Consolas", 9f);
        var tb = new TextBox
        {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false,
            BackColor = Theme.Panel, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Text = Log.Tail()
        };
        Roles.Set(tb, "Panel");
        var bar = new Panel { Dock = DockStyle.Bottom, Height = 36, BackColor = Theme.Bg };
        var clear = new Button { Text = "Clear", Left = 8, Top = 5, Width = 100, FlatStyle = FlatStyle.Flat, BackColor = Theme.Ctl };
        clear.FlatAppearance.BorderColor = Theme.Border;
        clear.Click += (_, _) => { Log.Clear(); tb.Text = ""; };
        Ui.Hint(clear, "Delete the whole activity log.");
        bar.Controls.Add(clear);
        Controls.Add(tb); Controls.Add(bar);
        HandleCreated += (_, _) => Ui.Init(this);
        Shown += (_, _) => { tb.SelectionStart = tb.TextLength; tb.ScrollToCaret(); };
    }
}


enum TitleKind { Min, Max, Close }

// Window title buttons: minimize, maximize, close
class TitleButton : Control
{
    public TitleKind Kind;
    public bool Maximized;
    bool hover;

    public TitleButton(TitleKind k)
    {
        Kind = k; Size = new Size(46, 32); DoubleBuffered = true;
        SetStyle(ControlStyles.Selectable, false);
    }

    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(hover ? (Kind == TitleKind.Close ? Color.FromArgb(196, 43, 28) : Color.FromArgb(60, 61, 66)) : Theme.TitleBar);
        using var pen = new Pen(Theme.Text, 1f);
        int cx = Width / 2, cy = Height / 2;
        switch (Kind)
        {
            case TitleKind.Min:
                g.DrawLine(pen, cx - 5, cy, cx + 5, cy);
                break;
            case TitleKind.Max:
                if (!Maximized) g.DrawRectangle(pen, cx - 5, cy - 5, 10, 10);
                else
                {
                    g.DrawRectangle(pen, cx - 5, cy - 2, 8, 8);
                    g.DrawLines(pen, new[] { new Point(cx - 2, cy - 2), new Point(cx - 2, cy - 5), new Point(cx + 5, cy - 5), new Point(cx + 5, cy + 2), new Point(cx + 3, cy + 2) });
                }
                break;
            case TitleKind.Close:
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.DrawLine(pen, cx - 5, cy - 5, cx + 5, cy + 5);
                g.DrawLine(pen, cx - 5, cy + 5, cx + 5, cy - 5);
                break;
        }
    }
}

// Thin gray scrollbar instead of the white system one
class ThinScroll : Control
{
    public int Content, Viewport;
    int val; bool hover, drag; int dragOff;
    public event EventHandler Scrolled;

    public int MaxValue => Math.Max(0, Content - Viewport);
    public int Value
    {
        get => val;
        set
        {
            var v = Math.Clamp(value, 0, MaxValue);
            if (v == val) return;
            val = v; Invalidate(); Scrolled?.Invoke(this, EventArgs.Empty);
        }
    }

    public ThinScroll()
    {
        DoubleBuffered = true; SetStyle(ControlStyles.Selectable, false);
        BackColor = Theme.Bg; Width = 8;
    }

    public void Setup(int content, int viewport)
    {
        Content = content; Viewport = viewport;
        var v = Math.Clamp(val, 0, MaxValue);
        bool changed = v != val;
        val = v; Visible = content > viewport; Invalidate();
        if (changed) Scrolled?.Invoke(this, EventArgs.Empty);
    }

    Rectangle Thumb()
    {
        int h = Math.Max(30, (int)((long)Height * Viewport / Math.Max(1, Content)));
        h = Math.Min(h, Height);
        int track = Height - h;
        int y = MaxValue == 0 ? 0 : (int)((long)track * val / MaxValue);
        return new Rectangle(2, y, Math.Max(2, Width - 4), h);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        if (MaxValue == 0) return;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var r = Thumb();
        int d = Math.Min(r.Width, r.Height);
        using var path = new System.Drawing.Drawing2D.GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        using var b = new SolidBrush(hover || drag ? Color.FromArgb(125, 127, 135) : Color.FromArgb(90, 92, 98));
        g.FillPath(b, path);
    }

    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || MaxValue == 0) return;
        var t = Thumb();
        if (t.Contains(e.Location)) { drag = true; dragOff = e.Y - t.Y; }
        else Value += e.Y < t.Y ? -Viewport : Viewport;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!drag) return;
        int track = Height - Thumb().Height;
        if (track > 0) Value = (int)((long)(e.Y - dragOff) * MaxValue / track);
    }

    protected override void OnMouseUp(MouseEventArgs e) { drag = false; Invalidate(); base.OnMouseUp(e); }
}

// Bottom status bar: shown on a new message and hidden after 3 seconds
class AutoHideStatus : Label
{
    readonly System.Windows.Forms.Timer t = new() { Interval = 3000 };

    public AutoHideStatus() { t.Tick += (_, _) => { t.Stop(); Visible = false; }; }

    public override string Text
    {
        get => base.Text;
        set
        {
            base.Text = value;
            if (!string.IsNullOrEmpty(value)) { Visible = true; t.Stop(); t.Start(); }
        }
    }

    protected override void Dispose(bool disposing) { if (disposing) t.Dispose(); base.Dispose(disposing); }
}

// Mouse wheel over the side panel scrolls it, even if the focus is elsewhere
class SideWheelFilter : IMessageFilter
{
    readonly Func<Rectangle> area; readonly Action<int> scroll;
    public SideWheelFilter(Func<Rectangle> area, Action<int> scroll) { this.area = area; this.scroll = scroll; }

    public bool PreFilterMessage(ref Message m)
    {
        if (m.Msg != 0x20A) return false; // WM_MOUSEWHEEL
        if (!area().Contains(Cursor.Position)) return false;
        scroll((short)((m.WParam.ToInt64() >> 16) & 0xFFFF));
        return true;
    }
}


// Discord alerts through a webhook. Messages contain only the username and the event.
static class Notify
{
    public static Settings Cfg;
    static readonly HttpClient Http = new();

    public static bool ValidUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != "https") return false;
        bool host = u.Host == "discord.com" || u.Host.EndsWith(".discord.com") || u.Host == "discordapp.com" || u.Host.EndsWith(".discordapp.com");
        return host && u.AbsolutePath.StartsWith("/api/webhooks/");
    }

    // kind: launch | problem | restart | cookie
    public static void Send(string kind, string text)
    {
        if (Cfg == null) return;
        bool on = kind switch
        {
            "launch" => Cfg.NotifyLaunch, "problem" => Cfg.NotifyProblem,
            "cookie" => Cfg.NotifyCookie, _ => false
        };
        if (!on) return;
        var url = Cfg.GetWebhook();
        if (string.IsNullOrEmpty(url)) return;
        _ = Post(url, text);
    }

    public static async Task<bool> Post(string url, string text)
    {
        try
        {
            var json = JsonSerializer.Serialize(new { content = text, username = "RbxManager", allowed_mentions = new { parse = new string[0] } });
            var res = await Http.PostAsync(url, new StringContent(json, Encoding.UTF8, "application/json"));
            return res.IsSuccessStatusCode;
        }
        catch { return false; }
    }
}


// Explicit theme roles for controls whose role cannot be told from their type
static class Roles
{
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, string> table = new();
    public static T Set<T>(T c, string role) where T : Control { table.AddOrUpdate(c, role); return c; }
    public static string Get(Control c) => table.TryGetValue(c, out var r) ? r : null;
}

// Caption / hint label drawn in the "Muted text" color
class MutedLabel : Label { }


// Finds the Roblox client process by the browserTrackerId in its command line (via WMI)
static class Procs
{
    static readonly System.Text.RegularExpressions.Regex AnyTracker = new(@"browserTrackerId=\d+|-b\s+\d{9,}", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    // PID of the client of this launch: 0 = not found, null = WMI is not available
    public static int? FindByTracker(string tracker)
    {
        if (string.IsNullOrEmpty(tracker)) return 0;
        try
        {
            using var s = new System.Management.ManagementObjectSearcher("SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name = 'RobloxPlayerBeta.exe'");
            foreach (System.Management.ManagementBaseObject o in s.Get())
            {
                var cl = o["CommandLine"] as string;
                if (cl != null && cl.Contains(tracker)) return Convert.ToInt32(o["ProcessId"]);
            }
            return 0;
        }
        catch { return null; }
    }

    // true = a process of this launch; false = definitely another one (a different tracker in its command line); null = cannot tell
    public static bool? Match(int pid, string tracker)
    {
        if (string.IsNullOrEmpty(tracker)) return null;
        try
        {
            using var s = new System.Management.ManagementObjectSearcher($"SELECT CommandLine FROM Win32_Process WHERE ProcessId = {pid}");
            foreach (System.Management.ManagementBaseObject o in s.Get())
            {
                var cl = o["CommandLine"] as string;
                if (string.IsNullOrEmpty(cl)) return null;
                if (cl.Contains(tracker)) return true;
                return AnyTracker.IsMatch(cl) ? false : null;
            }
        }
        catch { }
        return null;
    }
}
