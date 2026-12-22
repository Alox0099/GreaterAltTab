// The groups: their colors, the rules of the applications, the menu that picks them.
using System.Drawing.Drawing2D;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

partial class Switcher
{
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

    // Many applications are updated into a new folder, such as app-1.0.9275: without its version, the path stays the same.
    static string Unversioned(string exe) => Regex.Replace(exe, @"\d+(\.\d+)+", "*");

    static string ExeOf(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out uint pid);
        IntPtr process = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
        if (process == IntPtr.Zero) return "";
        var path = new StringBuilder(1024);
        int size = path.Capacity;
        bool ok = QueryFullProcessImageNameW(process, 0, path, ref size);
        CloseHandle(process);
        return ok ? Unversioned(path.ToString()) : "";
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
}
