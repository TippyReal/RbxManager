namespace RbxManager;

static class Ui
{
    public static readonly ToolTip Tip = MakeTip();

    static ToolTip MakeTip()
    {
        var t = new ToolTip { OwnerDraw = true, InitialDelay = 350, AutoPopDelay = 15000, ReshowDelay = 100 };
        var font = new Font("Segoe UI", 9f);
        t.Popup += (s, e) =>
        {
            var txt = t.GetToolTip(e.AssociatedControl);
            var sz = TextRenderer.MeasureText(txt, font, new Size(320, 0), TextFormatFlags.WordBreak);
            e.ToolTipSize = new Size(sz.Width + 14, sz.Height + 10);
        };
        t.Draw += (s, e) =>
        {
            using var bg = new SolidBrush(Theme.Panel);
            using var pen = new Pen(Theme.Border);
            e.Graphics.FillRectangle(bg, e.Bounds);
            e.Graphics.DrawRectangle(pen, 0, 0, e.Bounds.Width - 1, e.Bounds.Height - 1);
            TextRenderer.DrawText(e.Graphics, e.ToolTipText, font, new Rectangle(7, 5, e.Bounds.Width - 14, e.Bounds.Height - 10), Theme.Text, TextFormatFlags.WordBreak);
        };
        return t;
    }

    public static T Hint<T>(T c, string text) where T : Control { Tip.SetToolTip(c, text); return c; }

    // Called when a window gets its handle: dark title bar and colors from the current theme
    public static void Init(Form f)
    {
        Native.DarkTitle(f.Handle);
        ThemeApply.Skin(f);
    }

    public static void DarkGrid(DataGridView g)
    {
        g.BackgroundColor = Theme.Panel; g.BorderStyle = BorderStyle.None; g.GridColor = Theme.Panel;
        g.EnableHeadersVisualStyles = false;
        g.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle { BackColor = Theme.Header, ForeColor = Theme.Text, SelectionBackColor = Theme.Header };
        g.DefaultCellStyle = new DataGridViewCellStyle { BackColor = Theme.Panel, ForeColor = Theme.Text, SelectionBackColor = Theme.Sel, SelectionForeColor = Theme.Text };
        g.RowHeadersVisible = false; g.AllowUserToAddRows = false; g.AllowUserToResizeRows = false; g.ReadOnly = true;
        g.SelectionMode = DataGridViewSelectionMode.FullRowSelect; g.MultiSelect = true;
        g.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        g.DataError += (_, e) => e.ThrowException = false;
    }

    public static Button Btn(string text, int width, Action act)
    {
        var b = new Button { Text = text, Width = width, Height = 26, FlatStyle = FlatStyle.Flat, BackColor = Theme.Ctl, ForeColor = Theme.Text };
        b.FlatAppearance.BorderColor = Theme.Border;
        b.Click += (_, _) => act();
        return b;
    }

    public static void StyleBox(TextBox t)
    {
        t.BackColor = Theme.Ctl; t.ForeColor = Theme.Text; t.BorderStyle = BorderStyle.FixedSingle;
    }
}

// Game catalog (search) and the list of recently launched games
class GamesForm : Form
{
    readonly Settings cfg;
    readonly Action<string> usePlace;
    readonly Func<string, Task> launch;
    readonly Action<string, string> addFav;
    readonly Func<string> cookie;
    readonly Dictionary<string, string> names;
    readonly DataGridView grid = new();
    readonly TextBox query = new();
    readonly MutedLabel info = new();

    public GamesForm(Settings cfg, bool recent, Action<string> usePlace, Func<string, Task> launch, Action<string, string> addFav, Func<string> cookie, Dictionary<string, string> names)
    {
        this.cfg = cfg; this.usePlace = usePlace; this.launch = launch; this.addFav = addFav; this.cookie = cookie; this.names = names;
        Text = "Games List"; Icon = Theme.AppIcon; Size = new Size(760, 500); MinimumSize = new Size(560, 340);
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Bg; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9f);
        HandleCreated += (_, _) => Ui.Init(this);

        Ui.DarkGrid(grid);
        grid.Dock = DockStyle.Fill;
        grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) RunSafe(Launch); };

        var top = new Panel { Dock = DockStyle.Top, Height = 40, BackColor = Theme.Bg };
        query.SetBounds(8, 8, 280, 24); Ui.StyleBox(query); query.PlaceholderText = "Game name…";
        query.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; RunSafe(Search); } };
        var bSearch = Ui.Btn("Search", 80, () => RunSafe(Search)); bSearch.Location = new Point(296, 7);
        var bRecent = Ui.Btn("Recent", 90, () => RunSafe(ShowRecent)); bRecent.Location = new Point(384, 7);
        Ui.Hint(query, "Type part of a game name and press Enter.");
        Ui.Hint(bSearch, "Search Roblox games by the name you typed.");
        Ui.Hint(bRecent, "Show the games you launched recently.");
        top.Controls.AddRange(new Control[] { query, bSearch, bRecent });

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 44, BackColor = Theme.Bg };
        var bUse = Ui.Btn("Use Game ID", 150, UsePlace); bUse.Location = new Point(8, 9);
        var bLaunch = Ui.Btn("Launch", 100, () => RunSafe(Launch)); bLaunch.Location = new Point(166, 9);
        var bFav = Ui.Btn("Add to Favorites", 110, AddFav); bFav.Location = new Point(274, 9);
        info.AutoSize = true; info.ForeColor = Theme.Muted; info.Location = new Point(396, 14);
        Ui.Hint(bUse, "Copy the Game ID of the selected game into the main window.");
        Ui.Hint(bLaunch, "Launch the selected game with the accounts selected in the main window. Double-click a row does the same.");
        Ui.Hint(bFav, "Save the selected game to your favorites.");
        bottom.Controls.AddRange(new Control[] { bUse, bLaunch, bFav, info });

        Controls.Add(grid); Controls.Add(bottom); Controls.Add(top);

        if (recent) Shown += (_, _) => RunSafe(ShowRecent);
        else SetupColumns(false);
    }

    async void RunSafe(Func<Task> f)
    {
        try { await f(); }
        catch (Exception ex) { info.Text = "Error: " + ex.Message; }
    }

    void SetupColumns(bool recent)
    {
        grid.Columns.Clear();
        grid.Columns.Add("n", "Name"); grid.Columns.Add("p", "Game ID");
        if (recent) grid.Columns.Add("t", "Launched");
        else grid.Columns.Add("c", "Playing");
        grid.Columns[0].FillWeight = 50; grid.Columns[1].FillWeight = 22;
    }

    async Task Search()
    {
        var kw = query.Text.Trim();
        if (kw.Length == 0) { info.Text = "Enter a game name"; return; }
        info.Text = "Searching…";
        var list = await Roblox.SearchGames(kw);
        SetupColumns(false);
        if (list == null) { info.Text = "Could not get the list (Roblox may have changed its search)"; return; }
        foreach (var g in list)
        {
            names[g.PlaceId] = g.Name;
            int i = grid.Rows.Add(g.Name, g.PlaceId, g.Playing.ToString("N0"));
            grid.Rows[i].Tag = g;
        }
        info.Text = list.Count == 0 ? "Nothing found" : "Found: " + list.Count;
    }

    async Task ShowRecent()
    {
        SetupColumns(true);
        var missing = cfg.Recent.Where(r => string.IsNullOrEmpty(r.Name)).Select(r => r.PlaceId).Distinct().ToList();
        var ck = cookie();
        if (missing.Count > 0 && ck != null)
        {
            info.Text = "Loading names…";
            var found = await Roblox.PlaceNames(ck, missing);
            foreach (var r in cfg.Recent) if (found.TryGetValue(r.PlaceId, out var n)) { r.Name = n; names[r.PlaceId] = n; }
            if (found.Count > 0) cfg.Save();
        }
        foreach (var r in cfg.Recent)
        {
            int i = grid.Rows.Add(string.IsNullOrEmpty(r.Name) ? "—" : r.Name, r.PlaceId, r.Time.ToString("dd.MM.yyyy HH:mm"));
            grid.Rows[i].Tag = r;
        }
        info.Text = cfg.Recent.Count == 0 ? "Nothing launched yet" : "Recent games: " + cfg.Recent.Count;
    }

    bool Selected(out string place, out string name)
    {
        place = ""; name = "";
        if (grid.SelectedRows.Count == 0) { info.Text = "Select a game in the list"; return false; }
        var tag = grid.SelectedRows[0].Tag;
        if (tag is GameInfo g) { place = g.PlaceId; name = g.Name; return true; }
        if (tag is RecentGame r) { place = r.PlaceId; name = r.Name; return true; }
        return false;
    }

    void UsePlace()
    {
        if (!Selected(out var p, out _)) return;
        usePlace(p); info.Text = "Game ID sent to the main window";
    }

    async Task Launch()
    {
        if (!Selected(out var p, out _)) return;
        info.Text = "Launching with the accounts selected in the main window…";
        await launch(p);
    }

    void AddFav()
    {
        if (!Selected(out var p, out var n)) return;
        addFav(p, string.IsNullOrEmpty(n) ? p : n);
        info.Text = "Added to favorites";
    }
}

// Server list of a game: players, ping, FPS, region
class ServerListForm : Form
{
    readonly Func<string> cookie;
    readonly Func<string, string, Task> join;
    readonly TextBox place = new();
    readonly ComboBox sort = new();
    readonly DataGridView grid = new();
    readonly MutedLabel info = new();
    List<Srv> servers = new();
    readonly Dictionary<string, string> regions = new();
    readonly HashSet<string> regionDone = new();
    Button bRegion;
    CancellationTokenSource regionCts;

    public ServerListForm(string placeId, Func<string> cookie, Func<string, string, Task> join)
    {
        this.cookie = cookie; this.join = join;
        Text = "Server Browser"; Icon = Theme.AppIcon; Size = new Size(820, 520); MinimumSize = new Size(620, 360);
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Bg; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9f);
        HandleCreated += (_, _) => Ui.Init(this);

        Ui.DarkGrid(grid);
        grid.Dock = DockStyle.Fill;
        grid.Columns.Add("j", "Server ID"); grid.Columns.Add("p", "Players"); grid.Columns.Add("pg", "Ping");
        grid.Columns.Add("f", "FPS"); grid.Columns.Add("r", "Region");
        grid.Columns[0].FillWeight = 46; grid.Columns[1].FillWeight = 12; grid.Columns[2].FillWeight = 12; grid.Columns[3].FillWeight = 10; grid.Columns[4].FillWeight = 24;
        grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) RunSafe(JoinSel); };

        var top = new Panel { Dock = DockStyle.Top, Height = 40, BackColor = Theme.Bg };
        var lbl = new MutedLabel { Text = "Game ID", AutoSize = true, ForeColor = Theme.Muted, Location = new Point(8, 12) };
        place.SetBounds(66, 8, 140, 24); Ui.StyleBox(place); place.Text = placeId;
        place.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; RunSafe(LoadServers); } };
        var bRefresh = Ui.Btn("Refresh", 90, () => RunSafe(LoadServers)); bRefresh.Location = new Point(214, 7);
        sort.DropDownStyle = ComboBoxStyle.DropDownList; sort.FlatStyle = FlatStyle.Flat; sort.BackColor = Theme.Ctl; sort.ForeColor = Theme.Text;
        sort.Items.AddRange(new object[] { "Fewest players", "Most players", "Lowest ping" });
        sort.SelectedIndex = 0; sort.SetBounds(312, 8, 150, 24);
        sort.SelectedIndexChanged += (_, _) => Fill();
        Ui.Hint(place, "Game ID of the game whose servers you want to see.");
        Ui.Hint(bRefresh, "Load the list of public servers again (up to 300).");
        Ui.Hint(sort, "How to sort the list of servers.");
        top.Controls.AddRange(new Control[] { lbl, place, bRefresh, sort });

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 44, BackColor = Theme.Bg };
        var bJoin = Ui.Btn("Join Server", 140, () => RunSafe(JoinSel)); bJoin.Location = new Point(8, 9);
        bRegion = Ui.Btn("Detect Region", 110, () => RunSafe(LoadRegions)); bRegion.Location = new Point(156, 9);
        info.AutoSize = true; info.ForeColor = Theme.Muted; info.Location = new Point(280, 14);
        Ui.Hint(bJoin, "Launch the accounts selected in the main window on the selected server. Double-click a row does the same.");
        Ui.Hint(bRegion, "Find the country and city of every server in the list, one after another. Click again to stop. Each lookup briefly takes a slot on that server.");
        bottom.Controls.AddRange(new Control[] { bJoin, bRegion, info });

        Controls.Add(grid); Controls.Add(bottom); Controls.Add(top);
        Shown += (_, _) => { if (place.Text.Trim().Length > 0) RunSafe(LoadServers); };
        FormClosed += (_, _) => regionCts?.Cancel();
    }

    async void RunSafe(Func<Task> f)
    {
        try { await f(); }
        catch (Exception ex) { if (!IsDisposed) info.Text = "Error: " + ex.Message; }
    }

    async Task LoadServers()
    {
        var p = place.Text.Trim();
        if (p.Length == 0 || !p.All(char.IsDigit)) { info.Text = "Enter a numeric Game ID"; return; }
        info.Text = "Loading servers…";
        var list = await Roblox.Servers(p, true, 3, false, cookie());
        if (list == null) { info.Text = "Could not get the list (" + (string.IsNullOrEmpty(Roblox.LastServersError) ? "rate limit or a private game" : Roblox.LastServersError) + ")"; return; }
        regionCts?.Cancel();
        servers = list; regions.Clear(); regionDone.Clear();
        Fill();
        info.Text = "Servers: " + list.Count;
    }

    void Fill()
    {
        IEnumerable<Srv> q = sort.SelectedIndex switch
        {
            1 => servers.OrderByDescending(s => s.Playing),
            2 => servers.OrderBy(s => s.Ping < 0 ? int.MaxValue : s.Ping),
            _ => servers.OrderBy(s => s.Playing)
        };
        grid.Rows.Clear();
        foreach (var s in q)
        {
            int i = grid.Rows.Add(s.Id, $"{s.Playing}/{s.Max}", s.Ping < 0 ? "—" : s.Ping + " ms", s.Fps < 0 ? "—" : s.Fps.ToString("0"), regions.TryGetValue(s.Id, out var r) ? r : "");
            grid.Rows[i].Tag = s;
        }
    }

    async Task JoinSel()
    {
        var row = grid.SelectedRows.Cast<DataGridViewRow>().FirstOrDefault(r => r.Tag is Srv);
        if (row == null) { info.Text = "Select a server"; return; }
        var s = (Srv)row.Tag;
        info.Text = "Launching with the accounts selected in the main window…";
        await join(place.Text.Trim(), s.Id);
    }

    void SetRegionCell(string id, string text)
    {
        foreach (DataGridViewRow r in grid.Rows)
            if (r.Tag is Srv s && s.Id == id) { r.Cells[4].Value = text; return; }
    }

    // Region of every server in the list. Click again to stop
    async Task LoadRegions()
    {
        if (regionCts != null) { regionCts.Cancel(); return; }
        if (servers.Count == 0) { info.Text = "Load the servers first"; return; }
        var ck = cookie();
        if (ck == null) { info.Text = "At least one valid account is required"; return; }
        var p = place.Text.Trim();
        var cts = regionCts = new CancellationTokenSource();
        bRegion.Text = "Stop";
        var todo = servers.Where(s => !regionDone.Contains(s.Id)).ToList();
        int n = 0, failed = 0;
        try
        {
            foreach (var s in todo)
            {
                if (cts.IsCancellationRequested || IsDisposed) break;
                info.Text = $"Detecting region {++n}/{todo.Count}… (click Stop to cancel)";
                var ip = await Roblox.ServerAddress(ck, p, s.Id);
                if (cts.IsCancellationRequested || IsDisposed) break;
                string text;
                if (ip == null) { text = "—"; failed++; }
                else
                {
                    var geo = await Roblox.Geo(ip);
                    text = geo ?? ip;                      // no answer from the location service: show the address
                    if (geo != null) regionDone.Add(s.Id); else { failed++; await Task.Delay(1500); }
                }
                regions[s.Id] = text;
                SetRegionCell(s.Id, text);
                await Task.Delay(400);
            }
        }
        finally
        {
            regionCts = null;
            if (!IsDisposed) bRegion.Text = "Detect Region";
        }
        if (IsDisposed) return;
        info.Text = cts.IsCancellationRequested ? $"Stopped: {regionDone.Count}/{servers.Count} regions detected"
            : failed == 0 ? "Regions detected" : $"Regions detected, {failed} server(s) could not be resolved (full or rate limited), click again to retry";
    }
}


// Applying a theme: every control gets its colors from the theme by its role (type or explicit role).
// Colors are never compared or mapped, so two roles with the same color can no longer be mixed up.
static class ThemeApply
{
    public static void Apply(Dictionary<string, Color> neu, params Control[] extra)
    {
        Theme.Set(neu);
        foreach (Form f in Application.OpenForms) Skin(f);
        foreach (var c in extra) Skin(c);
    }

    public static void Skin(Control c)
    {
        var role = Roles.Get(c);
        if (role == "skip") return;
        switch (c)
        {
            case Form f:
                f.BackColor = role == "TitleBar" ? Theme.TitleBar : Theme.Bg;
                f.ForeColor = Theme.Text;
                break;
            case DataGridView g:
                g.BackgroundColor = Theme.Panel; g.GridColor = Theme.Panel;
                Cell(g.ColumnHeadersDefaultCellStyle, Theme.Header, Theme.Header);
                Cell(g.DefaultCellStyle, Theme.Panel, Theme.Sel);
                // new style objects force a full repaint, and colors left on the other style layers (rows, columns) are cleared
                g.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle(g.ColumnHeadersDefaultCellStyle);
                g.DefaultCellStyle = new DataGridViewCellStyle(g.DefaultCellStyle);
                ClearBack(g.RowsDefaultCellStyle); ClearBack(g.AlternatingRowsDefaultCellStyle); ClearBack(g.RowTemplate.DefaultCellStyle);
                foreach (DataGridViewColumn col in g.Columns) ClearBack(col.DefaultCellStyle);
                foreach (DataGridViewRow row in g.Rows) ClearBack(row.DefaultCellStyle);
                g.Invalidate();
                break;
            case Button b:
                b.BackColor = Theme.Ctl; b.ForeColor = Theme.Text; b.FlatAppearance.BorderColor = Theme.Border;
                break;
            case TextBox or ComboBox or NumericUpDown:
                c.BackColor = role == "Panel" ? Theme.Panel : Theme.Ctl;
                c.ForeColor = Theme.Text;
                break;
            case AutoHideStatus s:
                s.BackColor = Theme.Accent; s.ForeColor = Theme.Text;
                break;
            case MutedLabel:
                c.ForeColor = Theme.Muted;
                break;
            case Label:
            case CheckBox:
                c.ForeColor = Theme.Text;
                break;
            case ThinScroll:
                c.BackColor = Theme.Bg;
                break;
            case ToolStrip ts:
                SkinStrip(ts);
                break;
            case Panel:
                c.BackColor = role == "TitleBar" ? Theme.TitleBar : Theme.Bg;
                break;
        }
        foreach (Control ch in c.Controls) Skin(ch);
        c.Invalidate();
    }

    static void ClearBack(DataGridViewCellStyle s)
    {
        s.BackColor = Color.Empty; s.SelectionBackColor = Color.Empty; s.SelectionForeColor = Color.Empty;
    }

    static void Cell(DataGridViewCellStyle s, Color back, Color selBack)
    {
        s.BackColor = back; s.ForeColor = Theme.Text;
        s.SelectionBackColor = selBack; s.SelectionForeColor = Theme.Text;
    }

    static void SkinStrip(ToolStrip ts)
    {
        bool bar = ts is MenuStrip;
        ts.Renderer = new ToolStripProfessionalRenderer(new DarkColors());
        ts.BackColor = bar ? Theme.Header : Theme.Panel;
        ts.ForeColor = Theme.Text;
        foreach (ToolStripItem it in ts.Items) SkinItem(it, bar);
        ts.Invalidate();
    }

    static void SkinItem(ToolStripItem it, bool topLevel)
    {
        it.ForeColor = Theme.Text;
        it.BackColor = topLevel ? Color.Empty : Theme.Panel; // top-level items follow the menu bar color
        if (it is ToolStripDropDownItem d)
        {
            d.DropDown.BackColor = Theme.Panel; d.DropDown.ForeColor = Theme.Text;
            foreach (ToolStripItem x in d.DropDownItems) SkinItem(x, false);
        }
    }
}

// Theme editor
class ThemeForm : Form
{
    static readonly (string key, string label)[] Rows =
    {
        ("Bg", "Window background"), ("Panel", "Panels and table"), ("Ctl", "Buttons and inputs"), ("Border", "Borders"),
        ("Sel", "Row selection"), ("Header", "Headers and menus"), ("Muted", "Muted text"),
        ("TitleBar", "Title bar and window frame"), ("Accent", "Status bar"), ("Text", "Text color")
    };

    static Dictionary<string, Color> P(params (int r, int g, int b)[] c)
    {
        var d = new Dictionary<string, Color>();
        for (int i = 0; i < Theme.Keys.Length; i++) d[Theme.Keys[i]] = Color.FromArgb(c[i].r, c[i].g, c[i].b);
        return d;
    }

    // order: Bg, Panel, Ctl, Border, Sel, Header, Muted, TitleBar, Accent, Text
    static readonly List<(string name, Dictionary<string, Color> colors)> Presets = new()
    {
        ("Dark (default)", P((45, 45, 48), (37, 37, 38), (63, 63, 70), (85, 85, 96), (14, 99, 156), (51, 51, 55), (154, 154, 165), (30, 31, 34), (0, 122, 204), (255, 255, 255))),
        ("Graphite", P((36, 36, 36), (28, 28, 28), (54, 54, 54), (80, 80, 80), (90, 90, 98), (44, 44, 44), (150, 150, 150), (20, 20, 20), (90, 90, 98), (240, 240, 240))),
        ("Midnight Blue", P((22, 28, 44), (16, 21, 34), (36, 46, 72), (56, 70, 106), (46, 110, 220), (28, 36, 58), (140, 155, 190), (11, 15, 26), (46, 110, 220), (240, 240, 240))),
        ("Purple", P((36, 30, 46), (28, 23, 38), (58, 48, 76), (86, 72, 112), (124, 77, 200), (46, 38, 60), (166, 152, 190), (20, 16, 28), (124, 77, 200), (240, 240, 240))),
        ("Forest", P((30, 40, 36), (23, 31, 28), (46, 62, 56), (68, 92, 82), (46, 140, 90), (38, 50, 45), (150, 175, 164), (16, 22, 20), (46, 140, 90), (240, 240, 240))),
        ("Burgundy", P((44, 30, 32), (34, 23, 25), (72, 48, 52), (104, 70, 76), (180, 50, 70), (54, 38, 40), (186, 156, 160), (24, 16, 18), (180, 50, 70), (240, 240, 240)))
    };

    readonly Action<Dictionary<string, Color>> apply;
    Dictionary<string, Color> work = Theme.Snapshot();
    readonly Dictionary<string, Button> swatches = new();
    readonly ComboBox preset = new();
    bool loading;

    public ThemeForm(Settings cfg, Action<Dictionary<string, Color>> apply)
    {
        this.apply = apply;
        Text = "Appearance"; Icon = Theme.AppIcon; ClientSize = new Size(400, 472);
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Bg; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9f);
        HandleCreated += (_, _) => Ui.Init(this);

        Controls.Add(new MutedLabel { Text = "Preset", AutoSize = true, ForeColor = Theme.Muted, Location = new Point(14, 16) });
        preset.DropDownStyle = ComboBoxStyle.DropDownList; preset.FlatStyle = FlatStyle.Flat;
        preset.BackColor = Theme.Ctl; preset.ForeColor = Theme.Text; preset.SetBounds(130, 12, 250, 24);
        foreach (var p in Presets) preset.Items.Add(p.name);
        preset.SelectedIndex = -1;
        preset.SelectedIndexChanged += (_, _) =>
        {
            if (loading || preset.SelectedIndex < 0) return;
            work = new Dictionary<string, Color>(Presets[preset.SelectedIndex].colors);
            RefreshSwatches(); apply(new Dictionary<string, Color>(work)); RefreshSwatches();
        };
        Ui.Hint(preset, "Pick a ready-made color theme. It applies immediately.");
        Controls.Add(preset);

        Controls.Add(new MutedLabel { Text = "Or customize each color (click a color):", AutoSize = true, ForeColor = Theme.Muted, Location = new Point(14, 52) });
        for (int i = 0; i < Rows.Length; i++)
        {
            var (key, label) = Rows[i];
            int y = 82 + i * 34;
            Controls.Add(new Label { Text = label, AutoSize = true, Location = new Point(14, y + 4) });
            var b = new Button { Width = 110, Height = 26, Location = new Point(270, y), FlatStyle = FlatStyle.Flat };
            b.FlatAppearance.BorderColor = Color.Gray;
            Roles.Set(b, "skip"); // swatch buttons show the picked color, the theme must not repaint them
            var k = key;
            b.Click += (_, _) => Pick(k);
            Ui.Hint(b, "Click to change: " + label);
            swatches[key] = b; Controls.Add(b);
        }
        var reset = Ui.Btn("Reset", 110, () => { preset.SelectedIndex = 0; });
        reset.Location = new Point(14, 432);
        var close = Ui.Btn("Close", 110, Close); close.Location = new Point(270, 432);
        Ui.Hint(reset, "Go back to the default dark theme.");
        Controls.Add(reset); Controls.Add(close);
        RefreshSwatches();
    }

    void RefreshSwatches()
    {
        foreach (var kv in swatches)
        {
            var c = work[kv.Key];
            kv.Value.BackColor = c;
            kv.Value.ForeColor = (c.R * 299 + c.G * 587 + c.B * 114) / 1000 > 140 ? Color.Black : Color.White;
            kv.Value.Text = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        }
    }

    void Pick(string key)
    {
        using var cd = new ColorDialog { Color = work[key], FullOpen = true };
        if (cd.ShowDialog(this) != DialogResult.OK) return;
        work[key] = cd.Color;
        loading = true; preset.SelectedIndex = -1; loading = false;
        RefreshSwatches();
        apply(new Dictionary<string, Color>(work));
        RefreshSwatches();
    }
}

// Discord alert settings
class NotifyForm : Form
{
    readonly Settings cfg;
    readonly TextBox url = new();
    readonly CheckBox cLaunch = new(), cProblem = new(), cCookie = new();
    readonly MutedLabel info = new();

    public NotifyForm(Settings cfg)
    {
        this.cfg = cfg;
        Text = "Discord Alerts"; Icon = Theme.AppIcon; ClientSize = new Size(470, 302);
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Bg; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9f);
        HandleCreated += (_, _) => Ui.Init(this);

        Controls.Add(new MutedLabel { Text = "Discord webhook URL (channel → Integrations → Webhooks → Copy URL)", AutoSize = true, ForeColor = Theme.Muted, Location = new Point(14, 14) });
        url.SetBounds(14, 38, 442, 24); Ui.StyleBox(url); url.UseSystemPasswordChar = true; url.Text = cfg.GetWebhook();
        Ui.Hint(url, "The webhook URL works like a password: anyone who has it can post to your channel. It is stored encrypted.");
        Controls.Add(url);

        Controls.Add(new MutedLabel { Text = "Send alerts about:", AutoSize = true, ForeColor = Theme.Muted, Location = new Point(14, 78) });
        Check(cLaunch, "Launch finished", cfg.NotifyLaunch, 102);
        Check(cProblem, "Problems: crash, freeze, lost connection, launch error", cfg.NotifyProblem, 130);
        Check(cCookie, "Account cookie stopped working", cfg.NotifyCookie, 158);

        Controls.Add(new MutedLabel
        {
            Text = "Alerts contain only the account username and the event, never cookies or passwords.\nThe webhook URL is stored encrypted.",
            AutoSize = true, ForeColor = Theme.Muted, Location = new Point(14, 194)
        });

        var save = Ui.Btn("Save", 110, Save); save.Location = new Point(14, 252);
        var test = Ui.Btn("Test", 90, () => RunTest()); test.Location = new Point(132, 252);
        var off = Ui.Btn("Turn off", 110, Off); off.Location = new Point(230, 252);
        var close = Ui.Btn("Close", 90, Close); close.Location = new Point(366, 252);
        info.AutoSize = true; info.ForeColor = Theme.Muted; info.Location = new Point(14, 226);
        Ui.Hint(save, "Save the URL and the choices.");
        Ui.Hint(test, "Send a test message to the channel.");
        Ui.Hint(off, "Remove the URL and stop all alerts.");
        Ui.Hint(cLaunch, "A message when a launch finishes.");
        Ui.Hint(cProblem, "A message when a client crashes, freezes, loses connection or cannot be launched.");
        Ui.Hint(cCookie, "A message when an account's cookie stops working and it needs a new login.");
        Controls.AddRange(new Control[] { save, test, off, close, info });
    }

    void Check(CheckBox c, string text, bool on, int y)
    {
        c.Text = text; c.Checked = on; c.AutoSize = true; c.Location = new Point(14, y); Controls.Add(c);
    }

    bool Store_()
    {
        var u = url.Text.Trim();
        if (u.Length > 0 && !Notify.ValidUrl(u)) { info.Text = "This does not look like a Discord webhook URL"; return false; }
        cfg.SetWebhook(u);
        cfg.NotifyLaunch = cLaunch.Checked; cfg.NotifyProblem = cProblem.Checked;
        cfg.NotifyCookie = cCookie.Checked;
        cfg.Save();
        return true;
    }

    void Save() { if (Store_()) info.Text = url.Text.Trim().Length > 0 ? "Saved" : "Alerts are off"; }

    async void RunTest()
    {
        if (!Store_()) return;
        var u = url.Text.Trim();
        if (u.Length == 0) { info.Text = "Paste the webhook URL first"; return; }
        info.Text = "Sending…";
        info.Text = await Notify.Post(u, "✅ RbxManager: test message") ? "Message sent, check the channel" : "Could not send (check the URL)";
    }

    void Off()
    {
        url.Text = ""; cfg.SetWebhook(""); cfg.Save(); info.Text = "Alerts turned off";
    }
}

// Friends of the selected account: status, game and a join button
class FriendsForm : Form
{
    class FriendRow
    {
        public FriendInfo F; public Pres P;
        public int Type => P?.Type ?? -1;
        public bool CanJoin => P != null && P.Type == 2 && P.PlaceId != 0 && !string.IsNullOrEmpty(P.GameId);
    }

    readonly Func<Account, string, string, Task> join;
    readonly ComboBox cmb = new();
    readonly TextBox search = new();
    readonly CheckBox onlyGame = new();
    readonly DataGridView grid = new();
    readonly MutedLabel info = new();
    readonly Dictionary<long, Image> avatars = new();
    List<FriendRow> rows = new();
    int gen;

    public FriendsForm(List<Account> accounts, Account initial, Func<Account, string, string, Task> join)
    {
        this.join = join;
        Text = "Friends"; Icon = Theme.AppIcon; Size = new Size(760, 520); MinimumSize = new Size(620, 340);
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Bg; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9f);
        HandleCreated += (_, _) => Ui.Init(this);

        Ui.DarkGrid(grid);
        grid.Dock = DockStyle.Fill;
        grid.RowTemplate.Height = 40;
        grid.MultiSelect = false;
        var pic = new DataGridViewImageColumn { Name = "pic", HeaderText = "", ImageLayout = DataGridViewImageCellLayout.Zoom, SortMode = DataGridViewColumnSortMode.NotSortable };
        pic.DefaultCellStyle.NullValue = null;
        grid.Columns.Add(pic);
        grid.Columns.Add("n", "Username"); grid.Columns.Add("d", "Display name"); grid.Columns.Add("s", "Status"); grid.Columns.Add("g", "Game");
        pic.AutoSizeMode = DataGridViewAutoSizeColumnMode.None; pic.Width = 48;
        grid.Columns[1].FillWeight = 24; grid.Columns[2].FillWeight = 22; grid.Columns[3].FillWeight = 14; grid.Columns[4].FillWeight = 40;
        foreach (DataGridViewColumn c in grid.Columns) c.SortMode = DataGridViewColumnSortMode.NotSortable;
        grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) RunSafe(JoinSel); };

        var top = new Panel { Dock = DockStyle.Top, Height = 40, BackColor = Theme.Bg };
        var lbl = new MutedLabel { Text = "Account", AutoSize = true, ForeColor = Theme.Muted, Location = new Point(8, 12) };
        cmb.DropDownStyle = ComboBoxStyle.DropDownList; cmb.FlatStyle = FlatStyle.Flat; cmb.BackColor = Theme.Ctl; cmb.ForeColor = Theme.Text;
        cmb.DisplayMember = "Username";
        foreach (var a in accounts) cmb.Items.Add(a);
        cmb.SetBounds(62, 8, 150, 24);
        int ix = accounts.IndexOf(initial); cmb.SelectedIndex = ix >= 0 ? ix : (cmb.Items.Count > 0 ? 0 : -1);
        cmb.SelectedIndexChanged += (_, _) => RunSafe(LoadFriends);
        search.SetBounds(222, 8, 150, 24); Ui.StyleBox(search); search.PlaceholderText = "Search…";
        search.TextChanged += (_, _) => Fill();
        onlyGame.Text = "In game only"; onlyGame.AutoSize = true; onlyGame.ForeColor = Theme.Text; onlyGame.Location = new Point(382, 11);
        onlyGame.CheckedChanged += (_, _) => Fill();
        var bRefresh = Ui.Btn("Refresh", 90, () => RunSafe(LoadFriends)); bRefresh.Location = new Point(500, 7);
        Ui.Hint(cmb, "Whose friends to show. Only accounts with a valid cookie are listed.");
        Ui.Hint(search, "Filter friends by username or display name.");
        Ui.Hint(onlyGame, "Show only friends who are playing a game right now.");
        Ui.Hint(bRefresh, "Load the friends list and their statuses again.");
        top.Controls.AddRange(new Control[] { lbl, cmb, search, onlyGame, bRefresh });

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 44, BackColor = Theme.Bg };
        var bJoin = Ui.Btn("Join Friend", 140, () => RunSafe(JoinSel)); bJoin.Location = new Point(8, 9);
        info.AutoSize = true; info.ForeColor = Theme.Muted; info.Location = new Point(158, 14);
        Ui.Hint(bJoin, "Launch the accounts selected in the main window into the server where this friend is playing (if none are selected, the account chosen above). The status is checked again right before launching. Double-click a row does the same.");
        bottom.Controls.AddRange(new Control[] { bJoin, info });

        Controls.Add(grid); Controls.Add(bottom); Controls.Add(top);
        Shown += (_, _) => { if (cmb.SelectedItem != null) RunSafe(LoadFriends); else info.Text = "No account with a valid cookie"; };
        FormClosed += (_, _) =>
        {
            gen++;
            foreach (var img in avatars.Values) { try { img.Dispose(); } catch { } }
            avatars.Clear();
        };
    }

    async void RunSafe(Func<Task> f)
    {
        try { await f(); }
        catch (Exception ex) { if (!IsDisposed) info.Text = "Error: " + ex.Message; }
    }

    static string StatusName(FriendRow r) => r.P == null ? "—" : r.P.Type switch { 0 => "Offline", 1 => "Online", 2 => "In Game", 3 => "In Studio", _ => "—" };

    static string GameName(FriendRow r)
    {
        if (r.P == null || r.P.Type != 2) return "";
        var name = !string.IsNullOrEmpty(r.P.Location) ? r.P.Location : (r.P.PlaceId != 0 ? r.P.PlaceId.ToString() : "—");
        return r.CanJoin ? name : name + " (cannot join)";
    }

    static int Rank(int type) => type switch { 2 => 0, 1 => 1, 3 => 2, 0 => 3, _ => 4 };

    static Color StatusColor(FriendRow r) => r.Type switch
    {
        2 => Color.FromArgb(120, 220, 140), 3 => Color.FromArgb(240, 190, 90), 1 => Color.FromArgb(110, 170, 255), _ => Theme.Muted
    };

    FriendRow SelectedFriend() => grid.SelectedRows.Count > 0 ? grid.SelectedRows[0].Tag as FriendRow : null;

    void Fill()
    {
        if (IsDisposed) return;
        long selId = SelectedFriend()?.F.Id ?? 0;
        var q = search.Text.Trim();
        IEnumerable<FriendRow> v = rows;
        if (onlyGame.Checked) v = v.Where(r => r.Type == 2);
        if (q.Length > 0) v = v.Where(r => r.F.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || (r.F.Display ?? "").Contains(q, StringComparison.OrdinalIgnoreCase));
        v = v.OrderBy(r => Rank(r.Type)).ThenBy(r => r.F.Name, StringComparer.OrdinalIgnoreCase);

        grid.Rows.Clear();
        DataGridViewRow keep = null;
        foreach (var r in v)
        {
            avatars.TryGetValue(r.F.Id, out var img);
            int i = grid.Rows.Add(img, r.F.Name, r.F.Display, StatusName(r), GameName(r));
            var row = grid.Rows[i];
            row.Tag = r;
            row.DefaultCellStyle.ForeColor = StatusColor(r);
            if (r.F.Id == selId) keep = row;
        }
        grid.ClearSelection();
        if (keep != null) keep.Selected = true;
    }

    async Task LoadFriends()
    {
        var acc = cmb.SelectedItem as Account;
        if (acc == null) { info.Text = "No account with a valid cookie"; return; }
        int my = ++gen;
        info.Text = "Loading friends…";
        var fr = await Roblox.Friends(acc.Cookie, acc.UserId);
        if (my != gen) return;
        if (fr == null) { rows = new(); Fill(); info.Text = "Could not get the friends list (cookie expired?)"; return; }
        rows = fr.Select(f => new FriendRow { F = f }).ToList();
        Fill();
        if (rows.Count == 0) { info.Text = "This account has no friends"; return; }

        info.Text = $"Friends: {rows.Count}. Loading statuses…";
        var pr = await Roblox.PresenceAll(acc.Cookie, fr.Select(f => f.Id).ToList());
        if (my != gen) return;
        if (pr != null) foreach (var r in rows) if (pr.TryGetValue(r.F.Id, out var p)) r.P = p;
        Fill();
        info.Text = pr == null ? $"Friends: {rows.Count} (could not get statuses)"
            : $"Friends: {rows.Count}, in game: {rows.Count(r => r.Type == 2)}, online: {rows.Count(r => r.Type == 1 || r.Type == 3)}";

        var need = rows.Select(r => r.F.Id).Where(id => !avatars.ContainsKey(id)).Distinct().ToList();
        if (need.Count > 0)
        {
            var imgs = await Roblox.Headshots(need);
            if (my != gen) { foreach (var im in imgs.Values) im.Dispose(); return; }
            foreach (var kv in imgs) avatars[kv.Key] = kv.Value;
            Fill();
        }
    }

    async Task JoinSel()
    {
        var r = SelectedFriend();
        var acc = cmb.SelectedItem as Account;
        if (r == null) { info.Text = "Select a friend"; return; }
        if (acc == null) return;
        // fresh status right before joining: the list may be outdated
        info.Text = "Checking " + r.F.Name + "…";
        var pr = await Roblox.Presence(acc.Cookie, new List<long> { r.F.Id });
        if (IsDisposed) return;
        if (pr == null || !pr.TryGetValue(r.F.Id, out var p)) { info.Text = "Could not get the status (cookie expired?)"; return; }
        r.P = p;
        Fill();
        if (!r.CanJoin) { info.Text = r.F.Name + " is not in a game right now or hides their status"; return; }
        info.Text = "Joining " + r.F.Name + "…";
        await join(acc, r.P.PlaceId.ToString(), r.P.GameId);
        if (!IsDisposed) info.Text = "Launched: " + r.F.Name + "'s server";
    }
}
