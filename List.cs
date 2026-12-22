// The Alt+Tab list: its windows, keyboard, mouse, animations and drawing.
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

partial class Switcher
{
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
        if (tiles.Count == 0)
        {
            tiles = null;
            return;
        }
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
