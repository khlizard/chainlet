# Chainlet

A plugin host for Windows that runs VST3 / CLAP / VST2 plugins in a simple top-to-bottom rack, built on the engine of [Carla](https://github.com/falkTX/Carla).
You can switch plugins on and off and change their parameters over OSC (for example from a Stream Deck).

日本語: [README.md](README.md)

![Chainlet](docs/screenshot.png)

## Install

Download `ChainletApp-win-Setup.exe` from [Releases](https://github.com/tokage-works/chainlet/releases) and run it.

- Runs on Windows 11 (x64). No administrator rights needed. It installs to `%LOCALAPPDATA%\ChainletApp` and adds a "Chainlet" shortcut to the desktop and the Start menu.
- The app is not code-signed, so Windows shows a warning ("Windows protected your PC") the first time. Choose "More info", then "Run anyway".
- On PCs with Windows Smart App Control turned on, Windows may block it as an unsigned app.
- The VC++ runtime and the WebView2 runtime are installed during setup if missing.
- Uninstall from Windows "Installed apps". Your settings (see [Settings](#settings)) are kept.
- To use it without installing, extract `ChainletApp-win-Portable.zip` and run `Chainlet.exe`.

Known limitations:

- Only 64-bit (x64) VST3 / CLAP / VST2 plugins. 32-bit plugins cannot be loaded.
- The log (`chainlet.log`) is in Japanese. Error text from Carla and from drivers is shown as is.

## Usage

- The engine starts after the window opens, and the last project is reopened. The default driver is WASAPI at 48000 Hz (44100 Hz if that fails).
- For low latency, use ASIO. WASAPI opens in shared mode, so its latency is higher at the same buffer size.
- The menu bar at the top of the window has three menus. Alt or F10 also moves to it.
  - **File**: New (Ctrl+N), Open (Ctrl+O), Save (Ctrl+S), Save As (Ctrl+Shift+S), Exit
  - **Settings**: Audio Settings, Theme, Language
  - **Help**: About
- **Audio Settings** sets the driver (ASIO / WASAPI / DirectSound), device, sample rate, buffer size, OSC, and which device channels the rack's input and output L/R use. If the engine fails to start, the reason is shown at the top of the window; fix it here and click Apply.
- **Add Plugin** searches the plugin folders by name. Words separated by spaces must all match (for example `ozone eq`). The folders can be changed in the same dialog.
  - A plugin that exists as both VST2 and VST3 is listed only as VST3.
  - Each plugin inside a VST3 file is listed separately (including shells such as Waves WaveShell). The first scan takes a while; results are cached.
- The rack processes plugins from top to bottom. The number on the left is the plugin number used in OSC. An empty rack passes the input straight to the output.
- ON / OFF on each row bypasses that plugin. ON / OFF next to Input and Output at the top mutes the whole rack's input or output (not saved; always ON at startup).
- The top bar shows level meters (−60 to 0 dB, "CLIP" for 2 seconds at 0 dB), DSP load and the dropout count. Click the dropout count to reset it.
- **Language**: Auto (Japanese if the Windows display language is Japanese, otherwise English) / 日本語 / English. It switches without restarting. Only the browser's own form validation messages change from the next start.
- Projects are saved as `.chainlet`. A project holds the rack (plugins and their state) plus the driver, device, sample rate, buffer size, channels and OSC settings. Opening a project replaces these; theme, language and plugin folders stay. Carla `.carxp` files can also be opened (rack only).
- Unsaved changes show "(unsaved changes)" after the project name, and you are asked before New, Open or closing the window. Changes received over OSC do not count as unsaved changes.
- About 10 seconds after starting, Chainlet checks GitHub Releases once for a new version (the installed and portable versions; it connects only to GitHub). If there is one, it downloads it in the background and shows "Update to <version>" at the top. Click it to update and restart (you are asked first if there are unsaved changes). If you quit without clicking, the new version is used from the next start. Set `checkForUpdates` to `false` in `settings.json` to turn this off.
- Only one instance runs at a time. Starting a second one brings the running window to the front.

### If a plugin or driver crashes or hangs while loading

Chainlet records loading progress so it can recover on the next start. This covers startup, opening a project, applying Audio Settings, adding a plugin and checking a device in Audio Settings.

- After a crash, the next start tells you where it stopped and lets you open without that plugin, start without opening the project, or start without the engine.
- If loading makes no progress for 30 seconds, a dialog lets you wait, or quit and restart without the plugin, project or engine. Chainlet restarts by itself.
- The 30 seconds can be changed with the environment variable `CHAINLET_HANG_SECONDS` (1–3600, for testing).

## OSC

Chainlet listens on UDP and TCP port 22752 by default (changeable in Audio Settings). The address is `/<client name>/<plugin number>/<method>`.

By default only OSC sent from this PC is accepted. To control it from another device such as a tablet, turn on "Accept OSC from other devices" in Audio Settings (anyone on the same network can then control it).

```
/Chainlet/0/set_parameter_value 3 0.5   # set parameter 3 to 0.5 (actual value)
/Chainlet/0/set_active 0                # bypass
/Chainlet/0/set_volume 1.0
/Chainlet/0/set_parameter_value/3 1     # parameter number in the address (one value)
/Chainlet/0/toggle_active               # toggle the plugin ON / OFF on each press
/Chainlet/0/toggle_parameter/3          # toggle parameter 3 between its minimum and maximum
/Chainlet/input/set_active 0            # mute the rack input; 1 turns it back on
/Chainlet/output/set_active 0           # mute the rack output; 1 turns it back on
/Chainlet/input/toggle_active           # toggle the input on each press (output works the same)
```

`toggle_active` and `toggle_parameter` toggle with no argument or any value other than 0. A value of 0 is ignored, so buttons that send 1 on press and 0 on release toggle only once.

For senders that can send only one value (such as OSC Remote for Stream Deck), use the `set_parameter_value/<index>` form. Numbers may be sent as integers, floats or booleans. NaN, infinity, non-integer parameter numbers and writes to read-only parameters are ignored.

The OSC address of every parameter is shown in the window and can be copied.

## Settings

| Location | Contents |
| --- | --- |
| `%APPDATA%\Chainlet\settings.json` | Driver, device, channels, OSC ports, remote OSC, theme, language (`language`: `auto` / `ja` / `en`), update check (`checkForUpdates`: `true` / `false`), client name, plugin folders, last project. If the file is broken, it is moved to `settings.<date>.bad.json` and defaults are used |
| `%LOCALAPPDATA%\Chainlet\WebView2` | WebView2 data |
| `%LOCALAPPDATA%\Chainlet\vst3-classes.json` | Cache of the plugins inside VST3 files (deleted files are rebuilt) |
| `%LOCALAPPDATA%\Chainlet\logs\` | `chainlet.log` (app) and `engine.log` (Carla engine output) |

## Building from source

Requires Windows 11 (x64), Visual Studio 2026 or 2022 with "Desktop development with C++", .NET SDK 10 or later, PowerShell 7 and git.

```powershell
./scripts/build.ps1   # engine DLL + app (Release)
./scripts/test.ps1    # tests
./scripts/pack.ps1    # installer (Velopack), output in build/releases/
```

Close Chainlet before building. Details (in Japanese), including the changes made to Carla, are in [docs/development.md](docs/development.md).

To add a language, add `src/CarlaHost.App/wwwroot/i18n/<language>.json` with the same keys as `en.json`, then add the language code to `Strings.Languages` (`src/CarlaHost.Core/Strings.cs`), `LANGUAGES` (`wwwroot/js/i18n.js`) and the Language menu (`src/CarlaHost.App/MainMenu.cs`). The tests check that keys and placeholders match.

## Author

tokage works ([website](https://tokage-lab.com/), [X](https://x.com/vrctokage), [BOOTH](https://tokageworks.booth.pm/)). The links are also in Help > About Chainlet.

## License

Copyright (C) 2026 tokage works

GPL-3.0-or-later. See [LICENSE](LICENSE). No warranty.

- `engine/carla/` is a modified version of [Carla](https://github.com/falkTX/Carla) (Copyright (C) Filipe Coelho, GPL-2.0-or-later), used here under GPL version 3.
- Bundled software and its licenses are listed in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
- The source for each installer is the tag of the same version in this repository (for example `v0.5.0`) and `ChainletApp-<version>-third-party-sources.zip` attached to the same release.
- ASIO is a trademark and software of Steinberg Media Technologies GmbH. VST is a trademark of Steinberg Media Technologies GmbH.
