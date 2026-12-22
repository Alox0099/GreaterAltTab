# GreaterAltTab

An Alt+Tab for Windows that keeps the windows of a group together: when a window of a group becomes active, the others follow it at the front of the list. To leave the group, just keep pressing Tab.

## Installation

Download `GreaterAltTab-Setup-x.y.z.exe` from the [releases](../../releases) and run it. Windows 10 (1809) or 11, 64-bit; .NET is included.

The installer is not signed, so Windows SmartScreen may show a warning.

## Usage

| Action | Effect |
|---|---|
| Alt+Tab, Alt+Shift+Tab | Move forward, backward in the list |
| 1 to 9 | Activate the window with that number |
| Letters | Search by title or application; Backspace erases |
| Left, Right, Enter | Navigate and activate |
| Del | Close the selected window |
| Esc | Close the list without switching |
| Ctrl+Alt+G | Pick the color (the group) of the active window, in a palette shown over it: letter, arrows or mouse |
| Click the tray icon | Open the list with the mouse |
| Click a thumbnail | Activate the window |
| Right-click a thumbnail | Pick its group, minimize or close the whole group |
| Drag a thumbnail | Change the order |
| Click the X of a thumbnail | Close the window |

**Always for this application**, in the color menu, gives the group to every window of that application, now and after a restart.

The tray icon's menu (right-click) lets you pause, clear the groups, choose the list's screen, change the group shortcut, start with Windows, restart as administrator, check for updates and quit.

At startup, GreaterAltTab asks GitHub for the latest version number. It never downloads or installs anything by itself.

## Limitations

- To work from a window running as administrator, or to close one, GreaterAltTab must run as administrator too.
- Nothing can be drawn over an exclusive fullscreen game: it minimizes to reveal the list.
- A minimized window shows its last image, or its icon when Windows has no image of it.
- Groups are forgotten when the application exits, except those set with **Always for this application**.

## Development

```powershell
dotnet build -c Release   # build
pwsh -File .\test.ps1     # test with real keys and clicks: do not touch anything meanwhile
pwsh -File .\build.ps1    # create the installer in dist
```

`test.ps1 -Only mouse,drag` only runs these sections.

## License

[MIT](LICENSE)
