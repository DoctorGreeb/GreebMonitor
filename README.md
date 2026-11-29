# GreebMonitor

Windows 10/11 x64 desktop game-monitoring overlay built with .NET 8 WinForms.

## Features

- Total CPU usage and load per logical processor.
- CPU temperature and clock sensors through LibreHardwareMonitor (availability depends on hardware and permissions).
- NVIDIA GPU utilization, temperature, VRAM, power and core clock through nvidia-smi.
- Physical RAM usage and committed-memory percentage.
- Select a running game/application and monitor its process CPU usage and working-set RAM.
- FPS and frametime capture through the official PresentMon console application.
- 1% Low and 0.1% Low calculated from captured frame times.
- Rolling CPU/GPU mini-history.
- Always-on-top compact overlay mode.
- Multiple NVIDIA GPUs supported.

## Build

Install the .NET 8 SDK, then from the repository folder run:

    dotnet restore
    dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true

The executable is:

    bin\Release\net8.0-windows\win-x64\publish\GreebMonitor.exe

## FPS setup

1. Download the latest PresentMon Console Application release from https://github.com/GameTechDev/PresentMon/releases.
2. Extract the PresentMon-*-x64.exe file.
3. Start GreebMonitor, click Locate PresentMon, and select that executable.
4. Select the running game in the process list and click Start FPS capture.
5. The app reads the PresentMon CSV while it is being written and updates FPS, frametime, 1% Low and 0.1% Low.

PresentMon uses Windows ETW. If capture is blocked or frame data remains blank, close the app and run GreebMonitor as administrator. FPS capture requires the PresentMon executable.

## Notes

- CPU temperature is not guaranteed on every system: sensor names and availability vary by hardware and firmware.
- GPU telemetry requires a working NVIDIA driver and nvidia-smi.exe in PATH.
- Process CPU is normalized to total system capacity (0–100%).
- The current overlay is a compact always-on-top WinForms window, not a DirectX swap-chain overlay. Position it before launching a game.
- 1% / 0.1% Low are calculated as the reciprocal of the average frame time in the slowest 1% / 0.1% of recorded frames.
