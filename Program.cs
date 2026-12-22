// Replaces Alt+Tab: activating a window of a group brings the whole group to the front of the list, right behind it.
// Alt+Tab / Alt+Shift+Tab: navigate, Esc: cancel. Ctrl+Alt+G (can be changed): pick the color (the group) of the active window.
// Mouse: click the tray icon to open the list, then click: activate, right-click: pick the color, drag: reorder, X: close the window.
// Keys while the list is open: 1-9: activate, letters: search, Del: close the window, Left/Right: navigate, Enter: activate.
// shortcut: groups are forgotten on exit, except "Always for this application"; save them by title if that becomes a problem.
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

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

// The state and the startup; the rest is in Native.cs, Tray.cs, Groups.cs and List.cs.
partial class Switcher : Form
{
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
            if (!done && reopenMenu && IsIconic(covered))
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

    protected override void Dispose(bool disposing)
    {
        if (disposing) tray.Dispose(); // otherwise the icon stays visible after exit
        base.Dispose(disposing);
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
}
