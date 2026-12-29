<div align="center">

<img src="assets/icon.png" width="96" alt="Brightness Tray icon" />

# Brightness Tray

**Brightness sliders for your external monitors, right in the Windows tray.**

One slider per monitor, one to move them all. No vendor software, no reaching for the buttons behind the screen.

[![Latest release](https://img.shields.io/github/v/release/Joshua-Beatty/brightness-tray?style=flat-square&color=6366f1)](https://github.com/Joshua-Beatty/brightness-tray/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/Joshua-Beatty/brightness-tray/total?style=flat-square&color=6366f1)](https://github.com/Joshua-Beatty/brightness-tray/releases)
[![CI](https://img.shields.io/github/actions/workflow/status/Joshua-Beatty/brightness-tray/ci.yml?branch=main&style=flat-square&label=CI)](https://github.com/Joshua-Beatty/brightness-tray/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/github/license/Joshua-Beatty/brightness-tray?style=flat-square)](LICENSE)
![Windows 11](https://img.shields.io/badge/Windows-11-0078D4?style=flat-square)
![.NET 9](https://img.shields.io/badge/.NET-9-512BD4?style=flat-square)

<br />

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/screenshot-dark.png" />
  <img src="assets/screenshot-light.png" width="460" alt="The Brightness Tray flyout: an All monitors slider above one slider per monitor" />
</picture>

<br />

[**Download the installer**](https://github.com/Joshua-Beatty/brightness-tray/releases/latest) · [Report a bug](https://github.com/Joshua-Beatty/brightness-tray/issues)

</div>

## ✨ Features

- 🖥️ **One slider per monitor** that really answers over DDC/CI. Monitors that don't respond are left out, so every slider you see works.
- 🔗 **"All monitors" slider** that sets every screen to the same level in one drag. It only appears when you have two or more monitors.
- 🔌 **Follows your setup.** Plug in, unplug or wake from sleep and the list rebuilds itself.
- 🪟 **Looks like Windows 11.** Fluent controls, rounded corners, your accent colour, light and dark mode.
- 🪶 **Small and quiet.** No background polling, no telemetry, no network access. About 80 MB of memory while idle.
- ⌨️ **Mouse wheel and keyboard.** Scroll over a slider to step by 5, arrow keys step by 1, <kbd>Esc</kbd> closes.

## 📦 Install

1. Download `BrightnessTray-x.y.z-setup.exe` from the [latest release](https://github.com/Joshua-Beatty/brightness-tray/releases/latest).
2. Run it. It installs for your user only, so there is no admin prompt, and it includes everything it needs.
3. Click the sun icon in the tray. If you don't see it, look under the `^` overflow arrow and drag it out.

Built and tested on Windows 11, 64-bit. Windows 10 should work but has not been tested.

Prefer no installer? Grab `BrightnessTray-x.y.z-portable.zip` instead: a single small exe that needs the [.NET 9 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/9.0).

> [!NOTE]
> The downloads are not code-signed, so Windows SmartScreen may warn the first time. Choose **More info**, then **Run anyway**.

## 🖱️ Usage

| Action | Result |
|---|---|
| Left-click the tray icon | Open or close the sliders |
| Drag **All monitors** | Every monitor goes to the same brightness |
| Drag a monitor's slider | Only that monitor changes |
| Scroll over a slider | Step by 5 |
| <kbd>←</kbd> <kbd>→</kbd> on a slider | Step by 1 |
| Right-click the tray icon | Rescan monitors, Start with Windows, Exit |

When your monitors are at different levels, the **All monitors** thumb sits at their average and changes nothing until you move it.

## 🔧 How it works

Monitors on HDMI and DisplayPort expose a control channel called **DDC/CI**, the same one the buttons on the monitor use. Windows provides access to it through `dxva2.dll`, and Brightness Tray reads and writes VCP code `0x10` (luminance) on each monitor.

A monitor gets a slider only if a brightness read succeeds at startup. Writes run on a background thread per monitor, and while you drag only the newest value is sent, so the slider stays smooth even though each DDC/CI command takes tens of milliseconds.

## ❓ Troubleshooting

<details>
<summary><b>A monitor is missing</b></summary>

- Turn on **DDC/CI** in the monitor's own on-screen menu. It is sometimes off by default.
- Laptop screens don't use DDC/CI and won't appear; use the built-in Windows slider for those.
- Some docks, KVM switches and adapters don't pass DDC/CI through. Try a direct cable.
- Right-click the tray icon and choose **Rescan monitors**.
</details>

<details>
<summary><b>The slider moves but the screen doesn't change</b></summary>

Some monitors accept brightness commands in HDR mode and ignore them. Turn HDR off for that display and try again.
</details>

<details>
<summary><b>A slider shows a warning icon</b></summary>

The monitor didn't answer the last read or write. It clears on the next successful one; if it stays, choose **Rescan monitors**.
</details>

## 🛠️ Build from source

Needs the [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0) on Windows.

```powershell
git clone https://github.com/Joshua-Beatty/brightness-tray.git
cd brightness-tray
dotnet test
dotnet run --project src\BrightnessTray.App
```

To build the installer and portable zip into `dist\` (also needs [Inno Setup 6](https://jrsoftware.org/isinfo.php)):

```powershell
pwsh tools\build-release.ps1 -Version 0.1.0
```

Pushing a `v*` tag runs the same script on GitHub Actions and publishes a release.

| Project | Contents |
|---|---|
| `src/BrightnessTray.Core` | Slider models, the All-slider rules, latest-value-wins writer. No UI, no Windows calls. |
| `src/BrightnessTray.Ddc` | DDC/CI through `dxva2.dll`: discovery, probe, monitor names, read, write. |
| `src/BrightnessTray.App` | Tray icon and the WPF flyout. |
| `tests/BrightnessTray.Core.Tests` | Unit tests for Core against fake monitors. |

Design notes and known gaps are in [PLAN.md](PLAN.md).

## 🐧 Linux (GNOME)

The `linux-gnome` branch has a GNOME Shell extension with the same sliders, in a panel menu. It is new and has had far less use than the Windows app.

```sh
git clone -b linux-gnome https://github.com/Joshua-Beatty/brightness-tray.git
cd brightness-tray
gnome/install.sh
```

Then log out and back in, and run `gnome-extensions enable brightness-tray@joshua-beatty.github.com`. A sun icon appears in the panel.

It needs GNOME Shell 51 and Python 3. The installer copies the extension into your home directory and, with sudo, adds a udev rule that lets the logged-in user reach the I2C buses of the graphics card, which is where DDC/CI lives on Linux.

| File | Contents |
|---|---|
| `gnome/brightness-tray@.../extension.js` | The panel icon and its menu of sliders. |
| `gnome/brightness-tray@.../panel.js` | The slider rules, a port of `BrightnessTray.Core`. |
| `gnome/brightness-tray@.../ddc-helper.py` | DDC/CI over `/dev/i2c-N`. GNOME's JavaScript cannot do that itself, so the extension runs this and talks to it over a pipe. |
| `gnome/tests` | Tests for the slider rules and for the helper against a simulated I2C bus. |

> [!WARNING]
> On AMD cards (seen on the RX 7900 and RX 9070 series) the `amdgpu` driver can hang the whole GPU when two of its I2C buses are used at the same moment, which freezes the screen until a reboot. The helper therefore does one transfer at a time, with a lock shared between every copy of itself. Running another DDC/CI tool such as `ddcutil` at the same time as this extension brings the risk back.

To remove it:

```sh
gnome-extensions disable brightness-tray@joshua-beatty.github.com
rm -r ~/.local/share/gnome-shell/extensions/brightness-tray@joshua-beatty.github.com
sudo rm /etc/udev/rules.d/60-brightness-tray-i2c.rules /etc/modules-load.d/brightness-tray.conf
```

## 📄 License

[MIT](LICENSE)
