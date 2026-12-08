# brightness-tray

A Windows tray app for monitor brightness over DDC/CI: click the tray icon and get one
slider per monitor that supports it, plus an "All monitors" slider when there is more
than one.

Status: planning. Nothing is built yet. See [PLAN.md](PLAN.md).

## Requirements

- Windows 10 or 11
- Monitors connected over HDMI or DisplayPort with DDC/CI enabled in their on-screen menu
- .NET 9 SDK to build (`winget install Microsoft.DotNet.SDK.9`)
