# GreebMonitor

Windows desktop overlay for monitoring game-system resources.

## Current features

- Total CPU utilization.
- Utilization of every logical processor.
- NVIDIA GPU utilization, temperature, VRAM, power and core clock.
- RAM committed-memory percentage.
- Always-on-top compact window.
- Supports multiple NVIDIA GPUs through `nvidia-smi`.

## Requirements

- Windows 10/11 x64
- .NET 8 SDK to build
- NVIDIA driver for NVIDIA telemetry

## Build

```powershell
dotnet restore
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

Output:

`bin\Release\net8.0-windows\win-x64\publish\GreebMonitor.exe`

## Notes

This first version monitors system-wide CPU/GPU usage. Per-process game metrics, FPS, frametime and 1% lows are planned.
