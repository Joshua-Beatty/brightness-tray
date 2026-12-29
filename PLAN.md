# Plan

A Windows tray app: click the icon, get a small flyout of brightness sliders, one per
monitor that actually responds to DDC/CI, plus an "All monitors" slider on top when
there is more than one.

## Behaviour

### Slider count

Let N be the number of monitors that pass the DDC/CI probe (below).

| N | Flyout shows |
|---|---|
| 0 | No sliders, a short "No DDC/CI monitors found" message and a Rescan button |
| 1 | One slider for that monitor, no "All" slider |
| 2+ | An "All monitors" slider on top, then one slider per monitor |

So the current two-monitor desk gets three sliders, and the list is rebuilt whenever the
monitor set changes.

### What the sliders do

- **Individual slider**: sets that monitor's brightness, 0 to 100.
- **All slider**: sets every monitor to the same absolute value while dragging.
- When the individual values differ, the All slider's thumb sits at their average. It
  does not write anything until the user moves it.
- Moving an individual slider updates the All slider's thumb position (display only).
- Each row shows the monitor's name and the current number. Mouse wheel over a slider
  nudges by 5, arrow keys by 1.

### Tray icon

- Left click: toggle the flyout, anchored above the tray, closes when it loses focus or
  on Esc.
- Right click: Rescan monitors, Start with Windows (toggle), Exit.

## DDC/CI layer

All through `dxva2.dll` and `user32.dll` by P/Invoke, no third-party dependency.

### Discovery and the "actually working" probe

1. `EnumDisplayMonitors` gives each `HMONITOR`.
2. `GetPhysicalMonitorsFromHMONITOR` gives the physical monitor handles.
3. For each handle, read VCP `0x10` (brightness) with `GetVCPFeatureAndVCPFeatureReply`.
   A monitor gets a slider only if the read succeeds and reports a maximum above 0.
   Retry the read up to 3 times with a short pause, since DDC replies drop occasionally.
4. Monitors that fail the probe (laptop panels, TVs, DDC/CI switched off in the OSD,
   some docks and KVMs) are left out silently.

A read-only probe does not prove writes land. If that turns out to matter, a later
option is a write-and-read-back check on first sight of a monitor, restoring the
original value.

### Names

The DDC layer only reports "Generic PnP Monitor". Real names come from
`QueryDisplayConfig` + `DisplayConfigGetDeviceInfo` (target friendly name), matched to
the `HMONITOR` through the GDI device name (`\\.\DISPLAY1`) from `GetMonitorInfo`.
Fallback label: "Display 1", "Display 2". Rows are ordered left to right by screen
position.

### Writing

- DDC writes block for tens of milliseconds each, so they never run on the UI thread.
- One worker per monitor with a latest-value-wins slot: a drag produces many values,
  the worker always sends the newest one and drops the rest. This keeps the slider
  smooth and the All slider's monitors moving together.
- Slider range is always 0 to 100, scaled to the monitor's reported maximum.
- A failed write is retried once, then the row shows a warning state until the next
  successful read.

### Staying in sync with reality

- Re-read every monitor's brightness each time the flyout opens (the user may have used
  the monitor's own buttons).
- Re-run discovery on `WM_DISPLAYCHANGE`, on resume from sleep, and on Rescan. Physical
  monitor handles go stale when the display topology changes, so they are destroyed and
  reacquired rather than cached across those events.

## Stack

**C# on .NET 9, WPF for the flyout, WinForms `NotifyIcon` for the tray icon.**

- The P/Invoke code is already proven on this machine against both monitors.
- Small framework-dependent exe; the .NET 9 desktop runtime is already installed.
- Native look is easy: borderless window, rounded corners, light and dark theme
  following Windows.

Prerequisite: only the .NET runtimes are installed, not the SDK. Install with
`winget install Microsoft.DotNet.SDK.9` before milestone 1.

Alternative considered: Tauri (Rust + TypeScript), closer to the other projects in this
folder, but it brings a webview and a larger toolchain for what is one small window.

## Layout

```
brightness-tray/
  BrightnessTray.sln
  src/
    BrightnessTray.Core/      monitor model, sync logic, write coalescing (no UI, no P/Invoke)
    BrightnessTray.Ddc/       P/Invoke, discovery, probe, names
    BrightnessTray.App/       tray icon, flyout window, startup, settings
  tests/
    BrightnessTray.Core.Tests/
```

`Core` talks to monitors through an `IMonitor` interface (`Name`, `ReadBrightness`,
`SetBrightness`), so slider count, the All slider's behaviour and write coalescing are
unit tested against fakes with no hardware involved.

## Milestones

1. **Solution skeleton**: projects and test runner, with `dotnet build` and
   `dotnet test` both green.
2. **DDC library**: discovery, probe, names, read, write. A console harness that lists
   working monitors and sets a value.
3. **Core logic**: monitor list model, All slider rules, per-monitor coalescing writer,
   with tests.
4. **Tray and flyout**: icon, dynamic slider list, positioning above the tray,
   close on focus loss, per-monitor DPI.
5. **Live updates**: refresh on open, hot-plug and sleep/resume rediscovery, empty state.
6. **Polish**: theme following, wheel and keyboard input, single instance, Start with
   Windows (`HKCU\...\Run`), app icon.
7. **Packaging**: `dotnet publish` to a single exe, README install notes.

## Status

Milestones 1 to 7 are built. Differences from the plan above:

- There is no separate console harness for the DDC library; the app's `--show` switch
  opens the flyout at startup instead.
- The flyout has a flat themed background, with no acrylic backdrop or open animation.
- The tray right-click menu is the WinForms one, which does not match Windows 11 menus.
- The flyout always opens at the bottom right of the primary monitor's work area, even
  if the taskbar is elsewhere.
- The tray icon is drawn at runtime from the Windows brightness glyph, separately from
  the exe icon in `assets/`.
- Packaging went further than planned: an Inno Setup installer and a release workflow.

## Open questions

- **All slider when values differ**: built to set every monitor to the same value.
  The alternative keeps each monitor's offset and moves them together.
- **HDR**: some monitors accept a brightness write in HDR mode and ignore it. Not
  handled; decide whether to detect HDR and grey the row out.
- **Extras, not planned**: contrast slider, global hotkeys, time-of-day schedule,
  input switching (both current monitors answer on VCP `0x60`).

## GNOME port (`linux-gnome` branch)

A GNOME Shell extension in `gnome/`, not a port of the WPF app: a panel button whose
menu holds the same sliders. The behaviour rules above are unchanged.

- **Slider rules**: `panel.js` is `BrightnessTray.Core` again in JavaScript, with the
  same tests. The retry lives in the helper instead of the writer.
- **DDC/CI**: GJS cannot issue the `ioctl` that picks an I2C slave address, so
  `ddc-helper.py` does the I2C and the extension talks to it in JSON lines over a pipe.
  No `ddcutil` dependency.
- **Discovery**: connected connectors under `/sys/class/drm`. DisplayPort uses the AUX
  bus (the connector's `i2c-N` child), everything else the connector's `ddc` link.
  Names come from the EDID, order from Mutter's monitor layout.
- **One transfer at a time**: the first version probed monitors on parallel threads and
  twice knocked an RX 9070 off the PCIe bus, the amdgpu hang described in
  ddcutil issue 629. The helper is now single-threaded, holds a lock file shared by
  every copy of itself around each transfer, and never touches the DisplayPort
  connector's second, silent bus. Keep it that way.
- **Slow read-back**: a Samsung LS28AG700N sometimes reports its old brightness for a
  second or two after a write, so the panel skips re-reading a monitor for three
  seconds after writing to it.
- **Access**: `/dev/i2c-N` is root-only by default; `install.sh` adds a `uaccess` udev
  rule for the graphics card's buses, leaving out amdgpu's SMU buses.
- **Rescans**: on Mutter's `monitors-changed`, on resume from sleep, and from the menu.

Not done: translations, a preferences window, and anything for extensions.gnome.org.
