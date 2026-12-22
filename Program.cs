// Replaces Alt+Tab: activating a window of a group brings the whole group to the front of the list, right behind it.
// Alt+Tab / Alt+Shift+Tab: navigate, Esc: cancel. Ctrl+Alt+G (can be changed): pick the color (the group) of the active window.
// Mouse: click the tray icon to open the list, then click: activate, right-click: pick the color, drag: reorder, X: close the window.
// Keys while the list is open: 1-9: activate, letters: search, Del: close the window, Left/Right: navigate, Enter: activate.
// shortcut: groups are forgotten on exit, except "Always for this application"; save them by title if that becomes a problem.
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Text.Json;
using System.Globalization;
using Microsoft.Win32;

ApplicationConfiguration.Initialize();
if (args is [var arg] && int.TryParse(arg, out int previous)) // restarted as administrator: wait for the previous instance to release Ctrl+Alt+G
{
    try { Process.GetProcessById(previous).WaitForExit(5000); }
    catch (ArgumentException) { } // already closed
}
Mutex single;
bool first;
try { single = new Mutex(true, "GreaterAltTab", out first); }
catch (UnauthorizedAccessException) { (single, first) = (new Mutex(), false); } // held by an administrator instance
using var instance = single;
if (!first)
{
    MessageBox.Show("GreaterAltTab is already running (icon near the clock).", "GreaterAltTab");
    return;
}
try
{
    using var switcher = new Switcher();
    Application.Run();
}
catch (Win32Exception e) { MessageBox.Show(e.Message, "GreaterAltTab", MessageBoxButtons.OK, MessageBoxIcon.Error); }

class Switcher : Form
{
    delegate void WinEventProc(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
    delegate IntPtr KeyboardProc(int code, IntPtr wParam, ref KeyInfo key);
    [StructLayout(LayoutKind.Sequential)] struct KeyInfo { public uint Vk, Scan, Flags, Time; public IntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct ThumbProps { public int Flags; public Rect Dest, Source; public byte Opacity; public int Visible, ClientOnly; }

    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc proc, uint pid, uint tid, uint flags);
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, KeyboardProc proc, IntPtr mod, uint tid);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, ref KeyInfo key);
    [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string? name);
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hwnd, int id, uint mods, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd, int id);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, StringBuilder path, ref int size);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr hwnd, int cmd);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetTopWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool PostMessageW(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32.dll")] static extern IntPtr GetClassLongPtrW(IntPtr hwnd, int index);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeoutW(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam, uint flags, uint ms, out IntPtr result);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point point, uint flags);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("dwmapi.dll")] static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr source, out IntPtr thumb);
    [DllImport("dwmapi.dll")] static extern int DwmUnregisterThumbnail(IntPtr thumb);
    [DllImport("dwmapi.dll")] static extern int DwmQueryThumbnailSourceSize(IntPtr thumb, out Size size);
    [DllImport("dwmapi.dll")] static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref ThumbProps props);
    [DllImport("user32.dll")] static extern bool SystemParametersInfoW(uint action, uint param, out int value, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] static extern bool ChangeWindowMessageFilter(uint message, uint action);

    const int WM_HOTKEY = 0x312, WM_GETICON = 0x7F, WM_CLOSE = 0x10, WM_KEYDOWN = 0x100, WM_SYSKEYDOWN = 0x104;
    const int WS_EX_TOPMOST = 0x8, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000, WS_EX_NOACTIVATE = 0x8000000;
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", SettingsKey = @"Software\GreaterAltTab", RulesKey = SettingsKey + @"\Rules";
    const string Releases = "https://github.com/Alox0099/GreaterAltTab/releases/latest", LatestApi = "https://api.github.com/repos/Alox0099/GreaterAltTab/releases/latest";

    record Window(IntPtr Root, IntPtr Target); // main window, window to activate (its dialog, if any)

    class Tile(Window window, string title)
    {
        public readonly Window Window = window;
        public readonly string Title = title;
        public Bitmap? Icon; // only read when the list is shown: a quick tap does not need it
        public IntPtr Thumb, Source; // thumbnail, and the window it shows
        public Size Ratio = new(16, 10); // aspect ratio; the thumbnail's when there is one
        public Rectangle Bounds, Preview; // place in the list
        public PointF Shown;              // displayed position, sliding toward Bounds
        public float Zoom = 1;            // sinks when pressed, then bounces
        public bool Closing;              // asked to close, waiting for its window to go away
        public Size Offset => Size.Round(new SizeF(Shown.X - Bounds.X, Shown.Y - Bounds.Y));
    }

    // The tile held by the mouse: a separate window, because thumbnails are always drawn above the list's own painting.
    class Ghost : Form
    {
        public Ghost()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            DoubleBuffered = true;
            BackColor = Color.FromArgb(32, 32, 32);
        }
        protected override bool ShowWithoutActivation => true;
        protected override CreateParams CreateParams
        {
            get { var p = base.CreateParams; p.ExStyle |= WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT; return p; }
        }
        protected override void OnDpiChanged(DpiChangedEventArgs e) => e.Cancel = true;
    }

    // One color = one group. The letter after & is the menu key, so it must be unique.
    static readonly (string Name, Color Color)[] Colors =
    [
        ("&Blue", Color.DodgerBlue), ("Gr&een", Color.LimeGreen), ("&Yellow", Color.Gold),
        ("&Orange", Color.DarkOrange), ("&Red", Color.Crimson), ("&Purple", Color.MediumOrchid),
    ];

    // The group menu, drawn like the tiles of the list. All sizes follow the font, 13 pixels high at 100%.
    class MenuStyle : ToolStripRenderer; // draws nothing itself

    // A color (Color.Gray: no group) or an action (null), as a row or as a cell of the palette.
    class MenuChoice(string text, Color? color, bool cell, Action action) : ToolStripMenuItem(text, null, (_, _) => action())
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float s = Font.Size / 13;
            bool selected = Selected && Enabled;
            var box = RectangleF.Inflate(new(0, 0, Width, Height), -2 * s, -(cell ? 2 : 1) * s);
            if (cell || selected)
            {
                using var path = new GraphicsPath();
                path.AddRoundedRectangle(box, new SizeF((cell ? 12 : 8) * s, (cell ? 12 : 8) * s));
                using var fill = new SolidBrush(Color.FromArgb(selected ? 130 : 70, color ?? Color.Gray));
                g.FillPath(fill, path);
                using var border = new Pen(selected ? Color.White : color ?? Color.Gray, (selected ? 3 : 1.5f) * s);
                if (cell) g.DrawPath(border, path);
            }
            float size = (cell ? 24 : 14) * s;
            var dot = new RectangleF(cell ? (Width - size) / 2 : 12 * s, cell ? 12 * s : (Height - size) / 2, size, size);
            if (color == Color.Gray)
            {
                using var ring = new Pen(Color.Silver, 1.5f * s);
                g.DrawEllipse(ring, dot);
            }
            else if (color != null)
            {
                using var fill = new SolidBrush(color.Value);
                g.FillEllipse(fill, dot);
            }
            if (Checked)
            {
                float x = cell ? Width / 2f : Width - 18 * s, y = cell ? dot.Top + size / 2 : Height / 2f;
                using var mark = new Pen(cell && color != Color.Gray ? Color.FromArgb(32, 32, 32) : Color.White, 2 * s) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawLines(mark, [new PointF(x - 5 * s, y), new(x - 1.5f * s, y + 3.5f * s), new(x + 5 * s, y - 4 * s)]);
            }
            var label = cell ? Rectangle.FromLTRB(0, (int)dot.Bottom, Width, Height - (int)(4 * s)) : Rectangle.FromLTRB((int)(36 * s), 0, Width - (int)(30 * s), Height);
            TextRenderer.DrawText(g, Text, Font, label, Enabled ? Color.White : Color.Gray,
                TextFormatFlags.VerticalCenter | (cell ? TextFormatFlags.HorizontalCenter : TextFormatFlags.EndEllipsis) | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        }
    }

    readonly Dictionary<IntPtr, int> group = []; // window -> index in Colors, -1: none; read it with GroupOf
    readonly Dictionary<string, int> rules = new(StringComparer.OrdinalIgnoreCase); // exe path -> color given to all its windows
    Keys hotkey = Keys.Control | Keys.Alt | Keys.G;
    readonly ToolStripDropDown groupMenu = new() { LayoutStyle = ToolStripLayoutStyle.Flow, Renderer = new MenuStyle(), BackColor = Color.FromArgb(32, 32, 32) };
    Point menuAt;
    bool reopenMenu;
    List<IntPtr> recent; // most recent first
    List<Tile>? tiles;     // shown, so never empty while the list is open
    List<Tile> all = [];   // same list, unless a search hides some
    string filter = "";
    int index;
    bool open, paused;
    bool followActive; // list on the active window's screen instead of the main screen
    bool held; // list kept open without Alt, for the mouse
    IntPtr covered; // window that lost the focus to the menu, or to the list shown over a game
    float scale = 1;
    Rectangle screen;  // screen area where the list is shown
    Tile? pressed;     // tile under the mouse button
    Tile? hovered;     // tile under the mouse: shows its close button
    bool overClose;    // the mouse is on that button
    Tile? closePressed;
    readonly System.Windows.Forms.Timer closing = new() { Interval = 100 };
    Tile? chosen;      // clicked tile: activated when its bounce ends
    Point pressedAt;
    Size grabbed;      // from the mouse to the tile's corner
    bool dragging;
    Tile? lifted;      // tile shown by ghost: while dragged, then while it lands
    IntPtr ghostThumb;
    PointF landing;    // ghost's position while it lands
    List<Tile> before = []; // order before the drag, restored outside the list
    readonly Ghost ghost = new();
    readonly System.Windows.Forms.Timer animation = new() { Interval = 15 };
    readonly ToolStripMenuItem update = new("Check for updates");
    bool updateFound;
    readonly NotifyIcon tray = new() { Text = "GreaterAltTab (click: window list)", Visible = true };
    readonly WinEventProc onForeground; // fields: the GC must not free these delegates
    readonly KeyboardProc onKey;

    public Switcher()
    {
        Text = "GreaterAltTab";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        DoubleBuffered = true;
        BackColor = Color.FromArgb(32, 32, 32);
        onForeground = (_, _, hwnd, _, _, _, _) => // hwnd, not GetForegroundWindow: when lagging, windows would be missed
        {
            if (covered == IntPtr.Zero) Promote(hwnd); // otherwise: a game minimizing itself activates a random window
        };
        onKey = OnKey;
        int round = 2;
        DwmSetWindowAttribute(Handle, 33, ref round, 4); // rounded corners; ignored before Windows 11
        DwmSetWindowAttribute(ghost.Handle, 33, ref round, 4);
        DwmSetWindowAttribute(groupMenu.Handle, 33, ref round, 4);
        ghost.Paint += (_, e) => { if (lifted != null) PaintTile(e.Graphics, lifted, new(-lifted.Bounds.X, -lifted.Bounds.Y), true); };
        ghost.Owner = this; // always above the list, even when the list takes the focus
        animation.Tick += (_, _) => Animate();
        closing.Tick += (_, _) => CheckClosing();
        BuildTray();
        groupMenu.Closed += (_, e) =>
        {
            bool done = e.CloseReason is ToolStripDropDownCloseReason.ItemClicked or ToolStripDropDownCloseReason.Keyboard;
            if (Visible) // menu opened from the list: go back to it, unless the user went elsewhere
            {
                if (done || Bounds.Contains(Cursor.Position)) Activate(Handle);
                else CloseList();
                return;
            }
            if (!done && reopenMenu)
            {
                // The game, minimizing itself, gave the focus to another window, which closed the menu.
                reopenMenu = false;
                MaskKey(); // grants the foreground; before opening, because the menu would close on receiving this key
                BeginInvoke(ShowGroupMenu);
                return;
            }
            if (done) Activate(covered); // otherwise the user went elsewhere
            else Promote(GetForegroundWindow());
            covered = IntPtr.Zero;
        };

        if (SetWinEventHook(3, 3, IntPtr.Zero, onForeground, 0, 0, 0) == IntPtr.Zero) // EVENT_SYSTEM_FOREGROUND
            throw new Win32Exception(0, "Cannot track the active window.");
        if (SetWindowsHookEx(13, onKey, GetModuleHandle(null), 0) == IntPtr.Zero) // WH_KEYBOARD_LL
            throw new Win32Exception(Marshal.GetLastWin32Error());
        recent = ListWindows().ConvertAll(w => w.Root);
        _ = CheckUpdates(false);
        if (!SetHotkey(hotkey)) MessageBox.Show($"{KeyName(hotkey)} is already taken by another application. Choose another group shortcut in the menu of the icon near the clock.", Text);
    }

    static string KeyName(Keys keys) => new KeysConverter().ConvertToInvariantString(keys)!;

    bool SetHotkey(Keys keys)
    {
        uint mods = 0x4000; // no repeat
        if (keys.HasFlag(Keys.Alt)) mods |= 1;
        if (keys.HasFlag(Keys.Control)) mods |= 2;
        if (keys.HasFlag(Keys.Shift)) mods |= 4;
        UnregisterHotKey(Handle, 1);
        return RegisterHotKey(Handle, 1, mods, (uint)(keys & Keys.KeyCode));
    }

    void ChooseHotkey()
    {
        var label = new Label { Text = $"Current shortcut: {KeyName(hotkey)}\n\nPress the new one, or Esc to cancel.", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter };
        using var dialog = new Form { Text = "Group shortcut", ClientSize = new(LogicalToDeviceUnits(340), LogicalToDeviceUnits(120)), FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, StartPosition = FormStartPosition.CenterScreen, TopMost = true, KeyPreview = true };
        dialog.Controls.Add(label);
        var chosen = Keys.None;
        dialog.KeyDown += (_, e) =>
        {
            e.SuppressKeyPress = true;
            if (e.KeyCode is Keys.ControlKey or Keys.Menu or Keys.ShiftKey or Keys.LWin or Keys.RWin or Keys.None) return; // None: the unassigned MaskKey
            if (e.KeyCode != Keys.Escape)
            {
                if (!e.Control && !e.Alt) // would take the key away from every application
                {
                    label.Text = "The shortcut must include Ctrl or Alt.";
                    return;
                }
                chosen = e.KeyData;
            }
            dialog.Close();
        };
        UnregisterHotKey(Handle, 1); // so that the current one can be pressed again
        dialog.Shown += (_, _) => Activate(dialog.Handle);
        dialog.ShowDialog();
        if (chosen != Keys.None && SetHotkey(chosen))
        {
            hotkey = chosen;
            using var settings = Registry.CurrentUser.CreateSubKey(SettingsKey);
            settings.SetValue("Hotkey", (int)hotkey);
            return;
        }
        SetHotkey(hotkey);
        if (chosen != Keys.None) MessageBox.Show($"{KeyName(chosen)} is already taken by another application.", Text);
    }

    // Only tells that a version exists: downloading and installing stay the user's decision.
    async Task CheckUpdates(bool asked)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("GreaterAltTab");
            using var json = JsonDocument.Parse(await http.GetStringAsync(LatestApi));
            if (!Version.TryParse(json.RootElement.GetProperty("tag_name").GetString()?.TrimStart('v'), out var latest)) throw new JsonException();
            if (latest > typeof(Switcher).Assembly.GetName().Version)
            {
                update.Text = $"Download version {latest}...";
                updateFound = true;
                tray.ShowBalloonTip(10000, Text, $"Version {latest} is available. Click here to download it.", ToolTipIcon.Info);
            }
            else if (asked) tray.ShowBalloonTip(5000, Text, "You have the latest version.", ToolTipIcon.Info);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            if (asked) tray.ShowBalloonTip(5000, Text, "Could not check for updates. Try again later.", ToolTipIcon.Warning);
        }
    }

    // Through Explorer, so that the browser does not inherit our administrator rights.
    static void OpenReleases() => Process.Start("explorer.exe", Releases);

    protected override void Dispose(bool disposing)
    {
        if (disposing) tray.Dispose(); // otherwise the icon stays visible after exit
        base.Dispose(disposing);
    }

    void BuildTray()
    {
        tray.Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        // Without this, as administrator, the icon would not come back after Explorer restarts.
        ChangeWindowMessageFilter(RegisterWindowMessage("TaskbarCreated"), 1);
        var pause = new ToolStripMenuItem("Pause (use Windows Alt+Tab)") { CheckOnClick = true };
        pause.CheckedChanged += (_, _) => paused = pause.Checked;
        var clear = new ToolStripMenuItem("", null, (_, _) =>
        {
            foreach (var w in ListWindows()) group[w.Root] = -1; // "Always" rules still apply to windows opened later
        });
        var startup = new ToolStripMenuItem("Start with Windows");
        startup.Click += (_, _) =>
        {
            try { SetStartup(!startup.Checked); }
            catch (Exception e) when (e is UnauthorizedAccessException or COMException)
            {
                MessageBox.Show("This setting was made as administrator: restart the application as administrator to change it.", Text);
            }
        };
        // Windows does not send the keys of an administrator window to an application that is not one.
        bool elevated = Environment.IsPrivilegedProcess;
        var admin = new ToolStripMenuItem(elevated ? "Running as administrator" : "Restart as administrator") { Enabled = !elevated, Checked = elevated };
        admin.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"{Environment.ProcessId}") { UseShellExecute = true, Verb = "runas" }); }
            catch (Win32Exception) { return; } // declined in the Windows prompt: stay as is
            Application.Exit();
        };
        using (var settings = Registry.CurrentUser.OpenSubKey(SettingsKey))
        {
            followActive = settings?.GetValue("FollowActive") is 1;
            if (settings?.GetValue("Hotkey") is int saved) hotkey = (Keys)saved;
        }
        using (var saved = Registry.CurrentUser.OpenSubKey(RulesKey))
            foreach (string exe in saved?.GetValueNames() ?? [])
                if (saved!.GetValue(exe) is int color && color >= 0 && color < Colors.Length) rules[exe] = color;
        var shortcut = new ToolStripMenuItem("", null, (_, _) => BeginInvoke(ChooseHotkey)); // BeginInvoke: accessibility tools click from another thread
        update.Click += (_, _) => BeginInvoke(() => { if (updateFound) OpenReleases(); else _ = CheckUpdates(true); });
        tray.BalloonTipClicked += (_, _) => { if (updateFound) OpenReleases(); };
        var follow = new ToolStripMenuItem("Show list on the active window's screen") { CheckOnClick = true, Checked = followActive };
        follow.CheckedChanged += (_, _) =>
        {
            followActive = follow.Checked;
            using var settings = Registry.CurrentUser.CreateSubKey(SettingsKey);
            settings.SetValue("FollowActive", followActive ? 1 : 0);
        };
        var menu = new ContextMenuStrip();
        menu.Items.AddRange([pause, clear, follow, shortcut, startup, admin, update, new ToolStripSeparator(), new ToolStripMenuItem("Quit", null, (_, _) => Application.Exit())]);
        menu.Opening += (_, _) =>
        {
            ForgetClosed();
            int grouped = ListWindows().Count(w => GroupOf(w.Root) >= 0);
            clear.Text = $"Clear groups ({grouped})";
            clear.Enabled = grouped > 0;
            shortcut.Text = $"Change group shortcut ({KeyName(hotkey)})...";
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            startup.Checked = key?.GetValue(Text) is string path && path.Trim('"') == Environment.ProcessPath || HasTask();
        };
        tray.ContextMenuStrip = menu;
        tray.MouseClick += (_, e) =>
        {
            if (e.Button != MouseButtons.Left || Visible) return;
            open = true;
            Step(1);
            Hold();
        };
    }

    static dynamic TaskFolder()
    {
        dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service")!)!;
        service.Connect();
        return service.GetFolder("\\");
    }

    bool HasTask()
    {
        try { return TaskFolder().GetTask(Text) != null; }
        catch (Exception e) when (e is FileNotFoundException or UnauthorizedAccessException or COMException) { return false; }
    }

    // The Run key cannot start an application as administrator; a scheduled task can, without asking every time.
    void SetStartup(bool enabled)
    {
        // Outside Program Files, any program could replace the exe and become administrator.
        string programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) + "\\";
        if (enabled && Environment.IsPrivilegedProcess && !Environment.ProcessPath!.StartsWith(programs, StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show("To start as administrator with Windows, first install the application with its installer (in Program Files).", Text);
            return;
        }
        if (HasTask()) TaskFolder().DeleteTask(Text, 0);
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        key.DeleteValue(Text, false);
        if (!enabled) return;
        if (!Environment.IsPrivilegedProcess)
        {
            key.SetValue(Text, $"\"{Environment.ProcessPath}\"");
            return;
        }
        string user = SecurityElement.Escape($@"{Environment.UserDomainName}\{Environment.UserName}");
        // By default, a task is stopped after 3 days or on battery, and runs at low priority.
        string xml = $"""
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <Triggers><LogonTrigger><UserId>{user}</UserId></LogonTrigger></Triggers>
              <Principals><Principal><UserId>{user}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
              <Settings>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>5</Priority>
              </Settings>
              <Actions><Exec><Command>{SecurityElement.Escape(Environment.ProcessPath)}</Command></Exec></Actions>
            </Task>
            """;
        TaskFolder().RegisterTask(Text, xml, 6, null, null, 3); // create or update, in the user's session
    }

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get { var p = base.CreateParams; p.ExStyle |= WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE; return p; }
    }
    protected override void OnDpiChanged(DpiChangedEventArgs e) => e.Cancel = true; // Arrange already works at the screen's scale
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY) ChooseGroup();
        base.WndProc(ref m);
    }

    static IntPtr Root(IntPtr hwnd) => GetAncestor(hwnd, 3); // GA_ROOTOWNER: a dialog counts as its window
    static string Title(IntPtr hwnd) { var s = new StringBuilder(256); GetWindowText(hwnd, s, s.Capacity); return s.ToString(); }

    // The windows Alt+Tab shows, in z-order.
    static List<Window> ListWindows()
    {
        var list = new List<Window>();
        for (IntPtr w = GetTopWindow(IntPtr.Zero); w != IntPtr.Zero; w = GetWindow(w, 2))
        {
            int style = GetWindowLong(w, -20);
            if (!IsWindowVisible(w) || Title(w) == "") continue;
            if ((style & (WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE)) != 0 && (style & WS_EX_APPWINDOW) == 0) continue;
            if (DwmGetWindowAttribute(w, 14, out int cloaked, 4) == 0 && cloaked != 0) continue; // other virtual desktop, suspended app
            IntPtr root = Root(w);
            if (!list.Exists(i => i.Root == root)) list.Add(new(root, w));
        }
        return list;
    }

    // shortcut: Store apps may only get a generic icon; read their AppUserModelId if that becomes a problem.
    static Bitmap IconOf(IntPtr hwnd)
    {
        IntPtr icon = IntPtr.Zero;
        foreach (int size in new[] { 1, 2, 0 }) // big, small provided by Windows, small
            if (icon == IntPtr.Zero) SendMessageTimeoutW(hwnd, WM_GETICON, size, 0, 2, 50, out icon); // SMTO_ABORTIFHUNG
        if (icon == IntPtr.Zero) icon = GetClassLongPtrW(hwnd, -14);
        if (icon == IntPtr.Zero) icon = GetClassLongPtrW(hwnd, -34);
        try { if (icon != IntPtr.Zero) return Icon.FromHandle(icon).ToBitmap(); }
        catch (Exception e) when (e is ArgumentException or ExternalException) { } // icon destroyed by its application in the meantime
        return SystemIcons.Application.ToBitmap();
    }

    // The active window goes first, followed by the rest of its group.
    void Promote(IntPtr hwnd)
    {
        IntPtr active = Root(hwnd);
        if (active == IntPtr.Zero) return;
        var front = new List<IntPtr> { active };
        if (GroupOf(active) is >= 0 and var color) front.AddRange(recent.Where(w => w != active && GroupOf(w) == color));
        recent = front.Concat(recent.Except(front)).Where(IsWindow).ToList();
        ForgetClosed();
    }

    void ForgetClosed() { foreach (var w in group.Keys) if (!IsWindow(w)) group.Remove(w); }

    void ChooseGroup()
    {
        IntPtr hwnd = Root(GetForegroundWindow());
        if (Visible || !ListWindows().Exists(w => w.Root == hwnd)) return; // desktop, taskbar, or this menu already open
        covered = GetForegroundWindow();
        reopenMenu = IsFullscreen(covered);
        GetWindowRect(covered, out var r);
        var area = Rectangle.Intersect(Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom), Screen.FromHandle(covered).WorkingArea);
        menuAt = area.Location + area.Size / 2;
        FillGroupMenu(hwnd, true);
        menuAt -= groupMenu.PreferredSize / 2;
        ShowGroupMenu();
    }

    static string ExeOf(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out uint pid);
        IntPtr process = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
        if (process == IntPtr.Zero) return "";
        var path = new StringBuilder(1024);
        int size = path.Capacity;
        bool ok = QueryFullProcessImageNameW(process, 0, path, ref size);
        CloseHandle(process);
        return ok ? path.ToString() : "";
    }

    // The first time a window is seen, its application's rule decides.
    int GroupOf(IntPtr hwnd)
    {
        if (!group.TryGetValue(hwnd, out int color)) group[hwnd] = color = rules.GetValueOrDefault(ExeOf(hwnd), -1);
        return color;
    }

    void SetGroup(IntPtr hwnd, int color)
    {
        string exe = ExeOf(hwnd);
        if (color >= 0 && rules.ContainsKey(exe)) SetRule(exe, color);
        else group[hwnd] = color;
        Invalidate();
    }

    void SetRule(string exe, int color)
    {
        using var saved = Registry.CurrentUser.CreateSubKey(RulesKey);
        if (color < 0)
        {
            rules.Remove(exe); // windows already grouped stay so
            saved.DeleteValue(exe, false);
            return;
        }
        rules[exe] = color;
        saved.SetValue(exe, color);
        foreach (var w in group.Keys.ToList()) if (ExeOf(w).Equals(exe, StringComparison.OrdinalIgnoreCase)) group[w] = color;
    }

    void MinimizeGroup(int color)
    {
        foreach (var w in ListWindows().Where(w => GroupOf(w.Root) == color)) ShowWindowAsync(w.Root, 6); // SW_MINIMIZE
        if (tiles == null) return;
        index = tiles.FindIndex(t => GroupOf(t.Window.Root) != color);
        if (index >= 0) Commit(); else CloseList();
    }

    void CloseGroup(int color)
    {
        if (tiles != null) foreach (var t in all.Where(t => GroupOf(t.Window.Root) == color).ToList()) CloseWindow(t);
        else foreach (var w in ListWindows().Where(w => GroupOf(w.Root) == color)) PostMessageW(w.Target, WM_CLOSE, 0, 0);
    }

    // At menuAt: a palette over the active window, or a list under the mouse.
    void FillGroupMenu(IntPtr hwnd, bool palette)
    {
        ForgetClosed();
        var counts = ListWindows().ToLookup(w => GroupOf(w.Root));
        int current = GroupOf(hwnd);
        while (groupMenu.Items.Count > 0) groupMenu.Items[0].Dispose(); // also removes it from the menu
        for (int i = 0; i < Colors.Length; i++)
        {
            int color = i;
            string count = counts[i].Count() is > 0 and var n ? $" ({n})" : "";
            groupMenu.Items.Add(new MenuChoice(Colors[i].Name + count, Colors[i].Color, palette, () => SetGroup(hwnd, color)) { Checked = color == current });
        }
        groupMenu.Items.Add(new MenuChoice("&No group", Color.Gray, palette, () => SetGroup(hwnd, -1)) { Checked = current < 0 });
        string exe = ExeOf(hwnd), name = Path.GetFileName(exe);
        bool rule = rules.ContainsKey(exe);
        groupMenu.Items.Add(new MenuChoice($"&Always for this application ({name.Replace("&", "&&")})", null, false, () => SetRule(exe, rule ? -1 : current))
        {
            Checked = rule,
            Enabled = rule || current >= 0 && exe != "" && !name.Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase) // shared by all Store apps
        });
        if (current >= 0)
        {
            groupMenu.Items.Add(new MenuChoice($"&Minimize group ({counts[current].Count()})", null, false, () => BeginInvoke(() => MinimizeGroup(current))));
            groupMenu.Items.Add(new MenuChoice($"Close group ({counts[current].Count()})", null, false, () => BeginInvoke(() => CloseGroup(current)))); // no key: too easy to hit by mistake
        }

        float s = ScaleAt(menuAt);
        int Dip(float value) => (int)(value * s);
        groupMenu.Font = new Font("Segoe UI", 13 * s, GraphicsUnit.Pixel);
        groupMenu.Padding = new(Dip(8));
        int width = palette ? Dip(84) * (Colors.Length + 1) : groupMenu.Items.Cast<ToolStripItem>().Max(i => TextRenderer.MeasureText(i.Text, groupMenu.Font).Width) + Dip(66);
        groupMenu.MaximumSize = new(width + groupMenu.Padding.Horizontal, 0); // its automatic width is twice too large
        var flow = (FlowLayoutSettings)groupMenu.LayoutSettings!;
        (flow.FlowDirection, flow.WrapContents) = (FlowDirection.LeftToRight, true);
        for (int i = 0; i < groupMenu.Items.Count; i++)
        {
            var item = groupMenu.Items[i];
            bool cell = palette && i <= Colors.Length;
            item.AutoSize = false;
            item.Margin = new(0, i == Colors.Length + 1 ? Dip(8) : 0, 0, 0); // sets the actions apart
            item.Size = cell ? new(Dip(84), Dip(70)) : new(width, Dip(32));
            flow.SetFlowBreak(item, !cell || i == Colors.Length);
        }
    }

    void ShowGroupMenu()
    {
        groupMenu.Show(menuAt);
        SetForegroundWindow(groupMenu.Handle); // without the foreground, no keys and no closing by clicking elsewhere
    }

    // Windows removes a keyboard hook that is too slow: only decide here, the work is posted.
    IntPtr OnKey(int code, IntPtr wParam, ref KeyInfo key)
    {
        if (code == 0 && !paused)
        {
            bool down = wParam == WM_KEYDOWN || wParam == WM_SYSKEYDOWN;
            bool alt = (key.Flags & 0x20) != 0;
            if (down && alt && key.Vk == 0x09 && GetAsyncKeyState(0x11) >= 0) // Ctrl+Alt+Tab is left to Windows
            {
                int step = GetAsyncKeyState(0x10) < 0 ? -1 : 1;
                open = true;
                MaskKey(); // the active application does not see Tab: without this, Alt alone would open its menu
                BeginInvoke(() => Step(step));
                return 1;
            }
            // Alt is checked so that a missed release can never swallow normal typing; Esc always gets out.
            if (down && (held || open && (alt || key.Vk == 0x1B)) && !groupMenu.Visible && GetAsyncKeyState(0x11) >= 0 && ListKey(key.Vk) is { } action)
            {
                if (key.Vk is 0x1B or 0x0D || Digit(key.Vk) > 0) open = false; // these close the list: releasing Alt must do nothing more
                BeginInvoke(action);
                return 1;
            }
            if (open && !down && key.Vk is 0x12 or 0xA4 or 0xA5)
            {
                open = false;
                BeginInvoke(Commit);
            }
        }
        return CallNextHookEx(IntPtr.Zero, code, wParam, ref key);
    }

    static int Digit(uint vk) => vk is >= 0x31 and <= 0x39 ? (int)vk - 0x30 : vk is >= 0x61 and <= 0x69 ? (int)vk - 0x60 : 0; // top row, keypad

    Action? ListKey(uint vk) => vk switch
    {
        0x1B => Cancel,
        0x0D => Commit,
        0x2E => CloseSelected,
        0x25 => () => { if (tiles != null) Step(-1); },
        0x27 => () => { if (tiles != null) Step(1); },
        0x08 => () => { if (filter != "") Search(filter[..^1]); },
        0x20 => () => { if (filter != "") Search(filter + " "); },
        >= 0x41 and <= 0x5A => () => Search(filter + char.ToLowerInvariant((char)vk)),
        _ when Digit(vk) is > 0 and var n => () => JumpTo(n - 1),
        _ => null
    };

    void JumpTo(int i)
    {
        if (tiles == null) return;
        if (i >= tiles.Count)
        {
            Cancel();
            return;
        }
        index = i;
        Commit();
    }

    void CloseSelected()
    {
        if (tiles == null || !CloseWindow(tiles[index], false)) return;
        index = (index + 1) % tiles.Count; // releasing Alt must not activate a window that is closing
        Invalidate();
    }

    // Keeps the windows whose title or application contains the text. A letter that would leave none is ignored.
    void Search(string text)
    {
        if (tiles == null || dragging || chosen != null) return;
        bool Has(string s) => CultureInfo.CurrentCulture.CompareInfo.IndexOf(s, text, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
        var found = text == "" ? all : all.Where(t => Has(t.Title) || Has(Path.GetFileNameWithoutExtension(ExeOf(t.Window.Root)))).ToList();
        if (found.Count == 0) return;
        Land();
        var shown = tiles;
        (filter, tiles) = (text, found);
        pressed = hovered = null;
        index = found.Count > 1 && found[0] == all[0] ? 1 : 0; // not the active window, when there is a choice
        Place();
        foreach (var t in found.Except(shown)) t.Shown = t.Bounds.Location;
        animation.Start();
    }

    static void MaskKey() { keybd_event(0xE8, 0, 0, 0); keybd_event(0xE8, 0, 2, 0); } // unassigned key

    void Step(int step)
    {
        IntPtr foreground = GetForegroundWindow();
        if (tiles == null)
        {
            Promote(foreground);
            tiles = ListWindows()
                .OrderBy(w => recent.IndexOf(w.Root) is >= 0 and var n ? n : int.MaxValue)
                .Select(w => new Tile(w, Title(w.Target))).ToList();
            all = tiles;
            // From the desktop, the first Tab goes to the first window.
            index = tiles.Count > 0 && tiles[0].Window.Root == Root(foreground) ? 0 : step > 0 ? -1 : 0;
        }
        if (tiles.Count == 0) return;
        index = (index + step + tiles.Count) % tiles.Count;
        if (open && !Visible) ShowList(foreground); // Alt already released: switch without flashing the list
        Invalidate();
    }

    void ShowList(IntPtr foreground)
    {
        foreach (var t in tiles!)
        {
            t.Icon = IconOf(t.Window.Target);
            IntPtr source = IsWindowVisible(t.Window.Root) ? t.Window.Root : t.Window.Target;
            if (DwmRegisterThumbnail(Handle, source, out t.Thumb) != 0) continue;
            bool sized = DwmQueryThumbnailSourceSize(t.Thumb, out var size) == 0 && size.Width > 0 && size.Height > 0;
            // Windows keeps the last image of a minimized window; when it has none, it gives a gray 200x108 drawing: the icon is better.
            // shortcut: size only checked at 100% display scale, compare more sizes if the gray drawing appears at another scale.
            if (IsIconic(source) && (!sized || size == new Size(200, 108)))
            {
                DwmUnregisterThumbnail(t.Thumb);
                t.Thumb = IntPtr.Zero;
                continue;
            }
            if (sized) t.Ratio = size;
            t.Source = source;
        }
        screen = (followActive ? Screen.FromHandle(foreground) : Screen.PrimaryScreen!).WorkingArea;
        Place();
        foreach (var t in tiles) t.Shown = t.Bounds.Location;
        ShowThumbs();
        Visible = true;
        if (!IsFullscreen(foreground)) return;
        // An exclusive fullscreen game hides everything: like Windows Alt+Tab, take its focus so that it minimizes.
        covered = foreground;
        Activate(Handle);
    }

    static float ScaleAt(Point p)
    {
        GetDpiForMonitor(MonitorFromPoint(p, 2), 0, out uint dpi, out _);
        return Math.Max(dpi, 96) / 96f;
    }

    void Place()
    {
        Size area;
        var corner = Location;
        // Too many windows for the screen: shrink until everything fits.
        for (scale = ScaleAt(screen.Location); (area = Arrange(screen.Width * 9 / 10)).Height > screen.Height * 9 / 10 && scale > 0.2f;) scale *= 0.9f;
        Bounds = new(screen.X + (screen.Width - area.Width) / 2, screen.Y + (screen.Height - area.Height) / 2, area.Width, area.Height);
        // The list changes size while staying centered: the tiles must not jump with it.
        foreach (var t in tiles!) t.Shown += new SizeF(corner.X - Left, corner.Y - Top);
    }

    void ShowThumbs()
    {
        foreach (var t in all) ShowThumb(t.Thumb, Zoomed(t, t.Preview, t.Offset), t != lifted && tiles!.Contains(t));
        if (lifted != null) ShowThumb(ghostThumb, lifted.Preview with { Location = lifted.Preview.Location - (Size)lifted.Bounds.Location }, true);
    }

    // A part of the tile at its displayed position, scaled around the tile's center.
    static Rectangle Zoomed(Tile t, Rectangle part, Size offset)
    {
        float x = t.Bounds.X + t.Bounds.Width / 2f, y = t.Bounds.Y + t.Bounds.Height / 2f;
        return Rectangle.Round(new RectangleF(x + (part.X - x) * t.Zoom + offset.Width, y + (part.Y - y) * t.Zoom + offset.Height, part.Width * t.Zoom, part.Height * t.Zoom));
    }

    static void ShowThumb(IntPtr thumb, Rectangle r, bool visible)
    {
        if (thumb == IntPtr.Zero) return;
        var props = new ThumbProps { Flags = 0x1 | 0x8, Visible = visible ? 1 : 0, Dest = new() { Left = r.Left, Top = r.Top, Right = r.Right, Bottom = r.Bottom } };
        DwmUpdateThumbnailProperties(thumb, ref props);
    }

    // One animation frame: each tile covers a share of its remaining distance.
    void Animate()
    {
        bool smooth = !SystemParametersInfoW(0x1042, 0, out int enabled, 0) || enabled != 0; // Windows setting "Animation effects"
        PointF Toward(PointF from, Point to)
        {
            float x = to.X - from.X, y = to.Y - from.Y;
            return !smooth || Math.Abs(x) + Math.Abs(y) < 1.5f ? to : new PointF(from.X + x * 0.25f, from.Y + y * 0.25f);
        }
        bool moving = false;
        foreach (var t in tiles!)
        {
            t.Shown = Toward(t.Shown, t.Bounds.Location);
            float zoom = t == chosen ? 1.04f : t == pressed && !dragging ? 0.93f : t.Closing ? 0.85f : 1;
            t.Zoom = !smooth || Math.Abs(zoom - t.Zoom) < 0.01f ? zoom : t.Zoom + (zoom - t.Zoom) * 0.4f;
            moving |= t.Shown != t.Bounds.Location || t.Zoom != zoom;
        }
        if (chosen is { Zoom: 1.04f })
        {
            Commit();
            return;
        }
        if (lifted != null)
        {
            ghost.Size = lifted.Bounds.Size;
            if (!dragging)
            {
                var slot = PointToScreen(lifted.Bounds.Location);
                landing = Toward(landing, slot);
                ghost.Location = Point.Round(landing);
                if (landing == slot) Land(); else moving = true;
            }
        }
        Invalidate();
        Update(); // paint now, so that frames and thumbnails move together
        ShowThumbs();
        if (moving) return;
        animation.Stop();
        Hover(PointToClient(Cursor.Position)); // another tile may have slid under the mouse
    }

    Rectangle CloseBox(Rectangle tile) => new(tile.Right - Px(30), tile.Top + Px(4), Px(24), Px(24));

    void Hover(Point p)
    {
        int i = dragging ? -1 : TileAt(p);
        var tile = i < 0 ? null : tiles![i];
        bool over = tile != null && CloseBox(tile.Bounds).Contains(p);
        if (tile == hovered && over == overClose) return;
        (hovered, overClose) = (tile, over);
        Invalidate();
    }

    bool CloseWindow(Tile tile, bool hold = true)
    {
        if (hold) Hold();
        // Only asks, so the application can still offer to save. Refused for an administrator window if we are not one.
        if (!PostMessageW(tile.Window.Target, WM_CLOSE, 0, 0)) return false;
        tile.Closing = true;
        animation.Start();
        closing.Start();
        return true;
    }

    void CheckClosing()
    {
        foreach (var t in all.Where(t => t.Closing).ToList())
        {
            IntPtr hwnd = t.Window.Target;
            if (IsWindow(hwnd) && IsWindowVisible(hwnd))
            {
                if (IsWindowEnabled(hwnd)) continue;
                // Disabled by a dialog, such as "Save changes?": show it.
                Activate(GetWindow(hwnd, 6) is not 0 and var popup ? popup : hwnd); // GW_ENABLEDPOPUP
                CloseList();
                return;
            }
            Remove(t);
            if (tiles == null) return;
        }
        if (!all.Exists(t => t.Closing)) closing.Stop();
    }

    void Remove(Tile tile)
    {
        if (tile == lifted)
        {
            dragging = false;
            Cursor = Cursors.Default;
            Land();
        }
        if (tile == pressed) pressed = null;
        if (tile == chosen) chosen = null;
        hovered = closePressed = null;
        var selected = tiles![index];
        int at = tiles.IndexOf(tile);
        all.Remove(tile);
        tiles.Remove(tile); // already done when no search is active: both are the same list
        before.Remove(tile);
        if (tile.Thumb != IntPtr.Zero) DwmUnregisterThumbnail(tile.Thumb);
        tile.Icon?.Dispose();
        if (all.Count == 0)
        {
            CloseList();
            return;
        }
        if (covered == tile.Window.Target) covered = all[0].Window.Target; // Esc must go back to a window that still exists
        if (tiles.Count == 0) // the search has nothing left to show
        {
            Search("");
            return;
        }
        index = selected == tile ? Math.Clamp(at, 0, tiles.Count - 1) : tiles.IndexOf(selected);
        Place();
        animation.Start();
        Invalidate();
    }

    void Lift(Tile tile)
    {
        Land(); // the previous one may still be landing
        lifted = tile;
        tile.Zoom = 1;
        ghost.Bounds = RectangleToScreen(tile.Bounds);
        if (tile.Thumb != IntPtr.Zero) DwmRegisterThumbnail(ghost.Handle, tile.Source, out ghostThumb);
        ghost.Invalidate();
        ghost.Visible = true;
        animation.Start();
    }

    void Land()
    {
        if (lifted == null) return;
        lifted.Shown = lifted.Bounds.Location;
        lifted = null;
        if (tiles != null) ShowThumbs();
        Invalidate();
        Update(); // the tile is back in the list before ghost disappears
        ghost.Visible = false;
        if (ghostThumb != IntPtr.Zero) DwmUnregisterThumbnail(ghostThumb);
        ghostThumb = IntPtr.Zero;
    }

    static bool IsFullscreen(IntPtr hwnd) =>
        GetWindowRect(hwnd, out var r) && Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom).Contains(Screen.FromHandle(hwnd).Bounds);

    int Px(float value) => (int)(value * scale);

    // Lays the tiles out in centered rows and returns the list's size.
    Size Arrange(int maxWidth)
    {
        int pad = Px(10), header = Px(32), height = Px(150), x = pad, y = pad + (filter == "" ? 0 : Px(30));
        var rows = new List<List<Tile>> { new() };
        foreach (var t in tiles!)
        {
            int width = Math.Clamp(height * t.Ratio.Width / t.Ratio.Height, Px(130), Px(290));
            var fit = Math.Min((float)width / t.Ratio.Width, (float)height / t.Ratio.Height);
            var preview = new Size((int)(t.Ratio.Width * fit), (int)(t.Ratio.Height * fit));
            if (x + width + 3 * pad > maxWidth && rows[^1].Count > 0)
            {
                rows.Add(new());
                x = pad;
                y += header + height + 2 * pad;
            }
            t.Bounds = new(x, y, width + 2 * pad, header + height + pad);
            t.Preview = new(new(x + pad + (width - preview.Width) / 2, y + header + (height - preview.Height) / 2), preview);
            rows[^1].Add(t);
            x += t.Bounds.Width + pad;
        }
        int total = rows.Max(r => r[^1].Bounds.Right) + pad;
        foreach (var row in rows)
        {
            int shift = (total - pad - row[^1].Bounds.Right) / 2;
            foreach (var t in row) { t.Bounds.Offset(shift, 0); t.Preview.Offset(shift, 0); }
        }
        return new(total, rows[^1][0].Bounds.Bottom + pad);
    }

    void CloseList()
    {
        Visible = false;
        foreach (var t in all)
        {
            if (t.Thumb != IntPtr.Zero) DwmUnregisterThumbnail(t.Thumb);
            t.Icon?.Dispose();
        }
        tiles = null;
        all = [];
        filter = "";
        held = dragging = false;
        pressed = chosen = hovered = closePressed = null;
        closing.Stop();
        Cursor = Cursors.Default;
        animation.Stop();
        Land();
        covered = IntPtr.Zero;
    }

    static void Activate(IntPtr hwnd)
    {
        if (IsIconic(hwnd)) ShowWindowAsync(hwnd, 9); // SW_RESTORE
        MaskKey(); // Windows only grants the foreground to the process behind the last input
        SetForegroundWindow(hwnd);
    }

    // Activate before closing: hiding a foreground list would activate a random window and break the order.
    void Cancel()
    {
        if (covered != IntPtr.Zero) Activate(covered);
        CloseList();
    }

    void Commit()
    {
        if (tiles?.Count > 0) Activate(tiles[index].Window.Target);
        CloseList();
    }

    // Keeps the list open when Alt is released. It takes the focus so that clicking elsewhere closes it.
    void Hold()
    {
        open = false;
        if (!Visible) return;
        held = true;
        if (covered == IntPtr.Zero) covered = all[0].Window.Target;
        Activate(Handle);
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (held && !groupMenu.Visible) CloseList();
    }

    int TileAt(Point p) => tiles?.FindIndex(t => t.Bounds.Contains(p)) ?? -1;

    protected override void OnMouseDown(MouseEventArgs e)
    {
        int i = TileAt(e.Location);
        if (e.Button is not (MouseButtons.Left or MouseButtons.Right) || i < 0 || chosen != null) return;
        if (e.Button == MouseButtons.Left && CloseBox(tiles![i].Bounds).Contains(e.Location))
        {
            closePressed = tiles[i];
            return;
        }
        pressed = tiles![i];
        animation.Start();
        pressedAt = e.Location;
        grabbed = new(e.X - pressed.Bounds.X, e.Y - pressed.Bounds.Y);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        Hover(e.Location);
        if (pressed == null || e.Button != MouseButtons.Left || filter != "") return; // no reordering of a partial list
        var min = SystemInformation.DragSize; // below this, it is a click
        if (!dragging && Math.Abs(e.X - pressedAt.X) < min.Width && Math.Abs(e.Y - pressedAt.Y) < min.Height) return;
        if (!dragging)
        {
            dragging = true;
            hovered = null;
            Cursor = Cursors.SizeAll;
            before = [.. tiles!];
            Lift(pressed);
            Hold();
        }
        ghost.Location = PointToScreen(e.Location) - grabbed;
        int over = TileAt(e.Location);
        if (over >= 0)
        {
            var tile = tiles![over].Bounds;
            var order = tiles.Where(t => t != pressed).ToList();
            int to = order.IndexOf(tiles[over]);
            if (to < 0) return; // over its own place
            order.Insert(e.X > tile.Left + tile.Width / 2 ? to + 1 : to, pressed);
            Reorder(order);
        }
        else if (!ClientRectangle.Contains(e.Location)) Reorder(before); // between two tiles, keep the last place
    }

    void Reorder(List<Tile> order)
    {
        if (order.SequenceEqual(tiles!)) return;
        var selected = tiles![index];
        all = tiles = [.. order];
        index = tiles.IndexOf(selected);
        Place();
        animation.Start();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        Hover(new(-1, -1));
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (closePressed != null)
        {
            var tile = closePressed;
            closePressed = null;
            if (tiles!.Contains(tile) && CloseBox(tile.Bounds).Contains(e.Location)) CloseWindow(tile);
            return;
        }
        if (dragging)
        {
            dragging = false;
            pressed = null;
            Cursor = Cursors.Default;
            var order = tiles!.ConvertAll(t => t.Window.Root);
            recent = order.Concat(recent.Except(order)).ToList();
            landing = ghost.Location;
            animation.Start();
            return;
        }
        pressed = null;
        animation.Start();
        int clicked = TileAt(e.Location);
        if (clicked < 0 || chosen != null) return;
        index = clicked;
        if (e.Button == MouseButtons.Left)
        {
            open = false;
            chosen = tiles![clicked]; // activated by Animate, when the bounce ends
        }
        else if (e.Button == MouseButtons.Right)
        {
            Hold();
            Invalidate();
            menuAt = Cursor.Position;
            FillGroupMenu(tiles![clicked].Window.Root, false);
            BeginInvoke(ShowGroupMenu); // after Hold's mask key, which would close the menu
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (filter != "")
        {
            using var font = new Font("Segoe UI", Math.Max(1, 15 * scale), GraphicsUnit.Pixel);
            TextRenderer.DrawText(e.Graphics, $"Search: {filter}", font, new Rectangle(0, Px(6), ClientSize.Width, Px(30)), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
        for (int i = 0; i < tiles?.Count; i++)
            if (tiles[i] != lifted) PaintTile(e.Graphics, tiles[i], tiles[i].Offset, i == index);
    }

    void PaintTile(Graphics g, Tile t, Size offset, bool selected)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        Rectangle bounds = Zoomed(t, t.Bounds, offset), preview = Zoomed(t, t.Preview, offset);
        Color? color = GroupOf(t.Window.Root) is >= 0 and var c ? Colors[c].Color : null;
        if (selected || color != null)
        {
            using var path = new GraphicsPath();
            path.AddRoundedRectangle(bounds, new Size(Px(12), Px(12)));
            using var fill = new SolidBrush(Color.FromArgb(selected ? 130 : 70, color ?? Color.Gray));
            using var border = new Pen(selected ? Color.White : color!.Value, Math.Max(2, (selected ? 4 : 2) * scale));
            g.FillPath(fill, path);
            g.DrawPath(border, path);
        }
        int icon = Px(18), left = bounds.Left + Px(10), header = Px(32);
        g.DrawImage(t.Icon!, left, bounds.Top + (header - icon) / 2, icon, icon);
        var close = CloseBox(bounds);
        if (t == hovered)
        {
            using var back = new SolidBrush(overClose ? Color.FromArgb(196, 43, 28) : Color.FromArgb(90, 90, 90));
            using var cross = new Pen(Color.White, Math.Max(1, 1.5f * scale));
            g.FillRectangle(back, close);
            var x = Rectangle.Inflate(close, -Px(8), -Px(8));
            g.DrawLine(cross, x.Left, x.Top, x.Right, x.Bottom);
            g.DrawLine(cross, x.Left, x.Bottom, x.Right, x.Top);
        }
        var text = Rectangle.FromLTRB(left + icon + Px(6), bounds.Top, t == hovered ? close.Left - Px(4) : bounds.Right - Px(8), bounds.Top + header);
        using var font = new Font("Segoe UI", Math.Max(1, 13 * scale), GraphicsUnit.Pixel);
        string number = tiles!.IndexOf(t) is < 9 and var n ? $"{n + 1}  " : "";
        TextRenderer.DrawText(g, number + (color != null ? "\u25CF " : "") + t.Title, font, text, Color.White,
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        if (t.Thumb != IntPtr.Zero) return;
        int big = Px(56);
        g.DrawImage(t.Icon!, preview.Left + (preview.Width - big) / 2, preview.Top + (preview.Height - big) / 2, big, big);
    }
}
