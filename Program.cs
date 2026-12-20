// Replaces Alt+Tab: activating a window of a group brings the whole group to the front of the list, right behind it.
// Alt+Tab / Alt+Shift+Tab: navigate, Esc: cancel. Ctrl+Alt+G: pick the color (the group) of the active window.
// Mouse: click the tray icon to open the list, then click: activate, right-click: pick the color, drag: reorder, X: close the window.
// shortcut: groups are forgotten on exit; save them by application and title if that becomes a problem.
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using Microsoft.Win32;

ApplicationConfiguration.Initialize();
if (args is [var arg] && int.TryParse(arg, out int previous)) // restarted as administrator: wait for the previous instance to release Ctrl+Alt+G
{
    try { Process.GetProcessById(previous).WaitForExit(5000); }
    catch (ArgumentException) { } // already closed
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
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", SettingsKey = @"Software\GreaterAltTab";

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

    static readonly Bitmap[] Swatches = Array.ConvertAll(Colors, c =>
    {
        var swatch = new Bitmap(16, 16);
        using var g = Graphics.FromImage(swatch);
        g.Clear(c.Color);
        return swatch;
    });

    readonly Dictionary<IntPtr, int> group = []; // window -> index in Colors
    readonly ContextMenuStrip groupMenu = new();
    bool reopenMenu;
    List<IntPtr> recent; // most recent first
    List<Tile>? tiles;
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

        if (!RegisterHotKey(Handle, 1, 0x1 | 0x2 | 0x4000, 'G')) // Alt | Ctrl | no repeat
            throw new Win32Exception(0, "Ctrl+Alt+G is already taken. GreaterAltTab may already be running (icon near the clock).");
        if (SetWinEventHook(3, 3, IntPtr.Zero, onForeground, 0, 0, 0) == IntPtr.Zero) // EVENT_SYSTEM_FOREGROUND
            throw new Win32Exception(0, "Cannot track the active window.");
        if (SetWindowsHookEx(13, onKey, GetModuleHandle(null), 0) == IntPtr.Zero) // WH_KEYBOARD_LL
            throw new Win32Exception(Marshal.GetLastWin32Error());
        recent = ListWindows().ConvertAll(w => w.Root);
    }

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
        var clear = new ToolStripMenuItem("", null, (_, _) => group.Clear());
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
        using (var settings = Registry.CurrentUser.OpenSubKey(SettingsKey)) followActive = settings?.GetValue("FollowActive") is 1;
        var follow = new ToolStripMenuItem("Show list on the active window's screen") { CheckOnClick = true, Checked = followActive };
        follow.CheckedChanged += (_, _) =>
        {
            followActive = follow.Checked;
            using var settings = Registry.CurrentUser.CreateSubKey(SettingsKey);
            settings.SetValue("FollowActive", followActive ? 1 : 0);
        };
        var menu = new ContextMenuStrip();
        menu.Items.AddRange([pause, clear, follow, startup, admin, new ToolStripSeparator(), new ToolStripMenuItem("Quit", null, (_, _) => Application.Exit())]);
        menu.Opening += (_, _) =>
        {
            ForgetClosed();
            clear.Text = $"Clear groups ({group.Count})";
            clear.Enabled = group.Count > 0;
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
        if (group.TryGetValue(active, out int color)) front.AddRange(recent.Where(w => w != active && group.TryGetValue(w, out int c) && c == color));
        recent = front.Concat(recent.Except(front)).Where(IsWindow).ToList();
        ForgetClosed();
    }

    void ForgetClosed() { foreach (var w in group.Keys) if (!IsWindow(w)) group.Remove(w); }

    void ChooseGroup()
    {
        IntPtr hwnd = Root(GetForegroundWindow());
        if (Visible || !ListWindows().Exists(w => w.Root == hwnd)) return; // desktop, taskbar, or this menu already open
        FillGroupMenu(hwnd);
        covered = GetForegroundWindow();
        reopenMenu = IsFullscreen(covered);
        ShowGroupMenu();
    }

    void FillGroupMenu(IntPtr hwnd)
    {
        ForgetClosed();
        int current = group.GetValueOrDefault(hwnd, -1);
        while (groupMenu.Items.Count > 0) groupMenu.Items[0].Dispose(); // also removes it from the menu
        for (int i = 0; i < Colors.Length; i++)
        {
            int color = i;
            string count = group.Values.Count(c => c == color) is > 0 and var n ? $" ({n})" : "";
            groupMenu.Items.Add(new ToolStripMenuItem(Colors[i].Name + count, Swatches[i], (_, _) => { group[hwnd] = color; Invalidate(); }) { Checked = color == current });
        }
        groupMenu.Items.Add(new ToolStripSeparator());
        groupMenu.Items.Add(new ToolStripMenuItem("&No group", null, (_, _) => { group.Remove(hwnd); Invalidate(); }) { Checked = current < 0 });
    }

    void ShowGroupMenu()
    {
        groupMenu.Show(Cursor.Position);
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
            if ((open || held) && !groupMenu.Visible && down && key.Vk == 0x1B)
            {
                open = false;
                BeginInvoke(Cancel);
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
            if (IsIconic(source) || DwmRegisterThumbnail(Handle, source, out t.Thumb) != 0) continue; // minimized: its icon is enough
            if (DwmQueryThumbnailSourceSize(t.Thumb, out var size) == 0 && size.Width > 0 && size.Height > 0) t.Ratio = size;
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

    void Place()
    {
        GetDpiForMonitor(MonitorFromPoint(screen.Location, 2), 0, out uint dpi, out _);
        Size area;
        var corner = Location;
        // Too many windows for the screen: shrink until everything fits.
        for (scale = Math.Max(dpi, 96) / 96f; (area = Arrange(screen.Width * 9 / 10)).Height > screen.Height * 9 / 10 && scale > 0.2f;) scale *= 0.9f;
        Bounds = new(screen.X + (screen.Width - area.Width) / 2, screen.Y + (screen.Height - area.Height) / 2, area.Width, area.Height);
        // The list changes size while staying centered: the tiles must not jump with it.
        foreach (var t in tiles!) t.Shown += new SizeF(corner.X - Left, corner.Y - Top);
    }

    void ShowThumbs()
    {
        foreach (var t in tiles!) ShowThumb(t.Thumb, Zoomed(t, t.Preview, t.Offset), t != lifted);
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

    void CloseWindow(Tile tile)
    {
        Hold();
        // Only asks, so the application can still offer to save. Refused for an administrator window if we are not one.
        if (!PostMessageW(tile.Window.Target, WM_CLOSE, 0, 0)) return;
        tile.Closing = true;
        animation.Start();
        closing.Start();
    }

    void CheckClosing()
    {
        foreach (var t in tiles!.Where(t => t.Closing).ToList())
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
        if (!tiles!.Exists(t => t.Closing)) closing.Stop();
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
        tiles.RemoveAt(at);
        before.Remove(tile);
        if (tile.Thumb != IntPtr.Zero) DwmUnregisterThumbnail(tile.Thumb);
        tile.Icon?.Dispose();
        if (tiles.Count == 0)
        {
            CloseList();
            return;
        }
        index = selected == tile ? Math.Min(at, tiles.Count - 1) : tiles.IndexOf(selected);
        if (covered == tile.Window.Target) covered = tiles[0].Window.Target; // Esc must go back to a window that still exists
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
        int pad = Px(10), header = Px(32), height = Px(150), x = pad, y = pad;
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
        foreach (var t in tiles ?? [])
        {
            if (t.Thumb != IntPtr.Zero) DwmUnregisterThumbnail(t.Thumb);
            t.Icon?.Dispose();
        }
        tiles = null;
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
        if (covered == IntPtr.Zero) covered = tiles![0].Window.Target;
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
        if (pressed == null || e.Button != MouseButtons.Left) return;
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
        tiles = [.. order];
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
            FillGroupMenu(tiles![clicked].Window.Root);
            BeginInvoke(ShowGroupMenu); // after Hold's mask key, which would close the menu
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        for (int i = 0; i < tiles?.Count; i++)
            if (tiles[i] != lifted) PaintTile(e.Graphics, tiles[i], tiles[i].Offset, i == index);
    }

    void PaintTile(Graphics g, Tile t, Size offset, bool selected)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        Rectangle bounds = Zoomed(t, t.Bounds, offset), preview = Zoomed(t, t.Preview, offset);
        Color? color = group.TryGetValue(t.Window.Root, out int c) ? Colors[c].Color : null;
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
        TextRenderer.DrawText(g, (color != null ? "\u25CF " : "") + t.Title, font, text, Color.White,
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        if (t.Thumb != IntPtr.Zero) return;
        int big = Px(56);
        g.DrawImage(t.Icon!, preview.Left + (preview.Width - big) / 2, preview.Top + (preview.Height - big) / 2, big, big);
    }
}
