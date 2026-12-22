# Real test: opens 4 windows and sends real Alt+Tabs, clicks and drags. Do not touch the keyboard or mouse meanwhile.
# Build first: dotnet build -c Release. Quit the application if it is running.
# -Only mouse,drag: only these sections (keyboard, typing, groups, rules, startup, actions, shortcut, game, minimized, mouse, drag, close, screen, admin); all by default.
# -Capture <file.png>: saves a picture of the list during a drag.
# -Exe <path>: tests another build, such as the installed one.
param([string[]]$Only, [string]$Capture, [string]$Exe = "$PSScriptRoot\bin\Release\net10.0-windows\GreaterAltTab.exe")
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
Add-Type -Namespace T -Name U -MemberDefinition @'
[DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
[DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
[DllImport("user32.dll")] public static extern IntPtr GetTopWindow(IntPtr h);
[DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint cmd);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string t);
[DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, int[] r);
[DllImport("user32.dll")] public static extern void mouse_event(uint flags, int x, int y, int d, UIntPtr e);
[DllImport("user32.dll")] public static extern IntPtr FindWindowEx(IntPtr p, IntPtr a, string c, string t);
[DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint p);
[DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
[DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
[DllImport("ntdll.dll")] public static extern int NtSuspendProcess(IntPtr p);
[DllImport("ntdll.dll")] public static extern int NtResumeProcess(IntPtr p);
'@
function Wait-Ui($ms) { $end = [DateTime]::Now.AddMilliseconds($ms); while ([DateTime]::Now -lt $end) { [Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 10 } }
function Send-Down($vk) { [T.U]::keybd_event($vk, 0, 0, [UIntPtr]::Zero) }
function Send-Up($vk) { [T.U]::keybd_event($vk, 0, 2, [UIntPtr]::Zero) }
function Send-AltTab($count) {
    Send-Down 0xA4; Wait-Ui 50
    try { 1..$count | ForEach-Object { Send-Down 0x09; Send-Up 0x09; Wait-Ui 150 } } finally { Send-Up 0xA4 }
    Wait-Ui 700
}
function Set-Active($form) {
    foreach ($try in 1..5) {
        # Windows only allows changing the foreground after keyboard input; the (unused) 0xE8 key
        # keeps Alt alone from opening the system menu, whose modal loop would block the test.
        Send-Down 0x12; Send-Down 0xE8; Send-Up 0xE8; Send-Up 0x12
        [void][T.U]::SetForegroundWindow($form.Handle); Wait-Ui 300
        if ([T.U]::GetForegroundWindow() -eq $form.Handle) { return }
    }
    throw "Cannot activate window $($form.Text)"
}
function Assert-Active($expected, $step) {
    $active = $names[[T.U]::GetForegroundWindow()]
    $ok = $active -eq $expected
    "{0} {1,-12} expected {2}, got {3}" -f ($ok ? 'OK   ' : 'FAIL '), $step, $expected, $active
    if (-not $ok) { $script:failed = $true }
}

function Send-Key($vk) { Send-Down $vk; Send-Up $vk; Wait-Ui 150 }
$hotkeyVk = 0x47 # G
function Open-GroupMenu($form) {
    Set-Active $form
    Send-Down 0x11; Send-Down 0x12; Send-Down $hotkeyVk; Send-Up $hotkeyVk; Send-Up 0x12; Send-Up 0x11; Wait-Ui 500
}
function Set-Group($form, $key) { # Ctrl+Alt+G then the menu letter
    Open-GroupMenu $form
    Send-Key ([byte][char]$key); Wait-Ui 250
    if ([T.U]::GetForegroundWindow() -ne $form.Handle) { throw "The menu did not give the focus back to window $($form.Text)" }
}
function Get-ListImage { # picture of the open list, and its position
    $r = [int[]]::new(4); [void][T.U]::GetWindowRect([T.U]::FindWindow([NullString]::Value, 'GreaterAltTab'), $r)
    $bmp = [Drawing.Bitmap]::new($r[2] - $r[0], $r[3] - $r[1])
    [Drawing.Graphics]::FromImage($bmp).CopyFromScreen($r[0], $r[1], 0, 0, $bmp.Size)
    $bmp, $r
}

function Find-Tile($color) { # left and right edges of a thumbnail in the list, found by its color
    $bmp, $r = Get-ListImage; $argb = [Drawing.Color]::FromName($color).ToArgb()
    for ($y = 0; $y -lt $bmp.Height; $y += 8) {
        $xs = for ($x = 0; $x -lt $bmp.Width; $x += 8) { if ($bmp.GetPixel($x, $y).ToArgb() -eq $argb) { $x } }
        if ($xs) { return [Drawing.Point]::new($r[0] + $xs[0], $r[1] + $y + 20), [Drawing.Point]::new($r[0] + $xs[-1], $r[1] + $y + 20) }
    }
    throw "Thumbnail $color not found"
}
function Send-Mouse($flags) { [T.U]::mouse_event($flags, 0, 0, 0, [UIntPtr]::Zero) } # 2 4 = left, 8 16 = right
function Click-Three($down, $up) {
    $mouse = [Windows.Forms.Cursor]::Position
    [Windows.Forms.Cursor]::Position = (Find-Tile 'Magenta')[0]
    Send-Mouse $down; Send-Mouse $up; Wait-Ui 400
    [Windows.Forms.Cursor]::Position = $mouse
}
function Click-Close($color) { # the X is above the right end of the thumbnail
    $mouse = [Windows.Forms.Cursor]::Position; $right = (Find-Tile $color)[1]
    [Windows.Forms.Cursor]::Position = [Drawing.Point]::new($right.X - 6, $right.Y - 73); Wait-Ui 100
    if ($Capture) { (Get-ListImage)[0].Save($Capture) }
    Send-Mouse 2; Send-Mouse 4; Wait-Ui 600
    [Windows.Forms.Cursor]::Position = $mouse
}
function Drag-Tile($from, $points) { # goes through each point before releasing
    $mouse = [Windows.Forms.Cursor]::Position
    [Windows.Forms.Cursor]::Position = $from; Wait-Ui 50; Send-Mouse 2
    foreach ($to in $points) {
        foreach ($i in 1..5) { [Windows.Forms.Cursor]::Position = [Drawing.Point]::new($from.X + ($to.X - $from.X) * $i / 5, $from.Y + ($to.Y - $from.Y) * $i / 5); Wait-Ui 40 }
        $from = $to
    }
    $b = [Drawing.Bitmap]::new(1, 1); [Drawing.Graphics]::FromImage($b).CopyFromScreen($from.X + 10, $from.Y + 10, 0, 0, $b.Size)
    Assert-True ($b.GetPixel(0, 0).ToArgb() -eq [Drawing.Color]::Magenta.ToArgb()) 'thumbnail under the mouse'
    if ($Capture) { (Get-ListImage)[0].Save($Capture) }
    Send-Mouse 4; Wait-Ui 600 # time to land
    [Windows.Forms.Cursor]::Position = $mouse
}
function Open-List { Send-Down 0xA4; Send-Down 0x09; Send-Up 0x09; Wait-Ui 500 }
function Send-Escape { Send-Down 0x1B; Send-Up 0x1B; Wait-Ui 400 }
function Assert-Steps($steps, $label) { foreach ($s in $steps) { Send-AltTab $s[0]; Assert-Active $s[1] "$label, $($s[0])x" } }
function Assert-True($ok, $step) { "{0} {1}" -f ($ok ? 'OK   ' : 'FAIL '), $step; if (-not $ok) { $script:failed = $true } }

function Click-Tray($message = 0x202) { # left click on the tray icon (0x205: right), sent as the taskbar would
    $w = [IntPtr]::Zero
    while (($w = [T.U]::FindWindowEx(0, $w, [NullString]::Value, [NullString]::Value)) -ne 0) {
        $owner = 0; [void][T.U]::GetWindowThreadProcessId($w, [ref]$owner)
        if ($owner -eq $proc.Id) { [void][T.U]::PostMessage($w, 0x800, 0, $message) }
    }
    Wait-Ui 500
}
function Click-Item($name) { # clicks an item of the menu currently open
    Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
    $ae = [Windows.Automation.AutomationElement]
    $mine = [Windows.Automation.PropertyCondition]::new($ae::ProcessIdProperty, $proc.Id)
    $named = [Windows.Automation.PropertyCondition]::new($ae::NameProperty, $name)
    $item = $ae::RootElement.FindAll('Children', $mine) | ForEach-Object { $_.FindFirst('Descendants', $named) } | Where-Object { $_ } | Select-Object -First 1
    if (-not $item) { throw "Menu item '$name' not found" }
    # In the background: the call only returns once a dialog opened by the item is closed.
    [void][powershell]::Create().AddScript({ param($i) $i.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() }).AddArgument($item).BeginInvoke()
    Wait-Ui 800
}
function Click-Menu($name) { Click-Tray 0x205; Click-Item $name }
function Assert-List($expected, $step) {
    $shown = [T.U]::IsWindowVisible([T.U]::FindWindow([NullString]::Value, 'GreaterAltTab'))
    "{0} {1,-12} list visible: expected {2}, got {3}" -f ($shown -eq $expected ? 'OK   ' : 'FAIL '), $step, $expected, $shown
    if ($shown -ne $expected) { $script:failed = $true }
}

# Each section starts with a fresh application, no groups, in order 1 2 3 4.
# Steps: number of Tabs (Alt held), expected window; in comments, the order afterwards.
$sections = [ordered]@{
    keyboard = {
        Set-Group $forms[1] 'B'; Set-Group $forms[0] 'B'
        Open-List; Send-Escape; Send-Up 0xA4; Wait-Ui 100
        Assert-Active '1' 'Esc'
        Assert-Steps @(
            @(2, '3'), # 3 1 2 4
            @(3, '4'), # 4 3 1 2
            @(2, '1'), # 1 2 4 3
            @(1, '2'), # 2 1 4 3
            @(2, '4'), # 4 2 1 3
            @(1, '2'), # 2 1 4 3
            @(3, '3'), # 3 2 1 4
            @(3, '4')  # 4 3 2 1
        ) 'Alt+Tab'
        # Lagging application: it must not miss any window change (1 then 3).
        [void][T.U]::NtSuspendProcess($proc.Handle)
        try { foreach ($i in 0, 2) { [void][T.U]::SetForegroundWindow($forms[$i].Handle); Wait-Ui 100 } } finally { [void][T.U]::NtResumeProcess($proc.Handle) }
        Wait-Ui 300
        Assert-Steps @(, @(1, '1')) 'lagging'
    }
    typing = {
        Open-List; Send-Key 0x33; Send-Up 0xA4; Wait-Ui 300; Assert-Active '3' 'digit 3'; Assert-List $false 'digit 3' # 3 1 2 4
        $forms[1].Text = 'Zebra Qwx'; $forms[3].Text = "$([char]0xC9)clair Qwx"
        Open-List; foreach ($k in 'QWX'.ToCharArray()) { Send-Key ([byte]$k) }; Send-Up 0xA4; Wait-Ui 400; Assert-Active '2' 'search qwx' # 2 3 1 4
        Open-List; foreach ($k in 'ECLAIR'.ToCharArray()) { Send-Key ([byte]$k) }; Send-Up 0xA4; Wait-Ui 400; Assert-Active '4' 'search without accent' # 4 2 3 1
        Open-List; foreach ($k in 'QWXZ'.ToCharArray()) { Send-Key ([byte]$k) }; Send-Up 0xA4; Wait-Ui 400; Assert-Active '2' 'letter without match' # 2 4 3 1
        Open-List; foreach ($k in 'ECL'.ToCharArray()) { Send-Key ([byte]$k) }; 1..3 | ForEach-Object { Send-Key 8 }; Send-Key 0x33; Send-Up 0xA4; Wait-Ui 400; Assert-Active '3' 'search erased' # 3 2 4 1
        Open-List; Send-Key 0x2E; Wait-Ui 400; Send-Up 0xA4; Wait-Ui 400 # Del closes 2 and selects 4
        Assert-True $forms[1].IsDisposed 'Del closes the window'; Assert-Active '4' 'Del'
    }
    rules = {
        $saved = 'HKCU:\Software\GreaterAltTab\Rules'; $me = (Get-Process -Id $PID).Path -replace '\d+(\.\d+)+', '*'; $old = 'C:\GreaterAltTab test\app-1.0.1\x.exe'; $new = 'C:\GreaterAltTab test\app-*\x.exe'
        if ($null -ne (Get-ItemProperty $saved -ErrorAction Ignore).$me) { 'A rule already exists for PowerShell: not tested'; return }
        try {
            Set-Group $forms[0] 'B'; Set-Group $forms[0] 'A'
            Set-ItemProperty $saved $old 2 # as saved by 1.2.0
            Stop-Process -Id $proc.Id; $proc.WaitForExit(); $script:proc = Start-Process $Exe -PassThru; Wait-Ui 1800
            Set-Group $forms[2] 'N'; Set-Group $forms[1] 'N'; Set-Active $forms[0] # 1 4 2 3: 4 got its group from the rule
            Assert-Steps @(@(1, '4'), @(2, '2')) 'rule after a restart'
            $kept = (Get-Item $saved).Property; Assert-True ($new -in $kept -and $old -notin $kept) 'version removed from a saved rule'
        } finally { if (Test-Path $saved) { foreach ($rule in $me, $old, $new) { Remove-ItemProperty $saved $rule -ErrorAction Ignore } } }
    }
    startup = { # the administrator case is in the admin section
        if ([Environment]::IsPrivilegedProcess -or (Get-ScheduledTask GreaterAltTab -ErrorAction Ignore)) { 'Administrator, or startup task present: not tested'; return }
        $run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'; $before = (Get-ItemProperty $run).GreaterAltTab
        try {
            Remove-ItemProperty $run GreaterAltTab -ErrorAction Ignore
            Click-Menu 'Start with Windows'; Assert-True ((Get-ItemProperty $run).GreaterAltTab -eq "`"$($proc.Path)`"") 'startup added'
            Click-Menu 'Start with Windows'; Assert-True ($null -eq (Get-ItemProperty $run).GreaterAltTab) 'startup removed'
        } finally { if ($before) { Set-ItemProperty $run GreaterAltTab $before } else { Remove-ItemProperty $run GreaterAltTab -ErrorAction Ignore } }
    }
    actions = {
        Set-Group $forms[1] 'B'
        $forms[0].Left = 600; Open-GroupMenu $forms[0]; $m = [int[]]::new(4); [void][T.U]::GetWindowRect([T.U]::GetForegroundWindow(), $m)
        $dx = ($m[0] + $m[2]) / 2 - $forms[0].Left - $forms[0].Width / 2; $dy = ($m[1] + $m[3]) / 2 - $forms[0].Top - $forms[0].Height / 2
        Assert-True ([Math]::Abs($dx) -le 2 -and [Math]::Abs($dy) -le 2 -and $m[2] - $m[0] -gt 400) "palette centered on the window ($dx, $dy)"
        Send-Key 0x27; Send-Key 0x0D; Wait-Ui 250 # Right, Enter: blue
        Open-GroupMenu $forms[0]; Send-Key 0x4D; Wait-Ui 500 # M
        Assert-True ($forms[0].WindowState -eq 'Minimized' -and $forms[1].WindowState -eq 'Minimized' -and $forms[2].WindowState -ne 'Minimized') 'group minimized'
        $forms[0].WindowState = 'Normal'; $forms[1].WindowState = 'Normal'; Wait-Ui 300
        Open-GroupMenu $forms[0]; Click-Item 'Close group (2)'
        Assert-True ($forms[0].IsDisposed -and $forms[1].IsDisposed -and -not $forms[2].IsDisposed -and -not $forms[3].IsDisposed) 'group closed'
    }
    shortcut = {
        $key = 'HKCU:\Software\GreaterAltTab'; $old = (Get-ItemProperty $key -ErrorAction Ignore).Hotkey
        if ($old) { 'The shortcut was already changed: not tested'; return }
        try {
            Click-Menu 'Change group shortcut (Ctrl+Alt+G)...'
            Send-Down 0x11; Send-Down 0x12; Send-Key 0x48; Send-Up 0x12; Send-Up 0x11; Wait-Ui 400 # Ctrl+Alt+H
            Assert-True ((Get-ItemProperty $key).Hotkey -eq [int][Windows.Forms.Keys]'Control, Alt, H') 'shortcut saved'
            $script:hotkeyVk = 0x48; Set-Group $forms[3] 'B'; Set-Group $forms[0] 'B' # 1 4 2 3
            Assert-Steps @(@(2, '2'), @(1, '1'), @(1, '4')) 'new shortcut' # 2 1 4 3, 1 4 2 3
        } finally { $script:hotkeyVk = 0x47; Remove-ItemProperty $key Hotkey -ErrorAction Ignore }
    }
    groups = {
        Set-Group $forms[1] 'B'; Set-Group $forms[0] 'B'; Set-Group $forms[3] 'E'; Set-Group $forms[2] 'E' # 3 4 1 2
        Assert-Steps @(@(2, '1'), @(3, '4'), @(1, '3'), @(2, '1')) '2 groups' # 1 2 3 4, 4 3 1 2, 3 4 1 2, 1 2 3 4
        Set-Group $forms[2] 'N' # 3 leaves green: activating 4 must not bring it back
        Assert-Steps @(@(2, '1'), @(3, '4'), @(1, '1')) '3 removed' # 1 2 3 4, 4 1 2 3
    }
    game = { # fake exclusive fullscreen game: it minimizes itself when it loses the focus
        Set-Group $forms[3] 'E' # 4 1 2 3
        $game = [Windows.Forms.Form]@{ Text = '5'; FormBorderStyle = 'None'; StartPosition = 'Manual'; Bounds = [Windows.Forms.Screen]::PrimaryScreen.Bounds; BackColor = 'Black' }
        try {
            $game.Show(); $names[$game.Handle] = '5'
            Open-GroupMenu $game; $mouse = [Windows.Forms.Cursor]::Position # a fullscreen window that stays: one click closes the menu
            [Windows.Forms.Cursor]::Position = [Drawing.Point]::new(20, 20); Send-Mouse 2; Send-Mouse 4; Wait-Ui 500
            [Windows.Forms.Cursor]::Position = $mouse; Assert-Active '5' 'click beside the palette'; Set-Active $game
            $game.add_Deactivate({ $this.WindowState = 'Minimized' })
            Set-Group $game 'E' # 5 4 1 2 3
            Assert-True ($game.WindowState -ne 'Minimized') 'game back after the menu'
            Open-List; Assert-True ($game.WindowState -eq 'Minimized') 'game minimized to show the list'
            Send-Escape; Send-Up 0xA4; Wait-Ui 200
            Assert-Active '5' 'game, Esc'; Assert-True ($game.WindowState -ne 'Minimized') 'game back after Esc'
            Assert-Steps @(@(1, '4'), @(1, '5'), @(3, '2')) 'game' # 4 5 1 2 3, 5 4 1 2 3
        } finally { $game.Close() }
    }
    minimized = {
        $forms[2].WindowState = 'Minimized'; Wait-Ui 500; Set-Active $forms[0]
        Open-List; Click-Three 2 4; Send-Up 0xA4; Wait-Ui 400 # fails if the image of 3 is not in the list
        Assert-Active '3' 'minimized, click'; Assert-True ($forms[2].WindowState -eq 'Normal') 'window restored'
        $forms[1].WindowState = 'Minimized'; Wait-Ui 500; Set-Active $forms[0] # 1 3 2 4
        Assert-Steps @(, @(2, '2')) 'minimized'; Assert-True ($forms[1].WindowState -eq 'Normal') 'window restored with the keyboard'
        $never = [Windows.Forms.Form]@{ Text = 'Qwxz'; WindowState = 'Minimized' } # never shown: Windows has no image of it
        try {
            $never.Show(); Wait-Ui 500; Set-Active $forms[0]
            Open-List; foreach ($k in 'QWXZ'.ToCharArray()) { Send-Key ([byte]$k) }; Wait-Ui 500 # only its tile is left
            $bmp = (Get-ListImage)[0]; Send-Escape; Send-Up 0xA4; Wait-Ui 200
            $light = 0; $total = 0
            for ($y = 0; $y -lt $bmp.Height; $y += 4) { for ($x = 0; $x -lt $bmp.Width; $x += 4) { $total++; if ($bmp.GetPixel($x, $y).GetBrightness() -gt 0.55) { $light++ } } }
            Assert-True ($light -lt $total / 5) "icon instead of the gray drawing ($light light points of $total)"
        } finally { $never.Close() }
    }
    mouse = {
        Set-Group $forms[1] 'B'; Set-Group $forms[0] 'B'
        Open-List; $mouse = [Windows.Forms.Cursor]::Position; $l, $r = Find-Tile 'Magenta'
        [Windows.Forms.Cursor]::Position = [Drawing.Point]::new($l.X + 40, $l.Y); Send-Mouse 2; Wait-Ui 300
        $l2, $r2 = Find-Tile 'Magenta'; Assert-True ($r2.X - $l2.X -lt $r.X - $l.X) 'thumbnail sinks when pressed'
        Send-Mouse 4; Wait-Ui 400; [Windows.Forms.Cursor]::Position = $mouse
        Send-Up 0xA4; Wait-Ui 300; Assert-Active '3' 'click'
        Set-Active $forms[1] # 2 1 3 4
        Open-List; Click-Three 8 16; Send-Up 0xA4; Wait-Ui 200 # right click: 3 joins blue, the list stays open without Alt
        Send-Down 0x42; Send-Up 0x42; Wait-Ui 400; Assert-List $true 'right click'
        Send-Escape; Assert-List $false 'Esc'; Assert-Active '2' 'Esc'
        Assert-Steps @(@(2, '3'), @(2, '1'), @(1, '3')) 'grouped' # 3 2 1 4, 1 3 2 4, 3 1 2 4
        Set-Active $forms[3]; Click-Tray; Assert-List $true 'tray'
        Click-Three 2 4; Assert-Active '3' 'tray, click'; Assert-List $false 'tray, click' # 3 1 2 4
        Click-Tray; Set-Active $forms[0]; Assert-List $false 'click elsewhere' # 1 3 2 4
        Assert-Steps @(, @(1, '3')) 'afterwards'
    }
    drag = {
        Open-List; Drag-Tile (Find-Tile 'Magenta')[0] (Find-Tile 'Aqua')[0] # 3 before 2: 1 3 2 4
        Send-Up 0xA4; Wait-Ui 200; Assert-List $true 'drag'
        Send-Escape; Assert-Active '1' 'Esc'
        Assert-Steps @(, @(1, '3')) 'to the left'
        Set-Active $forms[0] # 1 3 2 4
        Click-Tray; Drag-Tile (Find-Tile 'Magenta')[0] (Find-Tile 'Aqua')[1]; Send-Escape # 3 after 2: 1 2 3 4
        Assert-Steps @(@(1, '2'), @(2, '3')) 'to the right' # 2 1 3 4, 3 2 1 4
        Set-Active $forms[0] # 1 3 2 4
        Open-List; $right = (Find-Tile 'Aqua')[1]; $top = (Get-ListImage)[1][1]
        Drag-Tile (Find-Tile 'Magenta')[0] @($right, [Drawing.Point]::new($right.X, $top - 40)); Send-Up 0xA4 # dropped outside: nothing changes
        Send-Escape; Assert-Steps @(, @(1, '3')) 'dropped outside'
    }
    admin = { # run from an administrator PowerShell: the test windows and the application are then administrator too
        if (-not [Environment]::IsPrivilegedProcess) { 'PowerShell is not administrator: section not tested'; return }
        Assert-Steps @(@(2, '3'), @(1, '1')) 'admin windows' # 3 1 2 4, 1 3 2 4
        if (Get-ScheduledTask GreaterAltTab -ErrorAction Ignore) { 'Startup task already present: not tested'; return }
        if (-not $proc.Path.StartsWith("$env:ProgramFiles\")) {
            Click-Menu 'Start with Windows' # shows a message, which closes with the application
            Assert-True (-not (Get-ScheduledTask GreaterAltTab -ErrorAction Ignore)) 'administrator startup refused outside Program Files'
            return
        }
        Click-Menu 'Start with Windows'; $task = Get-ScheduledTask GreaterAltTab -ErrorAction Ignore
        try {
            Assert-True ($task.Principal.RunLevel -eq 'Highest' -and $task.Actions[0].Execute -eq $proc.Path -and $task.Settings.ExecutionTimeLimit -eq 'PT0S') 'startup task created as administrator'
            Click-Menu 'Start with Windows'
            Assert-True (-not (Get-ScheduledTask GreaterAltTab -ErrorAction Ignore)) 'startup task removed'
        } finally { Unregister-ScheduledTask GreaterAltTab -Confirm:$false -ErrorAction Ignore }
    }
    close = {
        Set-Active $forms[2]; Open-List; Click-Close 'Magenta'; Send-Up 0xA4; Wait-Ui 300 # 3 1 2 4: closes the active window
        Assert-True $forms[2].IsDisposed 'window closed'; Assert-List $true 'after closing'
        Send-Escape; Assert-Active '1' 'Esc'
        Assert-Steps @(@(2, '4'), @(2, '2')) 'without 3' # 4 1 2, 2 4 1
        # An application asking "Save changes?": its dialog must come to the front, and the window must stay.
        $global:dialogInFront = $false
        $ask = [Windows.Forms.FormClosingEventHandler] {
            $_.Cancel = $true
            $dialog = [Windows.Forms.Form]@{ Text = 'Save changes?'; Width = 300; Height = 150 }
            $timer = [Windows.Forms.Timer]@{ Interval = 1200; Tag = $dialog }
            $timer.add_Tick({ $global:dialogInFront = [T.U]::GetForegroundWindow() -eq $this.Tag.Handle; $this.Stop(); $this.Tag.Close() })
            $timer.Start(); [void]$dialog.ShowDialog($this)
        }
        $forms[1].add_FormClosing($ask)
        try { Open-List; Click-Close 'Aqua'; Send-Up 0xA4; Wait-Ui 500 } finally { $forms[1].remove_FormClosing($ask) }
        Assert-True $global:dialogInFront 'save dialog brought to the front'
        Assert-List $false 'save dialog'; Assert-True (-not $forms[1].IsDisposed) 'window kept when the user cancels'
    }
    screen = { # active window on the second screen: the list follows the setting (main screen by default)
        $second = [Windows.Forms.Screen]::AllScreens | Where-Object { -not $_.Primary } | Select-Object -First 1
        if (-not $second) { 'No second screen: setting not tested'; return }
        $follow = (Get-ItemProperty HKCU:\Software\GreaterAltTab -ErrorAction Ignore).FollowActive -eq 1
        $forms[0].Location = [Drawing.Point]::new($second.Bounds.X + 100, $second.Bounds.Y + 100)
        Open-List; $r = (Get-ListImage)[1]; Send-Escape; Send-Up 0xA4; Wait-Ui 100
        $on = [Windows.Forms.Screen]::FromRectangle([Drawing.Rectangle]::FromLTRB($r[0], $r[1], $r[2], $r[3]))
        Assert-True ($on.Primary -ne $follow) "list on main screen=$($on.Primary), follow active window=$follow"
    }
}
$Only = $Only ? $Only -split ',' : $sections.Keys # -File passes "a,b" as one string
if ($unknown = $Only | Where-Object { $_ -notin $sections.Keys }) { throw "Unknown section: $unknown" }

$failed = $false
foreach ($name in $Only) {
    "== $name"
    $names = @{}; $forms = @()
    $proc = Start-Process $Exe -PassThru
    try {
        Wait-Ui 1500
        if ($proc.HasExited -or $proc.MainWindowTitle) { throw "The application did not start (already running?)" }
        $forms = 1..4 | ForEach-Object {
            $f = [Windows.Forms.Form]@{ Text = "$_"; Width = 250; Height = 150; StartPosition = 'Manual'; Left = 100 + 60 * $_; Top = 100 + 60 * $_ }
            if ($_ -eq 2) { $f.BackColor = 'Aqua' } elseif ($_ -eq 3) { $f.BackColor = 'Magenta' }
            $f.Show(); $names[$f.Handle] = "$_"; $f
        }
        foreach ($i in 3, 2, 1, 0) { Set-Active $forms[$i] }
        & $sections[$name]
    } finally {
        $forms | ForEach-Object { $_.Close() }
        if (-not $proc.HasExited) { Stop-Process -Id $proc.Id; $proc.WaitForExit() }
    }
}
if ($failed) { exit 1 }
