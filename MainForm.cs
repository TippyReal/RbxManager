using System.Diagnostics;
using System.Text.RegularExpressions;

namespace RbxManager;

public class MainForm : Form
{
    readonly List<Account> accounts;
    readonly Settings cfg;
    readonly DataGridView grid = new();
    readonly TextBox search = new(), placeId = new(), jobId = new(), friend = new(), privLink = new();
    readonly ComboBox favCombo = new();
    readonly NumericUpDown delay = new(), cores = new(), fpsVal = new();
    readonly CheckBox lowPrio = new(), preventDup = new(), fpsOn = new(), watchHung = new(), watchDisc = new();
    readonly AutoHideStatus status = new();
    readonly Panel titleBar = new();
    TitleButton btnMin, btnMax, btnClose;
    readonly Icon smallIcon = new Icon(Theme.AppIcon, new Size(16, 16));
    SideWheelFilter wheelFilter;
    readonly Dictionary<long, Image> avatars = new();
    readonly Dictionary<string, string> placeNames = new();
    int sortCol = -1; bool sortAsc = true;
    readonly System.Windows.Forms.Timer watchTimer = new(), infoTimer = new(), statusTimer = new(), pollTimer = new();
    readonly ContextMenuStrip ctx = new();
    Panel side;
    ToolStripMenuItem compactItem;
    bool singletonOwned = true;
    Button sameBtn, randBtn;
    int serverMode;   // 0 = Roblox picks, 1 = one shared server, 2 = a random server per account
    const int CompactMinW = 560, FullMinW = 820;
    const int ResizeBorder = 6; // width of the zone used to drag a window edge
    FlowLayoutPanel flow;
    ThinScroll thin;
    Mutex singleton;
    EventWaitHandle singletonEvent;   // held for the whole run, see the constructor
    bool refreshing, watching, statusRunning;
    int tuned;
    Point dragPoint; int dragRow = -1;

    public MainForm(List<Account> list, Settings settings)
    {
        accounts = list; cfg = settings;
        Text = "RbxManager"; Icon = Theme.AppIcon;
        FormBorderStyle = FormBorderStyle.None; Padding = new Padding(ResizeBorder);
        BackColor = Theme.TitleBar; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9f);
        MinimumSize = new Size(cfg.Compact ? CompactMinW : FullMinW, 460);
        Log.Trim();
        Notify.Cfg = cfg;

        Size = new Size(cfg.W, cfg.H);
        if (cfg.X >= 0)
        {
            var r = new Rectangle(cfg.X, cfg.Y, cfg.W, cfg.H);
            if (Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(r))) { StartPosition = FormStartPosition.Manual; Location = r.Location; }
        }
        if (cfg.Max) { SetMaxBounds(); WindowState = FormWindowState.Maximized; }

        // Roblox clients claim two named objects when they start: a mutex and an event. A new client that finds them taken
        // fires the event and the older client shuts down. Holding both names first lets several clients run side by side.
        try { singleton = new Mutex(true, "ROBLOX_singletonMutex", out singletonOwned); } catch { }
        try
        {
            singletonEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "ROBLOX_singletonEvent", out bool eventNew);
            if (!eventNew) singletonOwned = false;
        }
        catch { }

        BuildMenu();
        BuildGrid();
        serverMode = cfg.ServerMode;
        BuildSide();
        UpdateModeButtons();
        side.Visible = !cfg.Compact;
        BuildTitleBar();


        var top = new Panel { Dock = DockStyle.Top, Height = 30, BackColor = Theme.Bg, Padding = new Padding(8, 4, 8, 2) };
        search.Dock = DockStyle.Fill; search.BackColor = Theme.Ctl; search.ForeColor = Theme.Text; search.BorderStyle = BorderStyle.FixedSingle;
        search.PlaceholderText = "Search by name, tag or description…";
        Ui.Hint(search, "Type to filter accounts by username, tag or description.");
        search.TextChanged += (_, _) => Refresh2();
        top.Controls.Add(search);

        status.Dock = DockStyle.Bottom; status.Height = 22; status.BackColor = Theme.Accent;
        status.TextAlign = ContentAlignment.MiddleLeft; status.Padding = new Padding(8, 0, 0, 0);

        Controls.Add(grid);
        Controls.Add(side);
        Controls.Add(top);
        Controls.Add(status);
        Controls.Add(MainMenuStrip);
        Controls.Add(titleBar);

        Roles.Set(this, "TitleBar"); Roles.Set(titleBar, "TitleBar");
        HandleCreated += (_, _) => { ThemeApply.Skin(this); ThemeApply.Skin(ctx); };

        SizeChanged += (_, _) => ApplyState();
        ApplyState();
        DarkScroll(grid);
        wheelFilter = new SideWheelFilter(() => side.Visible ? side.RectangleToScreen(side.ClientRectangle) : Rectangle.Empty, d => ScrollBy(-d / 120 * 48));
        Application.AddMessageFilter(wheelFilter);

        placeId.Text = cfg.Place; jobId.Text = cfg.Job;
        lowPrio.Checked = cfg.LowPriority;
        preventDup.Checked = cfg.PreventDup; watchHung.Checked = cfg.WatchHung; watchDisc.Checked = cfg.WatchDisc;
        fpsOn.Checked = cfg.FpsUnlock; fpsVal.Value = Math.Clamp(cfg.FpsValue, 30, 9999);
        fpsOn.CheckedChanged += (_, _) => ApplyFps();
        fpsVal.ValueChanged += (_, _) => { if (fpsOn.Checked) ApplyFps(); };
        delay.Value = Math.Clamp(cfg.Delay, 0, 120);
        cores.Value = Math.Clamp(cfg.MaxCores, 0, (int)cores.Maximum);
        RefreshFavs();

        watchTimer.Interval = 15000; watchTimer.Tick += (_, _) => WatchTick(); watchTimer.Start();
        infoTimer.Interval = 90000; infoTimer.Tick += (_, _) => Run(RefreshInfo); infoTimer.Start();
        pollTimer.Interval = 15000; pollTimer.Tick += (_, _) => PollStatus(); pollTimer.Start();
        statusTimer.Interval = 60000; statusTimer.Tick += (_, _) => StatusTick(); statusTimer.Start();

        Refresh2();
        Shown += (_, _) =>
        {
            SyncScroll(); Run(RefreshInfo);
            if (!singletonOwned)
            {
                Log.Write("Roblox multi-client lock is held by another program");
                MessageBox.Show(this, "Another program (an already open Roblox client, or another copy of this app) already holds the names that Roblox uses to allow only one client.\nWhen you launch another account, the first client will close.\n\nClose Roblox and any other copy of this app (also check Task Manager for RobloxPlayerBeta.exe), then start this app again.", "RbxManager", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };
        FormClosing += (_, _) =>
        {
            cfg.Place = placeId.Text; cfg.Job = jobId.Text;
            cfg.LowPriority = lowPrio.Checked; cfg.PreventDup = preventDup.Checked; cfg.FpsUnlock = fpsOn.Checked; cfg.FpsValue = (int)fpsVal.Value; cfg.WatchHung = watchHung.Checked; cfg.WatchDisc = watchDisc.Checked; cfg.MaxCores = (int)cores.Value; cfg.Delay = (int)delay.Value;
            var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            cfg.X = b.X; cfg.Y = b.Y; cfg.W = b.Width; cfg.H = b.Height; cfg.Max = WindowState == FormWindowState.Maximized;
            cfg.Save();
            try { singleton?.ReleaseMutex(); } catch { }
            if (wheelFilter != null) Application.RemoveMessageFilter(wheelFilter);
        };
    }

    // ---------- Building the interface ----------

    static ToolStripMenuItem Mi(string t, Action a, string tip = null)
    {
        var m = new ToolStripMenuItem(t);
        m.Click += (_, _) => a();
        if (tip != null) m.ToolTipText = tip;
        return m;
    }

    void BuildMenu()
    {
        var ms = new MenuStrip { BackColor = Theme.Header, ForeColor = Theme.Text, Renderer = new ToolStripProfessionalRenderer(new DarkColors()), ShowItemToolTips = true };

        var acc = new ToolStripMenuItem("Accounts");
        acc.DropDownItems.Add(Mi("Add Account…", () => Run(AddAccount), "Add a Roblox account by pasting its .ROBLOSECURITY cookie. The cookie is checked first and stored encrypted."));
        acc.DropDownItems.Add(Mi("Import Cookies…", () => Run(ImportCookies), "Add many accounts at once from a text file with one cookie per line."));
        acc.DropDownItems.Add(Mi("Export Cookies…", ExportCookies, "Save the cookies of the selected (or all) accounts to a plain text file. Anyone who gets the file can log in to these accounts."));
        acc.DropDownItems.Add(Mi("Delete Account", RemoveSelected, "Remove the selected accounts from the manager. They are not deleted from Roblox."));
        acc.DropDownItems.Add(new ToolStripSeparator());
        acc.DropDownItems.Add(Mi("Export Backup…", ExportBackup, "Save all accounts to a password-protected file that you can move to another PC."));
        acc.DropDownItems.Add(Mi("Import Backup…", ImportBackup, "Load accounts from a backup file. Accounts you already have are skipped."));

        var edit = new ToolStripMenuItem("Edit");
        edit.DropDownItems.Add(Mi("Edit Description", () => EditField("desc"), "Change the free-text description of the selected accounts."));
        edit.DropDownItems.Add(Mi("Edit Tags", () => EditField("tags"), "Set comma-separated tags to find and filter accounts quickly."));
        edit.DropDownItems.Add(Mi("Pin / Unpin", TogglePin, "Pinned accounts (★) stay at the top and are not affected by the low-priority and CPU limits."));
        edit.DropDownItems.Add(Mi("Copy Username", CopyName, "Copy the username of the selected account to the clipboard."));

        var games = new ToolStripMenuItem("Games");
        games.DropDownItems.Add(Mi("Save to Favorites…", AddFavorite, "Save the current Game ID as a favorite."));
        games.DropDownItems.Add(Mi("Remove from Favorites", RemoveFavorite, "Delete the favorite game that is selected in the Favorite games list."));
        games.DropDownItems.Add(Mi("Launch Favorite", () => Run(JoinFavorite), "Launch the selected favorite game with the selected accounts."));
        games.DropDownItems.Add(new ToolStripSeparator());
        games.DropDownItems.Add(Mi("Games List…", () => OpenGames(false), "Search Roblox games by name, then launch them or save them to favorites."));
        games.DropDownItems.Add(Mi("Recent Games…", () => OpenGames(true), "Games you launched recently, one click to launch again."));
        games.DropDownItems.Add(Mi("Server Browser…", OpenServers, "Browse the public servers of a game: players, ping, FPS and region."));
        games.DropDownItems.Add(Mi("Friends…", OpenFriends, "Friends of the selected account with their status. Join a friend's game in one click."));

        var tools = new ToolStripMenuItem("Tools");
        tools.DropDownItems.Add(Mi("Refresh Data", () => Run(RefreshInfo), "Reload avatars, Robux balance and online status of all accounts."));
        tools.DropDownItems.Add(Mi("Verify Cookies", () => Run(CheckCookies), "Check the cookie of every account. Accounts that need a new login turn red."));
        tools.DropDownItems.Add(Mi("Tile Windows", ArrangeWindows, "Arrange all open Roblox windows in a grid on the screen."));
        tools.DropDownItems.Add(Mi("Close Selected", CloseSelected, "Close the Roblox clients of the selected accounts."));
        tools.DropDownItems.Add(Mi("Close All Clients", CloseAll, "Close every running Roblox client."));
        tools.DropDownItems.Add(new ToolStripSeparator());
        tools.DropDownItems.Add(Mi("Activity Log…", () => new LogForm().Show(this), "History of launches and closed clients."));
        tools.DropDownItems.Add(Mi("Discord Alerts…", OpenNotify, "Send alerts about launches, problems and expired cookies to a Discord channel."));
        tools.DropDownItems.Add(Mi("Appearance…", OpenTheme, "Change the colors of the app."));
        tools.DropDownItems.Add(new ToolStripSeparator());
        compactItem = Mi("", () => SetCompact(!cfg.Compact), "Hide the side panel and keep only the account list. Launch from the right-click menu or the Games menu.");
        compactItem.ShortcutKeys = Keys.Control | Keys.M;
        tools.DropDownItems.Add(compactItem);
        UpdateToggles();

        ms.Items.AddRange(new ToolStripItem[] { acc, edit, games, tools });
        foreach (ToolStripMenuItem m in ms.Items)
        {
            m.ForeColor = Theme.Text;
            m.DropDown.ShowItemToolTips = true;
            foreach (ToolStripItem d in m.DropDownItems) { d.BackColor = Theme.Panel; d.ForeColor = Theme.Text; }
        }
        MainMenuStrip = ms;

        ctx.Renderer = new ToolStripProfessionalRenderer(new DarkColors());
        ctx.BackColor = Theme.Panel; ctx.ForeColor = Theme.Text; ctx.ShowItemToolTips = true;
        ctx.Items.Add(Mi("Launch", () => Run(JoinPlace), "Launch the game from the Game ID field with the selected accounts."));
        ctx.Items.Add(Mi("Close Client", CloseSelected, "Close the Roblox clients of the selected accounts."));
        ctx.Items.Add(Mi("Friends…", OpenFriends, "Friends of this account and their status."));
        ctx.Items.Add(new ToolStripSeparator());
        ctx.Items.Add(Mi("Pin / Unpin", TogglePin, "Pinned accounts (★) stay at the top."));
        ctx.Items.Add(Mi("Edit Description", () => EditField("desc"), "Change the description of the selected accounts."));
        ctx.Items.Add(Mi("Edit Tags", () => EditField("tags"), "Set tags for the selected accounts."));
        ctx.Items.Add(Mi("Copy Username", CopyName, "Copy the username to the clipboard."));
        ctx.Items.Add(Mi("Refresh", () => Run(RefreshInfo), "Reload avatars, Robux and status."));
        ctx.Items.Add(new ToolStripSeparator());
        ctx.Items.Add(Mi("Delete", RemoveSelected, "Remove the selected accounts from the manager."));
        foreach (ToolStripItem i in ctx.Items) { i.BackColor = Theme.Panel; i.ForeColor = Theme.Text; }
    }

    void BuildGrid()
    {
        grid.Dock = DockStyle.Fill;
        grid.BackgroundColor = Theme.Panel; grid.BorderStyle = BorderStyle.None; grid.GridColor = Theme.Panel;
        grid.EnableHeadersVisualStyles = false;
        grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle { BackColor = Theme.Header, ForeColor = Theme.Text, SelectionBackColor = Theme.Header };
        grid.DefaultCellStyle = new DataGridViewCellStyle { BackColor = Theme.Panel, ForeColor = Theme.Text, SelectionBackColor = Theme.Sel, SelectionForeColor = Theme.Text, Alignment = DataGridViewContentAlignment.MiddleLeft };
        grid.RowHeadersVisible = false; grid.AllowUserToAddRows = false; grid.AllowUserToResizeRows = false; grid.ReadOnly = true;
        grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect; grid.MultiSelect = true;
        grid.RowTemplate.Height = 40;
        grid.ContextMenuStrip = ctx;

        var pic = new DataGridViewImageColumn { Name = "pic", HeaderText = "", ImageLayout = DataGridViewImageCellLayout.Zoom, SortMode = DataGridViewColumnSortMode.NotSortable };
        pic.DefaultCellStyle.NullValue = null;
        grid.Columns.Add(pic);
        grid.Columns.Add("u", "Username"); grid.Columns.Add("t", "Tags");
        grid.Columns.Add("r", "Robux"); grid.Columns.Add("s", "Status"); grid.Columns.Add("gm", "Game"); grid.Columns.Add("l", "Last Launch"); grid.Columns.Add("d", "Description");
        grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        pic.AutoSizeMode = DataGridViewAutoSizeColumnMode.None; pic.Width = 48;
        grid.Columns[1].FillWeight = 21; grid.Columns[2].FillWeight = 11; grid.Columns[3].FillWeight = 9;
        grid.Columns[4].FillWeight = 12; grid.Columns[5].FillWeight = 16; grid.Columns[6].FillWeight = 14; grid.Columns[7].FillWeight = 22;

        // sort on header click: ascending, descending, no sorting (manual order)
        foreach (DataGridViewColumn c in grid.Columns) if (c.Index > 0) c.SortMode = DataGridViewColumnSortMode.Programmatic;
        var heads = new[]
        {
            "Avatar",
            "Roblox username. ★ marks a pinned account. Drag rows to change the order.", "Your own tags, used for search.", "Robux balance of the account.",
            "Online status, updated every 15 seconds. ▶ means a client started by this app is running.",
            "The game the account is playing right now. Updates by itself.",
            "When the account was last launched. After 20 days a dot appears: yellow, turning red.", "Your description of the account."
        };
        for (int i = 0; i < heads.Length && i < grid.Columns.Count; i++) grid.Columns[i].ToolTipText = heads[i];
        grid.ColumnHeaderMouseClick += (_, e) =>
        {
            if (e.ColumnIndex <= 0) return;
            if (sortCol != e.ColumnIndex) { sortCol = e.ColumnIndex; sortAsc = true; }
            else if (sortAsc) sortAsc = false;
            else sortCol = -1;
            Refresh2();
        };
        // manual sorting: drag rows to the wanted place
        grid.AllowDrop = true;
        grid.DragOver += (_, e) => e.Effect = e.Data.GetDataPresent(typeof(Account[])) ? DragDropEffects.Move : DragDropEffects.None;
        grid.DragDrop += (_, e) => MoveRows(e);

        grid.DataError += (_, e) => e.ThrowException = false;
        grid.CellFormatting += (_, e) =>
        {
            if (e.ColumnIndex == 3 && e.Value is long v) { e.Value = v < 0 ? "—" : v.ToString("N0"); e.FormattingApplied = true; }
            else if (e.ColumnIndex == 6 && e.Value is DateTime dt) { e.Value = LastText(dt); e.FormattingApplied = true; }
        };
        grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) Run(JoinPlace); };
        grid.CellMouseDown += (_, e) =>
        {
            if (e.Button == MouseButtons.Right && e.RowIndex >= 0 && !grid.Rows[e.RowIndex].Selected)
            {
                grid.ClearSelection(); grid.Rows[e.RowIndex].Selected = true; grid.CurrentCell = grid.Rows[e.RowIndex].Cells[1];
            }
        };
        grid.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Delete) RemoveSelected();
            else if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Run(JoinPlace); }
        };
        grid.MouseDown += (_, e) =>
        {
            var h = grid.HitTest(e.X, e.Y);
            dragRow = e.Button == MouseButtons.Left && h.Type == DataGridViewHitTestType.Cell ? h.RowIndex : -1;
            dragPoint = e.Location;
        };
        grid.MouseMove += (_, e) =>
        {
            if (e.Button != MouseButtons.Left || dragRow < 0) return;
            if (Math.Abs(e.X - dragPoint.X) < 8 && Math.Abs(e.Y - dragPoint.Y) < 8) return;
            dragRow = -1;
            var sel = SelectedAccounts();
            if (sel.Count > 0) grid.DoDragDrop(sel.ToArray(), DragDropEffects.Move);
        };
        grid.MouseUp += (_, _) => dragRow = -1;
    }

    void BuildSide()
    {
        side = new Panel { Dock = DockStyle.Right, Width = 230, BackColor = Theme.Bg };
        flow = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Location = new Point(0, 0), Padding = new Padding(8), BackColor = Theme.Bg };
        thin = new ThinScroll { Dock = DockStyle.Right, Width = 8 };
        side.Controls.Add(flow); side.Controls.Add(thin);
        thin.Scrolled += (_, _) => flow.Top = -thin.Value;
        side.Resize += (_, _) => SyncScroll();
        flow.SizeChanged += (_, _) => SyncScroll();

        flow.Controls.Add(Btn("Add Account", () => Run(AddAccount), "Add a Roblox account by pasting its .ROBLOSECURITY cookie."));
        flow.Controls.Add(Btn("Delete Account", RemoveSelected, "Remove the selected accounts from the manager. They are not deleted from Roblox."));
        flow.Controls.Add(Btn("Edit Description", () => EditField("desc"), "Change the description of the selected accounts."));

        flow.Controls.Add(Lbl("Favorite games", "Games you saved. Picking one fills in the Game ID."));
        favCombo.Width = 190; favCombo.DropDownStyle = ComboBoxStyle.DropDownList; favCombo.FlatStyle = FlatStyle.Flat;
        favCombo.BackColor = Theme.Ctl; favCombo.ForeColor = Theme.Text;
        favCombo.SelectedIndexChanged += (_, _) => { if (favCombo.SelectedItem is Fav f) { placeId.Text = f.PlaceId; jobId.Text = ""; } };
        Ui.Hint(favCombo, "Your favorite games. Save a game with Games → Save to Favorites.");
        flow.Controls.Add(favCombo);
        flow.Controls.Add(Btn("Launch Favorite", () => Run(JoinFavorite), "Launch the selected favorite with the selected accounts."));
        flow.Controls.Add(Btn("Games List", () => OpenGames(false), "Search Roblox games by name and launch them."));
        flow.Controls.Add(Btn("Server Browser", OpenServers, "Browse public servers of a game: players, ping, FPS and region."));

        flow.Controls.Add(Lbl("Game ID", "The number in a game's address: roblox.com/games/<Game ID>/name"));
        flow.Controls.Add(Box(placeId, "The number from the game's web address, for example 123456789."));
        flow.Controls.Add(Lbl("Server ID (optional)", "Job ID of one specific server."));
        flow.Controls.Add(Box(jobId, "Job ID of a specific server. Leave empty and Roblox picks a server for you."));
        flow.Controls.Add(Btn("Launch Game", () => Run(JoinPlace), "Launch the selected accounts into the game from the Game ID field. The server comes from Server ID if it is set, otherwise from the Same Server / Random Servers switch, otherwise Roblox picks it."));
        var pair = new Panel { Width = 190, Height = 34, Margin = new Padding(0, 4, 0, 2) };
        sameBtn = PairBtn("Same Server", 0, () => SetServerMode(1), "Does not launch anything. Switch this on, then press Launch Game: all selected accounts go to one server that has room for them. Click again to switch it off. Ignored if a Server ID is set.");
        randBtn = PairBtn("Random Servers", 97, () => SetServerMode(2), "Does not launch anything. Switch this on, then press Launch Game: every selected account gets its own random server. Click again to switch it off. Ignored if a Server ID is set.");
        pair.Controls.Add(sameBtn); pair.Controls.Add(randBtn);
        flow.Controls.Add(pair);
        flow.Controls.Add(Btn("Join Small Server", () => Run(JoinSmall), "Find the smallest non-empty public server of the game and put all selected accounts on it."));

        flow.Controls.Add(Lbl("Private server link", "A VIP / private server link."));
        flow.Controls.Add(Box(privLink, "Paste a private server link (with privateServerLinkCode) or a roblox.com/share invite link."));
        flow.Controls.Add(Btn("Join Private", () => Run(JoinPrivate), "Send the selected accounts to the private server. Each account needs access to it."));

        flow.Controls.Add(Lbl("Friend's username", "Username of a friend who is playing right now."));
        flow.Controls.Add(Box(friend, "Username of a friend who is in a game right now."));
        flow.Controls.Add(Btn("Join User", () => Run(JoinUser), "Join the server where this friend is playing. Their status must be visible to the first selected account."));
        flow.Controls.Add(Btn("Friends List", OpenFriends, "Open the friends of the selected account with their status and join them in one click. No need to type a username."));

        flow.Controls.Add(Lbl("Delay between launches (sec)", "Pause between accounts when you launch several at once."));
        StyleNum(delay, 0, 120);
        Ui.Hint(delay, "Seconds to wait between launching accounts. A pause helps weak PCs and keeps accounts on one server.");
        flow.Controls.Add(delay);

        flow.Controls.Add(Chk(preventDup, "Close old client on relaunch", "When you launch an account that already has a client from this app, close the old client first.", new Padding(0, 8, 0, 4)));
        flow.Controls.Add(Chk(watchHung, "Close frozen clients", "Close a client that has not responded for about 2 minutes (not checked during the first 3 minutes after launch). It is not started again.", new Padding(0, 0, 0, 4)));
        flow.Controls.Add(Chk(watchDisc, "Close on lost connection", "Close a client whose account has not been in a game for about 3 minutes (kicked, lost connection). Not checked during the first 5 minutes after launch. It is not started again.", new Padding(0, 0, 0, 4)));
        flow.Controls.Add(Chk(lowPrio, "Low priority (except ★)", "Run launched clients at below-normal priority so your main account lags less. Pinned accounts are skipped.", new Padding(0, 0, 0, 4)));
        flow.Controls.Add(Lbl("CPU cores per client (0 = no limit)", "Limit how many CPU cores each client may use."));
        StyleNum(cores, 0, Math.Max(1, Environment.ProcessorCount));
        Ui.Hint(cores, "Limit each client to this many CPU cores. 0 means no limit. Pinned accounts are skipped.");
        flow.Controls.Add(cores);
        flow.Controls.Add(Chk(fpsOn, "Unlock FPS", "Remove the FPS cap of Roblox by writing a client setting. Applies from the next client launch.", new Padding(0, 8, 0, 2)));
        StyleNum(fpsVal, 30, 9999);
        Ui.Hint(fpsVal, "The FPS limit to use when Unlock FPS is on (30 to 9999).");
        flow.Controls.Add(fpsVal);

        flow.Controls.Add(Btn("Tile Windows", ArrangeWindows, "Arrange all open Roblox windows in a grid on the screen."));
        flow.Controls.Add(Btn("Close Selected", CloseSelected, "Close the Roblox clients of the selected accounts."));
        flow.Controls.Add(Btn("Close All Clients", CloseAll, "Close every running Roblox client."));
        flow.Controls.Add(Btn("Refresh Data", () => Run(RefreshInfo), "Reload avatars, Robux balance and online status."));
        flow.Controls.Add(Btn("Verify Cookies", () => Run(CheckCookies), "Check the cookie of every account. Accounts that need a new login turn red."));
    }

    void SyncScroll()
    {
        if (thin == null || flow == null) return;
        thin.Setup(flow.Height, side.ClientSize.Height);
        flow.Top = -thin.Value;
    }

    void ScrollBy(int d)
    {
        if (thin == null) return;
        thin.Value += d;
        flow.Top = -thin.Value;
    }

    // ---------- Custom window title bar ----------

    void BuildTitleBar()
    {
        titleBar.Dock = DockStyle.Top; titleBar.Height = 32; titleBar.BackColor = Theme.TitleBar;
        btnMin = new TitleButton(TitleKind.Min); btnMax = new TitleButton(TitleKind.Max); btnClose = new TitleButton(TitleKind.Close);
        btnMin.Click += (_, _) => WindowState = FormWindowState.Minimized;
        btnMax.Click += (_, _) => ToggleMax();
        btnClose.Click += (_, _) => Close();
        titleBar.Controls.AddRange(new Control[] { btnMin, btnMax, btnClose });
        titleBar.SizeChanged += (_, _) => LayoutTitle();
        LayoutTitle();
        titleBar.Paint += (_, e) =>
        {
            e.Graphics.DrawIcon(smallIcon, new Rectangle(10, 8, 16, 16));
            TextRenderer.DrawText(e.Graphics, "RbxManager", Font, new Point(32, 8), Theme.Text);
        };
        titleBar.MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            if (e.Clicks == 2) { ToggleMax(); return; }
            Native.ReleaseCapture();
            Native.SendMessage(Handle, 0xA1, 2, 0); // WM_NCLBUTTONDOWN, HTCAPTION
        };
    }

    void LayoutTitle()
    {
        btnClose.SetBounds(titleBar.Width - 46, 0, 46, 32);
        btnMax.SetBounds(titleBar.Width - 92, 0, 46, 32);
        btnMin.SetBounds(titleBar.Width - 138, 0, 46, 32);
    }

    void SetMaxBounds()
    {
        var sc = Screen.FromRectangle(Bounds);
        var wa = sc.WorkingArea;
        MaximizedBounds = new Rectangle(wa.X - sc.Bounds.X, wa.Y - sc.Bounds.Y, wa.Width, wa.Height);
    }

    void ToggleMax()
    {
        if (WindowState == FormWindowState.Maximized) WindowState = FormWindowState.Normal;
        else { SetMaxBounds(); WindowState = FormWindowState.Maximized; }
    }

    void ApplyState()
    {
        bool max = WindowState == FormWindowState.Maximized;
        Padding = max ? Padding.Empty : new Padding(ResizeBorder);
        if (btnMax != null) { btnMax.Maximized = max; btnMax.Invalidate(); }
    }

    static void DarkScroll(Control c)
    {
        void Apply()
        {
            try
            {
                Native.SetWindowTheme(c.Handle, "DarkMode_Explorer", null);
                foreach (var sb in c.Controls.OfType<ScrollBar>()) Native.SetWindowTheme(sb.Handle, "DarkMode_Explorer", null);
            }
            catch { }
        }
        if (c.IsHandleCreated) Apply(); else c.HandleCreated += (_, _) => Apply();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.Style |= 0x20000 | 0x80000; // WS_MINIMIZEBOX | WS_SYSMENU: minimize by clicking the taskbar button
            return cp;
        }
    }

    // ---------- Resizing: drag a window edge or corner ----------
    // The window has no system frame, so resizing is done by hand. Grab zone: ResizeBorder pixels along the edge.
    int resizeDir; Point resizeStart; Rectangle resizeBounds;

    // Which edge/corner is under the point (form client coordinates): 10 left, 11 right, 12 top, 13 top-left, 14 top-right, 15 bottom, 16 bottom-left, 17 bottom-right; 0 if not on an edge
    int EdgeAt(Point p)
    {
        const int g = ResizeBorder;
        bool l = p.X < g, r = p.X >= ClientSize.Width - g, t = p.Y < g, b = p.Y >= ClientSize.Height - g;
        return t && l ? 13 : t && r ? 14 : b && l ? 16 : b && r ? 17 : l ? 10 : r ? 11 : t ? 12 : b ? 15 : 0;
    }

    static Cursor EdgeCursor(int ht) => ht switch
    {
        10 or 11 => Cursors.SizeWE, 12 or 15 => Cursors.SizeNS, 13 or 17 => Cursors.SizeNWSE, 14 or 16 => Cursors.SizeNESW, _ => Cursors.Default
    };

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || WindowState != FormWindowState.Normal) return;
        int ht = EdgeAt(e.Location);
        if (ht == 0) return;
        resizeDir = ht; resizeStart = Cursor.Position; resizeBounds = Bounds; Capture = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (resizeDir == 0) return;
        int dx = Cursor.Position.X - resizeStart.X, dy = Cursor.Position.Y - resizeStart.Y;
        var o = resizeBounds;
        int x = o.X, y = o.Y, w = o.Width, h = o.Height;
        if (resizeDir is 10 or 13 or 16) { w = Math.Max(MinimumSize.Width, o.Width - dx); x = o.Right - w; }
        if (resizeDir is 11 or 14 or 17) w = Math.Max(MinimumSize.Width, o.Width + dx);
        if (resizeDir is 12 or 13 or 14) { h = Math.Max(MinimumSize.Height, o.Height - dy); y = o.Bottom - h; }
        if (resizeDir is 15 or 16 or 17) h = Math.Max(MinimumSize.Height, o.Height + dy);
        SetBounds(x, y, w, h);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (resizeDir != 0) { resizeDir = 0; Capture = false; }
    }

    protected override void WndProc(ref Message m)
    {
        // WM_SETCURSOR: resize arrow at the window edge
        if (m.Msg == 0x20 && WindowState == FormWindowState.Normal && (m.LParam.ToInt64() & 0xFFFF) == 1) // HTCLIENT
        {
            int ht = resizeDir != 0 ? resizeDir : EdgeAt(PointToClient(Cursor.Position));
            if (ht != 0) { Cursor.Current = EdgeCursor(ht); m.Result = (IntPtr)1; return; }
        }
        base.WndProc(ref m);
    }

    static void StyleNum(NumericUpDown n, int min, int max)
    {
        n.Width = 190; n.Minimum = min; n.Maximum = max; n.BackColor = Theme.Ctl; n.ForeColor = Theme.Text; n.BorderStyle = BorderStyle.FixedSingle;
    }

    Button Btn(string t, Action a, string tip = null)
    {
        var b = new Button { Text = t, Width = 190, Height = 28, FlatStyle = FlatStyle.Flat, BackColor = Theme.Ctl, ForeColor = Theme.Text, Margin = new Padding(0, 4, 0, 2) };
        b.FlatAppearance.BorderColor = Theme.Border; b.Click += (_, _) => a();
        if (tip != null) Ui.Hint(b, tip);
        return b;
    }

    Button PairBtn(string t, int x, Action a, string tip)
    {
        var b = new Button { Text = t, Width = 93, Height = 28, Left = x, Top = 0, FlatStyle = FlatStyle.Flat, BackColor = Theme.Ctl, ForeColor = Theme.Text, Font = new Font("Segoe UI", 8.5f) };
        b.FlatAppearance.BorderColor = Theme.Border; b.Click += (_, _) => a();
        Ui.Hint(b, tip);
        return b;
    }

    // The game the account is playing right now: the name from its Roblox status, else the name of its Place ID
    string GameText(Account a)
    {
        if (!string.IsNullOrEmpty(a.CurrentGame)) return a.CurrentGame;
        if (!string.IsNullOrEmpty(a.CurrentPlace))
            return placeNames.TryGetValue(a.CurrentPlace, out var n) && !string.IsNullOrEmpty(n) ? n : a.CurrentPlace;
        return a.Status == "In Game" ? "In a game" : "—";
    }

    // Statuses and current games from a presence answer. pr == null: the request failed
    void ApplyPresence(Dictionary<long, Pres> pr, bool keepOnFail)
    {
        foreach (var a in accounts)
        {
            if (a.UserId == 0) { a.Status = "Cookie invalid"; a.CurrentGame = ""; continue; }
            if (pr == null) { if (!keepOnFail) { a.Status = "—"; a.CurrentGame = ""; } continue; }
            if (pr.TryGetValue(a.UserId, out var p))
            {
                a.Status = PresName(p.Type);
                bool inGame = p.Type == 2;
                a.CurrentGame = inGame ? p.Location ?? "" : "";
                // Roblox does not always tell the place: fall back to the game this app launched the account into
                a.CurrentPlace = !inGame ? "" : p.PlaceId != 0 ? p.PlaceId.ToString() : a.LaunchPlace ?? "";
            }
            else { a.Status = "—"; a.CurrentGame = ""; a.CurrentPlace = ""; }
        }
        ResolveNames();
    }

    // For accounts that are in a game but whose status came without the game: ask again with the account's own cookie (it sees more)
    async Task EnrichPresence(Dictionary<long, Pres> pr)
    {
        foreach (var a in accounts.Where(x => x.UserId != 0 && x.Valid).ToList())
        {
            if (!pr.TryGetValue(a.UserId, out var p) || p.Type != 2 || !string.IsNullOrEmpty(p.Location) || p.PlaceId != 0) continue;
            var own = await Roblox.Presence(a.Cookie, new List<long> { a.UserId });
            if (own != null && own.TryGetValue(a.UserId, out var q)) pr[a.UserId] = q;
        }
    }

    bool resolving;

    // Game names for the Place IDs shown in the table (looked up once, then remembered)
    async void ResolveNames()
    {
        if (resolving) return;
        var need = accounts.Select(a => a.CurrentPlace).Where(id => !string.IsNullOrEmpty(id) && !placeNames.ContainsKey(id)).Distinct().ToList();
        var ck = accounts.FirstOrDefault(a => a.Valid && !string.IsNullOrEmpty(a.Cookie))?.Cookie;
        if (need.Count == 0 || ck == null) return;
        resolving = true;
        try
        {
            var names = await Roblox.PlaceNames(ck, need);
            foreach (var id in need) placeNames[id] = names.TryGetValue(id, out var n) ? n : "";   // "" = not found, do not ask again
            UpdateStatusCells();
        }
        catch { }
        finally { resolving = false; }
    }

    // Updates only the Status and Game cells, so the table does not jump while it refreshes by itself
    void UpdateStatusCells()
    {
        foreach (DataGridViewRow r in grid.Rows)
            if (r.Tag is Account a) { r.Cells[4].Value = StatusText(a); r.Cells[5].Value = GameText(a); }
    }

    bool polling;

    // Every 15 seconds: who is in which game (one light request), so "In Game" appears without pressing Refresh
    async void PollStatus()
    {
        if (polling || refreshing || accounts.Count == 0) return;
        polling = true;
        try
        {
            var ids = accounts.Where(a => a.UserId != 0).Select(a => a.UserId).ToList();
            Dictionary<long, Pres> pr = null;
            foreach (var a in accounts.Where(a => a.UserId != 0 && a.Valid).ToList())
            {
                pr = await Roblox.PresenceAll(a.Cookie, ids);
                if (pr != null) break;
            }
            if (pr != null) { await EnrichPresence(pr); ApplyPresence(pr, true); }
            UpdateStatusCells();
        }
        catch { }
        finally { polling = false; }
    }

    Label Lbl(string t, string tip = null)
    {
        var l = new MutedLabel { Text = t, AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(0, 8, 0, 2) };
        if (tip != null) Ui.Hint(l, tip);
        return l;
    }

    TextBox Box(TextBox b, string tip = null)
    {
        b.Width = 190; b.BackColor = Theme.Ctl; b.ForeColor = Theme.Text; b.BorderStyle = BorderStyle.FixedSingle;
        if (tip != null) Ui.Hint(b, tip);
        return b;
    }

    static CheckBox Chk(CheckBox c, string text, string tip, Padding margin)
    {
        c.Text = text; c.AutoSize = true; c.Margin = margin;
        Ui.Hint(c, tip);
        return c;
    }

    async void Run(Func<Task> f)
    {
        try { await f(); }
        catch (Exception ex) { status.Text = "Error: " + ex.Message; }
    }

    // ---------- Table ----------

    List<Account> SelectedAccounts() =>
        grid.SelectedRows.Cast<DataGridViewRow>().OrderBy(r => r.Index).Select(r => r.Tag as Account).Where(a => a != null).ToList();
    Account Current => SelectedAccounts().FirstOrDefault();

    static string PresName(int t) => t switch { 0 => "Offline", 1 => "Online", 2 => "In Game", 3 => "In Studio", _ => "—" };
    static string StatusText(Account a) => (IsAlive(a.Pid) ? "▶ " : "") + a.Status;

    void Refresh2()
    {
        var selected = SelectedAccounts().ToHashSet();
        var q = search.Text.Trim();

        grid.Rows.Clear();
        foreach (var a in Ordered())
        {
            if (q.Length > 0 && !(a.Username + " " + a.Description + " " + a.Tags).Contains(q, StringComparison.OrdinalIgnoreCase)) continue;
            avatars.TryGetValue(a.UserId, out var img);
            int i = grid.Rows.Add(img, (a.Pinned ? "★ " : "") + a.Username, a.Tags, a.Robux, StatusText(a), GameText(a), a.LastUsed ?? DateTime.MinValue, a.Description);
            var row = grid.Rows[i];
            row.Tag = a;
            if (a.LastUsed.HasValue)
            {
                double days = (DateTime.Now - a.LastUsed.Value).TotalDays;
                if (days >= 20)
                {
                    double k = Math.Clamp((days - 20) / 40.0, 0, 1); // 20 days: yellow, 60+: red
                    row.Cells[6].Style.ForeColor = Color.FromArgb(255, (int)(200 - 120 * k), (int)(60 + 20 * k));
                }
            }
            if (!a.Valid) row.DefaultCellStyle.ForeColor = Color.FromArgb(255, 120, 120);
        }
        foreach (DataGridViewColumn c in grid.Columns) c.HeaderCell.SortGlyphDirection = SortOrder.None;
        if (sortCol > 0) grid.Columns[sortCol].HeaderCell.SortGlyphDirection = sortAsc ? SortOrder.Ascending : SortOrder.Descending;
        grid.ClearSelection();
        foreach (DataGridViewRow r in grid.Rows) if (r.Tag is Account a && selected.Contains(a)) r.Selected = true;
        status.Text = "Accounts: " + accounts.Count;
    }

    // ---------- Accounts ----------

    static string CleanCookie(string s)
    {
        s = (s ?? "").Trim();
        int i = s.IndexOf("_|WARNING");
        if (i >= 0) s = s.Substring(i);
        int sp = s.IndexOfAny(new[] { ' ', '\t', ';', '"', '\'' });
        if (sp > 0) s = s.Substring(0, sp);
        return s;
    }

    async Task<bool> TryAdd(string raw)
    {
        var cookie = CleanCookie(raw);
        if (cookie.Length < 50) return false;
        if (accounts.Any(a => a.Cookie == cookie)) return false;
        var inf = await Roblox.Info(cookie);
        if (inf == null) return false;
        if (accounts.Any(a => a.UserId == inf.Value.id)) return false;
        accounts.Add(new Account { Username = inf.Value.name, UserId = inf.Value.id, Cookie = cookie });
        return true;
    }

    async Task AddAccount()
    {
        var c = Dlg.Input(this, "Add Account", "Paste the .ROBLOSECURITY cookie of your account:", true);
        if (string.IsNullOrWhiteSpace(c)) return;
        status.Text = "Checking cookie…";
        if (!await TryAdd(c)) { status.Text = "Cookie is invalid or the account is already added"; return; }
        Store.Save(accounts); Refresh2();
        status.Text = "Added: " + accounts.Last().Username;
        await RefreshInfo();
    }

    async Task ImportCookies()
    {
        using var ofd = new OpenFileDialog { Filter = "Text files|*.txt;*.csv|All files|*.*", Title = "File with cookies (one per line)" };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;
        var lines = File.ReadAllLines(ofd.FileName).Where(l => l.Contains("_|WARNING") || l.Trim().Length > 80).ToList();
        int added = 0, n = 0;
        foreach (var l in lines)
        {
            n++; status.Text = $"Importing {n}/{lines.Count}…";
            try { if (await TryAdd(l)) added++; } catch { }
        }
        Store.Save(accounts); Refresh2();
        status.Text = $"Imported: {added} of {lines.Count}";
        await RefreshInfo();
    }

    void ExportCookies()
    {
        var list = SelectedAccounts();
        if (list.Count == 0) list = accounts.ToList();
        if (list.Count == 0) return;
        if (MessageBox.Show("Cookies will be saved to the file as PLAIN TEXT. Anyone who gets the file can log in to these accounts.\nConsider Export Backup instead.\nContinue?",
            "Export Cookies", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        using var sfd = new SaveFileDialog { Filter = "Text|*.txt", FileName = "cookies.txt" };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;
        File.WriteAllLines(sfd.FileName, list.Select(a => a.Cookie));
        status.Text = "Exported: " + list.Count;
    }

    void ExportBackup()
    {
        if (accounts.Count == 0) { status.Text = "No accounts to back up"; return; }
        var p1 = Dlg.Input(this, "Export Backup", "Choose a password for the backup:", true);
        if (string.IsNullOrEmpty(p1)) return;
        var p2 = Dlg.Input(this, "Export Backup", "Repeat the password:", true);
        if (p1 != p2) { status.Text = "Passwords do not match"; return; }
        using var sfd = new SaveFileDialog { Filter = "RbxManager backup|*.amb", FileName = "accounts-backup.amb" };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;
        File.WriteAllBytes(sfd.FileName, Backup.Encrypt(accounts, p1));
        status.Text = "Backup saved: " + accounts.Count + " accounts. The password cannot be recovered!";
    }

    void ImportBackup()
    {
        using var ofd = new OpenFileDialog { Filter = "RbxManager backup|*.amb;*.ramb|All files|*.*" };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;
        var pw = Dlg.Input(this, "Import Backup", "Backup password:", true);
        if (pw == null) return;
        List<Account> imported;
        try { imported = Backup.Decrypt(File.ReadAllBytes(ofd.FileName), pw); }
        catch (System.Security.Cryptography.CryptographicException) { status.Text = "Wrong password or damaged file"; return; }
        catch (InvalidDataException ex) { status.Text = ex.Message; return; }
        int added = 0;
        foreach (var a in imported)
        {
            if (string.IsNullOrEmpty(a.Cookie)) continue;
            if (accounts.Any(x => x.Cookie == a.Cookie || (a.UserId != 0 && x.UserId == a.UserId))) continue;
            accounts.Add(a); added++;
        }
        Store.Save(accounts); Refresh2();
        status.Text = $"Restored from backup: {added} of {imported.Count}";
    }

    void RemoveSelected()
    {
        var list = SelectedAccounts(); if (list.Count == 0) return;
        if (MessageBox.Show($"Delete {list.Count} account(s)?", "Delete", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        foreach (var a in list) accounts.Remove(a);
        Store.Save(accounts); Refresh2();
    }

    void EditField(string mode)
    {
        var list = SelectedAccounts(); if (list.Count == 0) { status.Text = "Select an account"; return; }
        var (title, label, initial) = mode switch
        {
            "desc" => ("Edit Description", "Description:", list[0].Description),
            _ => ("Edit Tags", "Tags, comma separated:", list[0].Tags)
        };
        var v = Dlg.Input(this, title, label, false, initial);
        if (v == null) return;
        foreach (var a in list)
        {
            if (mode == "desc") a.Description = v;
            else a.Tags = v.Trim();
        }
        Store.Save(accounts); Refresh2();
    }

    void TogglePin()
    {
        var list = SelectedAccounts(); if (list.Count == 0) { status.Text = "Select an account"; return; }
        bool pin = list.Any(a => !a.Pinned);
        foreach (var a in list) a.Pinned = pin;
        Store.Save(accounts); Refresh2();
    }


    void CopyName()
    {
        var a = Current; if (a == null) return;
        try { Clipboard.SetText(a.Username); status.Text = "Copied: " + a.Username; } catch { }
    }



    IEnumerable<Account> Ordered()
    {
        if (sortCol < 0) return accounts.OrderByDescending(x => x.Pinned); // manual order, pinned on top
        Func<Account, IComparable> key = sortCol switch
        {
            1 => a => (IComparable)a.Username.ToLowerInvariant(),
            2 => a => (IComparable)a.Tags.ToLowerInvariant(),
            3 => a => (IComparable)a.Robux,
            4 => a => (IComparable)a.Status,
            5 => a => (IComparable)GameText(a),
            6 => a => (IComparable)(a.LastUsed ?? DateTime.MinValue),
            _ => a => (IComparable)a.Description.ToLowerInvariant()
        };
        return sortAsc ? accounts.OrderBy(key) : accounts.OrderByDescending(key);
    }

    // Rows were dropped on another row: place them before or after it and remember the order
    void MoveRows(DragEventArgs e)
    {
        var moving = (e.Data.GetData(typeof(Account[])) as Account[])?.ToList();
        if (moving == null || moving.Count == 0) return;
        var pt = grid.PointToClient(new Point(e.X, e.Y));
        var hit = grid.HitTest(pt.X, pt.Y);
        if (hit.RowIndex < 0 || grid.Rows[hit.RowIndex].Tag is not Account target || moving.Contains(target)) return;
        bool after = pt.Y > grid.GetRowDisplayRectangle(hit.RowIndex, true).Top + grid.Rows[hit.RowIndex].Height / 2;
        foreach (var a in moving) accounts.Remove(a);
        accounts.InsertRange(accounts.IndexOf(target) + (after ? 1 : 0), moving);
        sortCol = -1;
        Store.Save(accounts); Refresh2();
        status.Text = "Order changed";
    }

    // ---------- Games and servers ----------

    void OpenGames(bool recent)
    {
        var f = new GamesForm(cfg, recent,
            usePlace: p => { placeId.Text = p; jobId.Text = ""; },
            launch: async p =>
            {
                placeId.Text = p; jobId.Text = "";
                var list = SelectedAccounts();
                if (list.Count == 0) { status.Text = "Select an account in the main window"; return; }
                await LaunchAccounts(list, p, "");
            },
            addFav: (p, n) =>
            {
                if (cfg.Favorites.Any(x => x.PlaceId == p)) return;
                cfg.Favorites.Add(new Fav { Name = n, PlaceId = p });
                cfg.Save(); RefreshFavs();
            },
            cookie: () => (SelectedAccounts().FirstOrDefault(a => a.Valid) ?? accounts.FirstOrDefault(a => a.Valid))?.Cookie,
            names: placeNames);
        f.Show(this);
    }

    // ---------- Compact mode and friends ----------

    void UpdateToggles()
    {
        if (compactItem != null) compactItem.Text = "Compact Mode: " + (cfg.Compact ? "On" : "Off");
    }

    // Compact mode: hide the side panel and keep only the account list
    void SetCompact(bool on)
    {
        if (side == null) return;
        bool normal = WindowState == FormWindowState.Normal;
        int w = side.Width;
        if (on == !side.Visible) { cfg.Compact = on; UpdateToggles(); return; }
        cfg.Compact = on;
        if (on)
        {
            side.Visible = false;
            MinimumSize = new Size(CompactMinW, 460);
            if (normal) Width = Math.Max(CompactMinW, Width - w);
        }
        else
        {
            side.Visible = true;
            MinimumSize = new Size(FullMinW, 460);
            if (normal) Width = Math.Max(FullMinW, Width + w);
        }
        UpdateToggles();
        SyncScroll();
        cfg.Save();
    }

    void OpenFriends()
    {
        var valid = accounts.Where(a => a.Valid && a.UserId != 0).ToList();
        if (valid.Count == 0) { status.Text = "No accounts with a valid cookie"; return; }
        var cur = SelectedAccounts().FirstOrDefault(a => valid.Contains(a)) ?? valid[0];
        var f = new FriendsForm(valid, cur, async (acc, place, job) =>
        {
            var list = SelectedAccounts();
            if (list.Count == 0) list = new List<Account> { acc };
            await LaunchAccounts(list, place, job);
        });
        f.Show(this);
    }

    void OpenServers()
    {
        var f = new ServerListForm(placeId.Text.Trim(),
            cookie: () => (SelectedAccounts().FirstOrDefault(a => a.Valid) ?? accounts.FirstOrDefault(a => a.Valid))?.Cookie,
            join: async (place, job) =>
            {
                var list = SelectedAccounts();
                if (list.Count == 0) { status.Text = "Select an account in the main window"; return; }
                placeId.Text = place;
                await LaunchAccounts(list, place, job);
            });
        f.Show(this);
    }

    void AddRecent(string place)
    {
        var old = cfg.Recent.FirstOrDefault(r => r.PlaceId == place);
        string name = old?.Name;
        if (string.IsNullOrEmpty(name)) placeNames.TryGetValue(place, out name);
        if (string.IsNullOrEmpty(name)) name = cfg.Favorites.FirstOrDefault(f => f.PlaceId == place)?.Name ?? "";
        cfg.Recent.RemoveAll(r => r.PlaceId == place);
        cfg.Recent.Insert(0, new RecentGame { PlaceId = place, Name = name, Time = DateTime.Now });
        if (cfg.Recent.Count > 30) cfg.Recent.RemoveRange(30, cfg.Recent.Count - 30);
        cfg.Save();
    }

    void ApplyTheme(Dictionary<string, Color> neu)
    {
        ThemeApply.Apply(neu, ctx);
        UpdateModeButtons();
        cfg.ThemeColors = neu.ToDictionary(k => k.Key, v => v.Value.ToArgb());
        cfg.Save();
    }

    void OpenTheme() => new ThemeForm(cfg, ApplyTheme).Show(this);
    void OpenNotify() => new NotifyForm(cfg).ShowDialog(this);

    static string LastText(DateTime t)
    {
        if (t == DateTime.MinValue) return "—";
        double d = (DateTime.Now - t).TotalDays;
        string s = d < 1 ? "today" : $"{(int)d} d ago";
        return d >= 20 ? "● " + s : s;
    }

    void ApplyFps()
    {
        bool ok = Fps.Apply(fpsOn.Checked ? (int)fpsVal.Value : (int?)null);
        status.Text = !fpsOn.Checked ? "FPS unlock is off"
            : ok ? $"FPS limit {fpsVal.Value} saved, applies from the next client launch"
            : "Could not save: Roblox not found (official Roblox is required)";
    }

    // ---------- Favorite games ----------

    void RefreshFavs()
    {
        favCombo.Items.Clear();
        foreach (var f in cfg.Favorites) favCombo.Items.Add(f);
    }

    void AddFavorite()
    {
        var p = placeId.Text.Trim();
        if (p.Length == 0 || !p.All(char.IsDigit)) { status.Text = "Enter a numeric Game ID first"; return; }
        var name = Dlg.Input(this, "Favorites", "Game name:", false);
        if (string.IsNullOrWhiteSpace(name)) return;
        cfg.Favorites.Add(new Fav { Name = name.Trim(), PlaceId = p });
        cfg.Save(); RefreshFavs();
        favCombo.SelectedIndex = favCombo.Items.Count - 1;
        status.Text = "Game added to favorites";
    }

    void RemoveFavorite()
    {
        if (favCombo.SelectedItem is not Fav f) { status.Text = "Select a game in the list"; return; }
        cfg.Favorites.Remove(f); cfg.Save(); RefreshFavs();
        status.Text = "Removed from favorites";
    }

    async Task JoinFavorite()
    {
        if (favCombo.SelectedItem is not Fav f) { status.Text = "Select a game in the list"; return; }
        var list = SelectedAccounts();
        if (list.Count == 0) { status.Text = "Select an account"; return; }
        placeId.Text = f.PlaceId;
        await LaunchAccounts(list, f.PlaceId, "");
    }

    // ---------- Account data ----------

    async Task RefreshInfo()
    {
        if (refreshing || accounts.Count == 0) return;
        refreshing = true;
        try
        {
            status.Text = "Refreshing data…";
            bool changed = false;
            foreach (var a in accounts.ToList())
            {
                if (a.UserId == 0)
                {
                    (string name, long id)? inf;
                    try { inf = await Roblox.Info(a.Cookie); } catch { continue; }
                    if (inf == null) { if (a.Valid) Notify.Send("cookie", $"🔑 {a.Username}: cookie is no longer valid, sign in again"); a.Valid = false; a.Status = "Cookie invalid"; continue; }
                    a.UserId = inf.Value.id; a.Username = inf.Value.name; a.Valid = true; changed = true;
                }
                a.Robux = await Roblox.Robux(a.Cookie, a.UserId);
            }
            if (changed) Store.Save(accounts);

            var need = accounts.Where(a => a.UserId != 0 && !avatars.ContainsKey(a.UserId)).Select(a => a.UserId).Distinct().ToList();
            if (need.Count > 0) foreach (var kv in await Roblox.Headshots(need)) avatars[kv.Key] = kv.Value;

            var ids = accounts.Where(a => a.UserId != 0).Select(a => a.UserId).ToList();
            Dictionary<long, Pres> pr = null;
            foreach (var a in accounts)
            {
                if (a.UserId == 0) continue;
                pr = await Roblox.PresenceAll(a.Cookie, ids);
                if (pr != null) break;
            }
            if (pr != null) await EnrichPresence(pr);
            ApplyPresence(pr, false);
            Refresh2();
            status.Text = "Data refreshed";
        }
        finally { refreshing = false; }
    }

    async Task CheckCookies()
    {
        if (accounts.Count == 0) return;
        int bad = 0, n = 0, unknown = 0;
        foreach (var a in accounts.ToList())
        {
            status.Text = $"Checking cookies {++n}/{accounts.Count}…";
            try
            {
                var inf = await Roblox.Info(a.Cookie);
                if (inf == null) { if (a.Valid) Notify.Send("cookie", $"🔑 {a.Username}: cookie is no longer valid, sign in again"); a.Valid = false; a.Status = "Cookie invalid"; bad++; }
                else
                {
                    a.Valid = true;
                    if (a.UserId == 0) { a.UserId = inf.Value.id; a.Username = inf.Value.name; }
                }
            }
            catch { unknown++; }
        }
        Store.Save(accounts); Refresh2();
        status.Text = bad == 0 && unknown == 0 ? "All cookies are valid"
            : $"Invalid: {bad}" + (unknown > 0 ? $", could not check: {unknown}" : "") + (bad > 0 ? " (red rows)" : "");
    }

    // ---------- Launching and processes ----------

    static HashSet<int> RobloxPids() => Process.GetProcessesByName("RobloxPlayerBeta").Select(p => p.Id).ToHashSet();

    static bool IsAlive(int pid)
    {
        if (pid <= 0) return false;
        try { using var p = Process.GetProcessById(pid); return !p.HasExited && p.ProcessName.StartsWith("RobloxPlayer"); }
        catch { return false; }
    }

    // Finds the client that was just started: a new Roblox process. The command line (browserTrackerId) confirms that it is ours
    async Task<int> Track(HashSet<int> before, string tracker)
    {
        for (int i = 0; i < 90; i++)
        {
            await Task.Delay(1000);
            var owned = accounts.Select(x => x.Pid).ToHashSet();
            foreach (var pid in RobloxPids().Except(before).Except(owned))
            {
                var m = await Task.Run(() => Procs.Match(pid, tracker));
                if (m != false) return pid;     // ours, or it cannot be checked
            }
        }
        return 0;
    }

    // Low priority and core limit (pinned ★ accounts are left alone)
    void Tune(int pid)
    {
        if (pid <= 0) return;
        try
        {
            using var p = Process.GetProcessById(pid);
            if (lowPrio.Checked) p.PriorityClass = ProcessPriorityClass.BelowNormal;
            int c = (int)cores.Value, total = Environment.ProcessorCount;
            if (c > 0 && c < total)
            {
                long mask = 0; int start = (tuned++ * c) % total;
                for (int k = 0; k < c; k++) mask |= 1L << ((start + k) % total);
                p.ProcessorAffinity = (IntPtr)mask;
            }
        }
        catch { }
    }

    async Task<bool> LaunchOne(Account a, string place, string job, string link = null)
    {
        // do not let a second client of the same account open
        if (preventDup.Checked && IsAlive(a.Pid)) { CloseAccount(a, "closed (replaced by a new launch of the same account)"); await Task.Delay(1500); }
        if (fpsOn.Checked) Fps.Apply((int)fpsVal.Value);

        var before = RobloxPids();
        var tracker = Random.Shared.NextInt64(100000000000, 175000000000);
        if (!await Roblox.Launch(a.Cookie, place, job, link, tracker)) return false;
        a.Tracker = tracker.ToString();
        a.WantRunning = true; a.Pid = 0; a.OutOfGame = 0; a.LaunchPlace = place;
        a.LastUsed = DateTime.Now;
        Store.Save(accounts);
        a.Pid = await Track(before, a.Tracker);
        if (a.Pid > 0 && !a.Pinned && (lowPrio.Checked || cores.Value > 0)) Tune(a.Pid);
        return true;
    }

    record Target(Account A, string Place, string Job, string Link);

    // Every account goes to the game from the Game ID / Server ID fields
    List<Target> BuildTargets(List<Account> list, out string error)
    {
        error = null;
        var gp = placeId.Text.Trim(); var gj = jobId.Text.Trim();
        if (gp.Length == 0 || !gp.All(char.IsDigit)) { error = "Enter a numeric Game ID"; return null; }
        return list.Select(a => new Target(a, gp, gj, null)).ToList();
    }

    async Task LaunchAccounts(List<Account> list, string place, string job, string link = null)
        => await LaunchTargets(list.Select(a => new Target(a, place, job, link)).ToList());

    async Task LaunchTargets(List<Target> targets)
    {
        var recorded = new HashSet<string>(); int okCount = 0;
        for (int i = 0; i < targets.Count; i++)
        {
            var t = targets[i]; var a = t.A;
            var what = $"place {t.Place}" + (string.IsNullOrEmpty(t.Job) ? "" : " job " + t.Job) + (string.IsNullOrEmpty(t.Link) ? "" : " (private)");
            status.Text = $"Launching {a.Username} ({i + 1}/{targets.Count})…";
            bool ok;
            try { ok = await LaunchOne(a, t.Place, t.Job, t.Link); }
            catch (Exception ex) { status.Text = "Error: " + ex.Message; Log.Write($"{a.Username}: {what}: error {ex.Message}"); Notify.Send("problem", $"❌ {a.Username}: launch error"); return; }
            Log.Write($"{a.Username}: {what}: " + (ok ? "launched" : "could not get a login ticket"));
            if (!ok) { status.Text = $"{a.Username}: could not get a login ticket (cookie expired?)"; Notify.Send("problem", $"❌ {a.Username}: could not launch (cookie expired?)"); continue; }
            okCount++;
            if (recorded.Add(t.Place)) AddRecent(t.Place);
            Refresh2();
            if (i < targets.Count - 1) await Task.Delay((int)delay.Value * 1000);
        }
        status.Text = "Launch finished" + (pendingNote != null ? " – " + pendingNote : "");
        pendingNote = null;
        var places = targets.Select(x => x.Place).Distinct().ToList();
        if (okCount > 0) Notify.Send("launch", $"✅ Accounts launched: {okCount} of {targets.Count}" + (places.Count == 1 ? $" (game {places[0]})" : ""));
    }

    // Picks servers for accounts without a Server ID: same = one shared server per game, otherwise a random one each
    readonly Dictionary<string, (DateTime at, List<Srv> list)> serverCache = new();
    string pendingNote;

    // Server list with a short cache, so pressing several launch buttons in a row does not trigger Roblox rate limits
    async Task<List<Srv>> GetServers(string place, string cookie, bool smallFirst, int pages)
    {
        var key = place + "|" + smallFirst + "|" + pages;
        if (serverCache.TryGetValue(key, out var hit) && (DateTime.Now - hit.at).TotalSeconds < 30) return hit.list;
        var list = await Roblox.Servers(place, smallFirst, pages, true, cookie);
        if (list != null && list.Count > 0) serverCache[key] = (DateTime.Now, list);
        return list;
    }

    // Picks servers for accounts without a Server ID: same = one shared server per game, otherwise a random one each.
    // If no server has room for everyone, the best one is used anyway and Roblox admits as many accounts as fit.
    async Task<bool> AssignServers(List<Target> targets, bool same)
    {
        var groups = targets.Select((t, i) => (t, i))
            .Where(x => string.IsNullOrEmpty(x.t.Job) && string.IsNullOrEmpty(x.t.Link))
            .GroupBy(x => x.t.Place).ToList();
        foreach (var g in groups)
        {
            var idx = g.Select(x => x.i).ToList();
            int need = idx.Count;
            var cookie = targets[idx[0]].A.Cookie;
            status.Text = "Getting the server list…";
            var busy = await GetServers(g.Key, cookie, false, 3);   // fullest servers first
            var quiet = await GetServers(g.Key, cookie, true, 1);   // emptiest servers first
            var all = (busy ?? new List<Srv>()).Concat(quiet ?? new List<Srv>()).GroupBy(s => s.Id).Select(x => x.First()).ToList();
            if (all.Count == 0)
            {
                status.Text = $"Could not get the server list for game {g.Key} ({(string.IsNullOrEmpty(Roblox.LastServersError) ? "no servers returned" : Roblox.LastServersError)})";
                return false;
            }
            if (same)
            {
                // Servers change while accounts are being launched one after another, so keep a buffer of free slots:
                // comfortable room first (and not an empty server), then less room, then the server with the most free slots
                Func<Srv, int> free = x => x.Max - x.Playing;
                var tiers = all.Where(x => x.Playing > 0 && free(x) >= need + 3).OrderBy(_ => Random.Shared.Next())
                    .Concat(all.Where(x => free(x) >= need + 3).OrderBy(_ => Random.Shared.Next()))
                    .Concat(all.Where(x => free(x) >= need + 1).OrderBy(_ => Random.Shared.Next()))
                    .Concat(all.Where(x => free(x) >= need).OrderBy(_ => Random.Shared.Next()));
                var fit = tiers.FirstOrDefault();
                if (fit == null)
                {
                    fit = all.OrderByDescending(x => free(x)).First();
                    pendingNote = $"only {Math.Max(0, free(fit))} free slot(s) on the best server, the other accounts will be refused by Roblox";
                    Log.Write($"Same Server: game {g.Key}, {need} accounts but {Math.Max(0, free(fit))} free slot(s) on server {fit.Id}");
                }
                foreach (var i in idx) targets[i] = targets[i] with { Job = fit.Id };
            }
            else
            {
                var pool = all.Where(x => x.Playing < x.Max - 1).OrderBy(_ => Random.Shared.Next()).ToList();
                if (pool.Count == 0) pool = all.OrderByDescending(x => x.Max - x.Playing).ToList();
                for (int k = 0; k < idx.Count; k++) targets[idx[k]] = targets[idx[k]] with { Job = pool[k % pool.Count].Id };
            }
        }
        return true;
    }

    void SetServerMode(int m)
    {
        serverMode = serverMode == m ? 0 : m;
        cfg.ServerMode = serverMode;
        UpdateModeButtons();
        status.Text = serverMode == 1 ? "Same Server is on: Launch Game puts all selected accounts on one server"
            : serverMode == 2 ? "Random Servers is on: Launch Game gives each account its own server"
            : "Server choice is off: Launch Game uses the Server ID field, or Roblox picks the server";
    }

    void UpdateModeButtons()
    {
        if (sameBtn == null || randBtn == null) return;
        sameBtn.BackColor = serverMode == 1 ? Theme.Sel : Theme.Ctl;
        randBtn.BackColor = serverMode == 2 ? Theme.Sel : Theme.Ctl;
    }

    async Task JoinPlace()
    {
        var list = SelectedAccounts();
        if (list.Count == 0) { status.Text = "Select an account"; return; }
        var targets = BuildTargets(list, out var err);
        if (targets == null) { status.Text = err; return; }
        // the server mode only applies to accounts without a Server ID
        if (serverMode != 0 && !await AssignServers(targets, serverMode == 1)) return;
        await LaunchTargets(targets);
    }

    // All selected accounts on the smallest non-empty public server of the game
    async Task JoinSmall()
    {
        var list = SelectedAccounts();
        if (list.Count == 0) { status.Text = "Select an account"; return; }
        var targets = BuildTargets(list, out var err);
        if (targets == null) { status.Text = err; return; }

        var groups = targets.Select((t, i) => (t, i))
            .Where(x => string.IsNullOrEmpty(x.t.Job) && string.IsNullOrEmpty(x.t.Link))
            .GroupBy(x => x.t.Place).ToList();
        foreach (var g in groups)
        {
            var idx = g.Select(x => x.i).ToList();
            status.Text = "Getting the server list…";
            var small = await GetServers(g.Key, targets[idx[0]].A.Cookie, true, 3); // ascending by player count, without full servers
            if (small == null || small.Count == 0)
            {
                status.Text = $"Could not get the server list for game {g.Key} ({(string.IsNullOrEmpty(Roblox.LastServersError) ? "no servers returned" : Roblox.LastServersError)})";
                return;
            }
            // the smallest non-empty server with room for everyone first, then any non-empty one, then anything
            var pick = small.Where(x => x.Playing > 0 && x.Playing + idx.Count <= x.Max).OrderBy(x => x.Playing).FirstOrDefault()
                ?? small.Where(x => x.Playing > 0).OrderBy(x => x.Playing).FirstOrDefault()
                ?? small.OrderBy(x => x.Playing).First();
            if (pick.Playing + idx.Count > pick.Max) pendingNote = "the small server may not have room for every account";
            foreach (var i in idx) targets[i] = targets[i] with { Job = pick.Id };
        }
        await LaunchTargets(targets);
    }

    // Once a minute: if the client is open but the account has not been in a game for ~3 minutes, close the client.
    // Nothing is ever started again automatically.
    async void StatusTick()
    {
        if (statusRunning) return;
        if (!watchDisc.Checked) return;
        statusRunning = true;
        try
        {
            // a client that was launched recently still needs time to load and join: it is not judged yet
            foreach (var a in accounts) if ((a.LastUsed.HasValue ? (DateTime.Now - a.LastUsed.Value).TotalMinutes : double.MaxValue) < 5) a.OutOfGame = 0;
            var running = accounts.Where(a => a.UserId != 0 && a.WantRunning && IsAlive(a.Pid) && (a.LastUsed.HasValue ? (DateTime.Now - a.LastUsed.Value).TotalMinutes : double.MaxValue) >= 5).ToList();
            if (running.Count == 0) return;

            var ids = running.Select(a => a.UserId).ToList();
            Dictionary<long, Pres> pr = null;
            foreach (var a in running)
            {
                pr = await Roblox.PresenceAll(a.Cookie, ids);
                if (pr != null) break;
            }
            if (pr == null) return; // could not get the status: leave everything alone

            bool changed = false;
            foreach (var a in running)
            {
                if (!IsAlive(a.Pid)) continue;
                if (!pr.TryGetValue(a.UserId, out var p)) continue;
                if (p.Type == 2) { a.OutOfGame = 0; continue; }
                if (++a.OutOfGame < 3) continue;
                a.OutOfGame = 0;
                changed = true;
                Log.Write(a.Username + ": not in game for ~3 min, client closed");
                status.Text = a.Username + ": not in game, closing client";
                Notify.Send("problem", $"🔌 {a.Username}: not in game for ~3 min, client closed");
                CloseAccount(a, null);
            }
            if (changed) Refresh2();
        }
        catch { }
        finally { statusRunning = false; }
    }

    async Task JoinPrivate()
    {
        var list = SelectedAccounts();
        if (list.Count == 0) { status.Text = "Select an account"; return; }
        var link = privLink.Text.Trim();
        if (link.Length == 0) { status.Text = "Paste a private server link"; return; }

        string place = null, code = null;
        var m = Regex.Match(link, @"privateServerLinkCode=([^&\s]+)");
        if (m.Success)
        {
            code = Uri.UnescapeDataString(m.Groups[1].Value);
            var pm = Regex.Match(link, @"/games/(\d+)");
            if (pm.Success) place = pm.Groups[1].Value;
        }
        else
        {
            var sm = Regex.Match(link, @"[?&]code=([^&\s]+)");
            if (sm.Success && link.Contains("type=Server", StringComparison.OrdinalIgnoreCase))
            {
                status.Text = "Reading the invite link…";
                var r = await Roblox.ResolveShare(list[0].Cookie, sm.Groups[1].Value);
                if (r != null) { place = r.Value.place; code = r.Value.code; }
            }
        }
        if (place == null || code == null) { status.Text = "Could not read the private server link"; return; }
        await LaunchAccounts(list, place, "", code);
    }

    async Task JoinUser()
    {
        var list = SelectedAccounts();
        if (list.Count == 0) { status.Text = "Select an account"; return; }
        var name = friend.Text.Trim();
        if (name.Length == 0) { status.Text = "Enter a username"; return; }
        status.Text = "Looking for the user…";
        long id = await Roblox.UserIdByName(name);
        if (id == 0) { status.Text = "User not found"; return; }
        var pr = await Roblox.Presence(list[0].Cookie, new List<long> { id });
        if (pr == null || !pr.TryGetValue(id, out var p)) { status.Text = "Could not get the status (cookie expired?)"; return; }
        if (p.Type != 2 || p.PlaceId == 0 || string.IsNullOrEmpty(p.GameId)) { status.Text = name + " is not in a game right now or hides their status"; return; }
        await LaunchAccounts(list, p.PlaceId.ToString(), p.GameId);
    }

    // Closes the client of an account. Returns true if a client was really closed
    bool CloseAccount(Account a, string why = "closed")
    {
        a.WantRunning = false;
        // the saved process id, or the client found by its launch tracker (the id can be lost or wrong)
        int pid = IsAlive(a.Pid) ? a.Pid : (Procs.FindByTracker(a.Tracker) ?? 0);
        bool killed = false;
        if (pid > 0)
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                if (p.ProcessName.StartsWith("RobloxPlayer")) { p.Kill(); killed = true; }
            }
            catch { }
        }
        a.Pid = 0;
        if (killed) { a.Tracker = null; if (why != null) Log.Write(a.Username + ": client " + why); }
        return killed;
    }

    void CloseSelected()
    {
        var list = SelectedAccounts(); if (list.Count == 0) { status.Text = "Select an account"; return; }
        int closed = 0;
        foreach (var a in list) if (CloseAccount(a, "closed (Close Selected)")) closed++;
        Refresh2();
        status.Text = closed == 0 ? "No Roblox client is open for the selected accounts" : $"Closed {closed} client(s)";
    }

    void CloseAll()
    {
        var procs = Process.GetProcessesByName("RobloxPlayerBeta");
        if (procs.Length == 0) { status.Text = "No Roblox clients are open"; foreach (var p in procs) p.Dispose(); return; }
        if (MessageBox.Show($"Close all running Roblox clients ({procs.Length})?", "Close All Clients", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        { foreach (var p in procs) p.Dispose(); return; }
        int closed = 0;
        foreach (var p in procs) { try { p.Kill(); closed++; } catch { } finally { p.Dispose(); } }
        foreach (var a in accounts) { a.WantRunning = false; a.Pid = 0; a.Tracker = null; }
        Log.Write("All Roblox clients closed (" + closed + ")");
        Refresh2();
        status.Text = $"Closed {closed} client(s)";
    }

    // Tiles the Roblox windows in a grid on the screen, in the order of the account list
    void ArrangeWindows()
    {
        var accPids = accounts.Where(a => a.Pid > 0).Select(a => a.Pid).ToList();
        var wins = Process.GetProcessesByName("RobloxPlayerBeta")
            .Where(p => p.MainWindowHandle != IntPtr.Zero)
            .OrderBy(p => { int i = accPids.IndexOf(p.Id); return i < 0 ? int.MaxValue : i; })
            .ToList();
        if (wins.Count == 0) { status.Text = "No open Roblox windows"; return; }

        var area = Screen.FromControl(this).WorkingArea;
        int n = wins.Count;
        int cols = (int)Math.Ceiling(Math.Sqrt(n));
        int rows = (int)Math.Ceiling(n / (double)cols);
        int w = area.Width / cols, h = area.Height / rows;
        for (int i = 0; i < n; i++)
        {
            var hwnd = wins[i].MainWindowHandle;
            Native.ShowWindow(hwnd, 9); // SW_RESTORE
            Native.SetWindowPos(hwnd, IntPtr.Zero, area.X + (i % cols) * w, area.Y + (i / cols) * h, w, h, 0x0004 | 0x0040); // NOZORDER | SHOWWINDOW
        }
        status.Text = "Windows arranged: " + n;
    }

    async void WatchTick()
    {
        if (watching) return;
        watching = true;
        try
        {
            bool changed = false;
            if (watchHung.Checked)
            {
                foreach (var a in accounts)
                {
                    if (!a.WantRunning || !IsAlive(a.Pid) || (a.LastUsed.HasValue ? (DateTime.Now - a.LastUsed.Value).TotalMinutes : double.MaxValue) < 3) { a.Hung = 0; continue; } // a client that is still starting may not respond for a while
                    try
                    {
                        using var pr = Process.GetProcessById(a.Pid);
                        if (pr.Responding) { a.Hung = 0; continue; }
                        if (++a.Hung < 8) continue; // not responding for about 2 minutes
                        a.Hung = 0;
                        Log.Write(a.Username + ": client froze and was closed by the watcher");
                        status.Text = a.Username + ": client froze, closing it";
                        Notify.Send("problem", $"🧊 {a.Username}: client froze and was closed");
                        pr.Kill();
                    }
                    catch { }
                }
            }
            // a client that closed (or was closed from outside) is only noted, never started again
            foreach (var a in accounts.ToList())
            {
                if (!a.WantRunning || a.Pid == 0 || IsAlive(a.Pid)) continue;
                a.Pid = 0; a.WantRunning = false; changed = true;
                Log.Write(a.Username + ": client closed");
                Notify.Send("problem", $"⚠️ {a.Username}: Roblox client closed");
            }
            if (changed) Refresh2();
        }
        catch { }
        finally { watching = false; }
    }
}
