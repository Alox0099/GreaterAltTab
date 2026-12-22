// The icon near the clock and its settings: shortcut, startup with Windows, updates.
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security;
using System.Text.Json;
using Microsoft.Win32;

partial class Switcher
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", SettingsKey = @"Software\GreaterAltTab", RulesKey = SettingsKey + @"\Rules";
    const string Releases = "https://github.com/Alox0099/GreaterAltTab/releases/latest", LatestApi = "https://api.github.com/repos/Alox0099/GreaterAltTab/releases/latest";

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
        using (var saved = Registry.CurrentUser.OpenSubKey(RulesKey, true))
            foreach (string exe in saved?.GetValueNames() ?? [])
            {
                if (saved!.GetValue(exe) is not int color || color < 0 || color >= Colors.Length) continue;
                string key = Unversioned(exe);
                rules[key] = color;
                if (key == exe) continue;
                saved.SetValue(key, color); // saved with its version by 1.2.0 or older
                saved.DeleteValue(exe);
            }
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
}
