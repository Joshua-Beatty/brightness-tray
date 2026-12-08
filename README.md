# brightness-tray

A Windows tray app for monitor brightness over DDC/CI. Click the tray icon and get one
slider per monitor that supports it, plus an "All monitors" slider when there is more
than one.

- The list is built from the monitors that actually answer a DDC/CI brightness read, and
  is rebuilt when monitors are plugged, unplugged or the PC wakes from sleep.
- "All monitors" sets every monitor to the same value. When they differ, its thumb sits
  at their average.
- Mouse wheel over a slider moves it by 5, arrow keys by 1. Esc or clicking away closes
  the flyout.
- Right-click the icon for Rescan monitors, Start with Windows and Exit.

## Requirements

- Windows 11 (Windows 10 works, with square corners)
- Monitors on HDMI or DisplayPort with DDC/CI enabled in their on-screen menu
- .NET 9 Desktop Runtime to run; .NET 9 SDK to build (`winget install Microsoft.DotNet.SDK.9`)

## Build, test, run

```powershell
dotnet build
dotnet test
dotnet run --project src\BrightnessTray.App            # add "-- --show" to open the flyout at once
```

## Publish

```powershell
dotnet publish src\BrightnessTray.App -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
```

This produces `publish\BrightnessTray.exe`. Copy it anywhere and run it; turn on
"Start with Windows" from the tray menu after it is in its final location, since that
setting records the exe's path.

## Layout

| Project | Contents |
|---|---|
| `src/BrightnessTray.Core` | Slider models, the All-slider rules, latest-value-wins writer. No UI, no Windows calls. |
| `src/BrightnessTray.Ddc` | DDC/CI through `dxva2.dll`: discovery, probe, monitor names, read, write. |
| `src/BrightnessTray.App` | Tray icon and the WPF flyout. |
| `tests/BrightnessTray.Core.Tests` | Unit tests for Core against fake monitors. |

See [PLAN.md](PLAN.md) for the design notes and what is not done yet.
