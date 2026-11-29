# GreebMonitor — Rust port

This folder is the parallel Rust implementation. The existing .NET application remains untouched on `main` while the port reaches feature parity.

## Current port status

Implemented in this first slice:
- Native Rust desktop application using egui/eframe (no .NET runtime).
- Always-on-top, borderless transparent HUD window.
- CPU utilization and physical RAM telemetry via sysinfo.
- Per-logical-CPU utilization history graphs (rolling 80-sample history).
- Overlay opacity slider is applied to the HUD background and metric cards.
- Manual window drag action from the title row.
- NVIDIA GPU utilization, temperature and device name via NVML.
- Initial dark Material-inspired settings panel with persistent JSON settings.
- Release profile tuned for size (LTO, one codegen unit, strip, opt-level z).

Not yet ported:
- FPS capture through Windows DXGI ETW and game picker.
- CPU temperature sensors and physical-core mapping/history graphs (current graphs are per logical CPU thread, not physical-core grouped).
- Global hotkeys, tray icon, multi-monitor positioning and full settings parity.
- Compatibility testing and measured binary/RAM comparisons.

Do not treat this branch as a replacement for the stable .NET build yet.

## Build on Windows

Install Rust stable with the MSVC toolchain and the Visual Studio C++ Build Tools, then run:

```powershell
cd rust
cargo build --release
```

The executable is written to `target\release\greeb-monitor.exe`.

NVML requires a compatible NVIDIA driver. If NVML is unavailable, the GPU fields show an em dash.

## Next milestones

1. Build and verify this baseline on Windows.
2. Port CPU temperature and per-physical-core graphs.
3. Implement native DXGI ETW FPS capture and process selection.
4. Add global hotkeys, tray integration, display-aware layout and settings parity.
5. Benchmark release size, idle RAM and CPU against the .NET version before switching the default branch.
