<img src="assets/icon.png" width="72" alt="">

# MacBar

A Mac-style menu bar, Dock, Dynamic Island and Control Center for Windows 11. One small native program (C# and WPF) with no background services.

![MacBar on a Windows 11 desktop](assets/desktop.png)

## Install

1. Download **MacBar-Setup.exe** from the [latest release](https://github.com/Sheik152006/MacBar/releases/latest).
2. Open it and choose **Install**. It installs for your account only and needs no administrator permission.

<img src="assets/installer.png" width="420" alt="The MacBar installer">

Windows may show "Windows protected your PC", because the installer isn't signed with a paid certificate. Choose **More info > Run anyway** if you trust this page, or [build it yourself](#build-it-yourself).

To update, run the newer installer over the old one. Your settings are kept.

To uninstall, open **Windows Settings > Apps > Installed apps > MacBar**. The Windows taskbar comes back.

Prefer no installer? Unzip **MacBar-Portable.zip** anywhere and open `MacBar.exe`.

Needs Windows 11, 64-bit.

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
<img src="assets/island.png" width="420" alt="The Dynamic Island open with music controls">

Shows the song playing with its controls, volume and battery changes, and which app started using the camera or microphone.

### Camera, microphone and location marks
A green dot means the camera is in use, an orange dot the microphone, and a blue arrow location. Click them for the app's name and recent use. In full screen they stay at the top right.

Windows does not say which app uses location. Recent use is forgotten when MacBar quits.

### Control Center
<img src="assets/display.png" width="360" alt="Picture modes and calibration"> <img src="assets/tune-up.png" width="360" alt="Clean-up in PC Tune-Up">

- **Sound and Bluetooth:** choose the output, connect or disconnect paired headphones and speakers, switch Bluetooth on and off.
- **Display:** picture modes, fine tuning, calibration by eye and test patterns.
- **Wi-Fi tools:** networks and saved passwords, two adapters at once, speed test, health check, repair, DNS and band.
- **PC Tune-Up:** what is using the PC, clean-up, startup apps, drive health and uninstall.

### Settings
<img src="assets/settings.png" width="560" alt="MacBar Settings">

## Good to know

- The location mark, the hidden taskbar and a few other parts rely on Windows features that Microsoft does not document, so a Windows update can break them.
- Some Wi-Fi and Tune-Up actions ask for administrator permission.
- There is no tracking or telemetry. Settings stay in `MacBar.ini` next to the program.
- The speed test, the two-adapter test and the Wi-Fi delay check use public servers, such as Cloudflare and Google.

## Build it yourself

The compiler ships with Windows, so no SDK is needed.

```
.\build.cmd
.\MacBar.exe
```

Quit MacBar before rebuilding: click the four-square logo at the top left, then **Quit MacBar**, or run `.\MacBar.exe --quit`.

`.\setup\build.cmd` builds the installer, `dist\MacBar-Setup.exe`.

## Files

| Path | What it is |
|---|---|
| `src/` | Source code |
| `src/tools/` | Display, Wi-Fi and Tune-Up engines |
| `setup/` | The installer |
| `assets/` | Icon and screenshots |
| `build.cmd` | Builds `MacBar.exe` |
| `MacBar.ini` | Your settings, made on first run (not in the repo) |
| `data/` | Icons, speed results and what to restore after a crash (not in the repo) |

## License

[MIT](LICENSE). MacBar is an independent project, not affiliated with or endorsed by Apple or Microsoft.
