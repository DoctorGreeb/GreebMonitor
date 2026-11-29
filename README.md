# GreebMonitor

Lightweight Windows 10/11 x64 game performance overlay built with .NET 8 WinForms.

## Default overlay

On launch, GreebMonitor opens as a compact, always-on-top overlay. By default it shows only:
- FPS (after selecting a running game; captured internally through Windows ETW)
- GPU load and temperature
- CPU total load and temperature
- Physical RAM usage

Right-click the overlay or use the tray icon to open settings, select a game for FPS capture, hide the overlay, or exit.

## Settings

- Choose which metrics are visible.
- Simple or detailed display (VRAM and RAM percentage in detailed mode).
- Position: top-left, top-right, bottom-left, bottom-right, top-center or bottom-center.
- Layout: single strip at the top, single strip at the bottom, or a vertical stack.
- Font size, opacity and screen-edge margin.
- Independent colors for FPS, GPU, CPU and RAM.
- Configurable global hotkeys for show/hide and opening settings. Defaults: **Ctrl+G** to show/hide and **Ctrl+Shift+G** to open settings.
- Settings are saved in `%AppData%\GreebMonitor\settings.json`.

If a hotkey is already registered by another application, Windows will reject it; choose another combination in settings. Some games or anti-cheat systems may reserve or block global hotkeys.

## Telemetry

- CPU total load via Windows Performance Counters.
- CPU temperature via LibreHardwareMonitor sensors (availability depends on hardware and permissions).
- NVIDIA GPU load, temperature and VRAM through `nvidia-smi`.
- Physical RAM usage via Windows `GlobalMemoryStatusEx`.
- Multiple NVIDIA GPU cards are supported by the telemetry query; the compact overlay currently displays the first NVIDIA adapter returned by the driver.
- FPS sampling from DXGI Present ETW events directly inside GreebMonitor; no external capture executable is required.

## FPS setup

1. Run GreebMonitor (administrator rights may be required to start an ETW trace session).
2. Right-click the overlay and choose **Выбрать игру для FPS…**.
3. Select the running game. GreebMonitor listens to Windows DXGI Present ETW events itself and calculates a rolling one-second FPS value.

No PresentMon executable or separate capture application is required. The built-in DXGI event path reports application presents; it may not exactly match displayed FPS in every game, especially titles using unusual presentation paths.

## Build

Install the .NET 8 SDK and run in the repository folder:

    dotnet restore
    dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true

Executable:

    bin\Release\net8.0-windows\win-x64\publish\GreebMonitor.exe

GitHub Actions also builds the Windows x64 executable and uploads the `GreebMonitor-win-x64` artifact for each push to `main`.

## Notes

- The overlay is a lightweight borderless topmost window, not a DirectX swap-chain overlay. It may not appear over exclusive-fullscreen games; borderless-windowed mode is recommended.
- CPU temperature availability depends on the CPU/motherboard sensor support.
