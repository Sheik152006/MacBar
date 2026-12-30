# MacBar

A Mac-style menu bar, Dock, Dynamic Island and Control Center for Windows 11. One small native program (C# and WPF), with nothing to install and no background services.

## Build and run

Windows 11, 64-bit. The compiler ships with Windows, so no SDK is needed.

```
.\build.cmd
.\MacBar.exe
```

Quit MacBar before rebuilding: click the four-square logo at the top left, then **Quit MacBar**, or run `.\MacBar.exe --quit`.

To open it when you sign in: **Settings > General > Open at login**.

## What it does

### Menu bar
App menus, clock and calendar, battery, Wi-Fi, volume, search, and optional CPU, memory and network speed readings.

### Windows taskbar
Hidden while MacBar runs. It comes back when MacBar quits or crashes. The small arrow at the top right shows it for 12 seconds, for the icons of background apps. To keep it, turn off **Settings > General > Hide Windows taskbar**.

### Dock
- Takes no screen space. It slides away when a window needs its place; push the pointer to the bottom edge to raise it. **Settings > Dock > Hide the Dock** changes this.
- Click an app to open it, bring it forward or minimise it. Shift-click or middle-click opens a new window.
- Drag to rearrange. Right-click for its windows, Keep in Dock and Quit.

### Dynamic Island
Shows the song playing with its controls, volume and battery changes, and which app started using the camera or microphone.

### Camera, microphone and location marks
A green dot means the camera is in use, an orange dot the microphone, and a blue arrow location. Click them for the app's name and recent use. In full screen they stay at the top right.

Windows does not say which app uses location. Recent use is forgotten when MacBar quits.

### Control Center
- **Display:** picture modes, fine tuning, calibration by eye and test patterns.
- **Wi-Fi tools:** networks and saved passwords, two adapters at once, speed test, health check, repair, DNS and band.
- **PC Tune-Up:** what is using the PC, clean-up, startup apps, drive health and uninstall.

## Good to know

- The location mark, the hidden taskbar and a few other parts rely on Windows features that Microsoft does not document, so a Windows update can break them.
- Some Wi-Fi and Tune-Up actions ask for administrator permission.
- The speed test and the two-adapter test download from public servers.

## Files

| Path | What it is |
|---|---|
| `src/` | Source code |
| `src/tools/` | Display, Wi-Fi and Tune-Up engines |
| `build.cmd` | Builds `MacBar.exe` |
| `MacBar.ini` | Your settings, made on first run (not in the repo) |
| `data/` | Icons, speed results and what to restore after a crash (not in the repo) |
