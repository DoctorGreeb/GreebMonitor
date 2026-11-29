using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using LibreHardwareMonitor.Hardware;
using System.Windows.Forms;
using System.Collections.Concurrent;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;

namespace GameMonitor;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MonitorForm());
    }
}

internal enum OverlayPosition { TopLeft, TopRight, BottomLeft, BottomRight, TopCenter, BottomCenter }
internal enum OverlayLayout { Stacked, TopStrip, BottomStrip }

internal sealed class MonitorSettings
{
    public bool ShowFps { get; set; } = true;
    public bool ShowGpuLoad { get; set; } = true;
    public bool ShowGpuTemp { get; set; } = true;
    public bool ShowCpuLoad { get; set; } = true;
    public bool ShowCpuTemp { get; set; } = true;
    public bool ShowCpuCores { get; set; } = true;
    public bool ShowRam { get; set; } = true;
    public bool Detailed { get; set; } = false;
    public OverlayPosition Position { get; set; } = OverlayPosition.TopLeft;
    public OverlayLayout Layout { get; set; } = OverlayLayout.TopStrip;
    public int FontSize { get; set; } = 13;
    public int OpacityPercent { get; set; } = 88;
    public int Margin { get; set; } = 14;
    public string FpsColor { get; set; } = "#FFFFFF";
    public string GpuColor { get; set; } = "#65D6FF";
    public string CpuColor { get; set; } = "#77E39A";
    public string RamColor { get; set; } = "#FFD166";
    public Keys ToggleKey { get; set; } = Keys.G;
    public bool ToggleCtrl { get; set; } = true;
    public bool ToggleAlt { get; set; }
    public bool ToggleShift { get; set; }
    public Keys SettingsKey { get; set; } = Keys.G;
    public bool SettingsCtrl { get; set; } = true;
    public bool SettingsAlt { get; set; }
    public bool SettingsShift { get; set; } = true;
}

internal sealed class ProcessChoice
{
    public int Id { get; init; }
    public string Name { get; init; } = "";
    public override string ToString() => $"{Name} (PID {Id})";
}

public sealed class MonitorForm : Form
{
    private const int WmHotkey = 0x0312;
    private const int HotkeyToggle = 1;
    private const int HotkeySettings = 2;
    private const uint ModAlt = 0x0001, ModControl = 0x0002, ModShift = 0x0004, ModNoRepeat = 0x4000;
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")]
    private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

    private readonly System.Windows.Forms.Timer timer = new() { Interval = 500 };
    private readonly FlowLayoutPanel overlayPanel = new();
    private readonly FlowLayoutPanel metricsLine = new() { AutoSize = false, WrapContents = false, FlowDirection = FlowDirection.LeftToRight, Height = 46, Width = 1, Margin = Padding.Empty, Padding = new Padding(2, 0, 2, 0), BackColor = Color.FromArgb(24, 28, 36) };
    private readonly TableLayoutPanel metricsColumn = new() { AutoSize = false, ColumnCount = 1, RowCount = 2, Width = 1, Height = 78, Margin = new Padding(8, 0, 8, 0), Padding = new Padding(0, 0, 0, 2), BackColor = Color.FromArgb(24, 28, 36) };
    private readonly FpsEtwCapture fpsCapture = new();
    private readonly Label fpsLabel = MetricLabel("FPS  —");
    private readonly Label gpuLabel = MetricLabel("GPU  —");
    private readonly Label cpuLabel = MetricLabel("CPU  —");
    private readonly Label ramLabel = MetricLabel("RAM  —");
    private readonly CoreGraphPanel coreGraphPanel = new();
    private readonly Label hotkeyHint = new() { AutoSize = false, Width = 1, Height = 30, ForeColor = Color.FromArgb(190, 199, 212), Font = new Font("Segoe UI", 10, FontStyle.Regular), BackColor = Color.FromArgb(24, 28, 36), TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(4, 0, 0, 0) };
    private readonly ToolStripMenuItem showItem = new("Hide overlay");
    private readonly NotifyIcon tray = new();
    private readonly ContextMenuStrip menu = new();
    private readonly MonitorSettings settings = LoadSettings();
    private readonly Computer hardware = new() { IsCpuEnabled = true, IsGpuEnabled = true, IsMotherboardEnabled = true };
    private readonly string sensorLogPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GreebMonitor", "hardware-sensors.txt");
    private IHardware? cpuHardware;
    private PerformanceCounter? totalCpu;
    private PerformanceCounter[] coreCpuCounters = Array.Empty<PerformanceCounter>();
    private int[][] physicalCoreMap = Array.Empty<int[]>();
    private double[] coreCpuLoads = Array.Empty<double>();
    private PerformanceCounter? memoryCounter;
    private int selectedPid;
    private double currentFps = double.NaN;
    private double cpuTemp = double.NaN, cpuLoadValue = double.NaN, gpuTemp = double.NaN, gpuLoad = double.NaN;
    private double ramUsed = double.NaN, ramTotal = double.NaN;
    private double gpuVramUsed = double.NaN, gpuVramTotal = double.NaN;
    private bool hotkeyToggleRegistered, hotkeySettingsRegistered;
    private bool userMoved;
    private SettingsForm? settingsForm;
    private bool dragging;
    private Point dragOffset;
    private readonly string settingsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GreebMonitor", "settings.json");

    public MonitorForm()
    {
        Text = "GreebMonitor Overlay";
        Name = "GreebMonitor";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        BackColor = Color.FromArgb(18, 21, 27);
        Opacity = Math.Clamp(settings.OpacityPercent, 30, 100) / 100d;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12, 7, 12, 7);
        Font = new Font("Segoe UI", settings.FontSize, FontStyle.Bold);
        overlayPanel.AutoSize = true;
        overlayPanel.WrapContents = false;
        overlayPanel.Margin = Padding.Empty;
        overlayPanel.Padding = Padding.Empty;
        overlayPanel.BackColor = Color.FromArgb(24, 28, 36);
        Controls.Add(overlayPanel);
        foreach (var label in new[] { fpsLabel, gpuLabel, cpuLabel, ramLabel })
        {
            label.AutoSize = false;
            label.Height = 42;
            label.Font = new Font("Segoe UI", 11, FontStyle.Bold);
            label.Margin = new Padding(0, 0, 8, 0);
            label.Padding = new Padding(2, 0, 0, 0);
            label.TextAlign = ContentAlignment.MiddleLeft;
            label.AutoEllipsis = false;
            label.MouseDown += BeginDrag;
            label.MouseMove += DragMove;
            label.MouseUp += EndDrag;
            label.MouseClick += (_, e) => { if (e.Button == MouseButtons.Right) ShowContextMenu(Cursor.Position); };
            metricsLine.Controls.Add(label);
        }
        fpsLabel.Width = 1; gpuLabel.Width = 1; cpuLabel.Width = 1; ramLabel.Width = 1;
        metricsColumn.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        metricsColumn.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        metricsLine.Dock = DockStyle.Fill;
        metricsColumn.Controls.Add(metricsLine, 0, 0);
        hotkeyHint.Dock = DockStyle.Fill;
        metricsColumn.Controls.Add(hotkeyHint, 0, 1);
        overlayPanel.Controls.Add(metricsColumn);
        coreGraphPanel.Margin = new Padding(8, 0, 8, 0);
        coreGraphPanel.Size = new Size(600, 78);
        coreGraphPanel.Visible = settings.ShowCpuCores;
        overlayPanel.Controls.Add(coreGraphPanel);
        coreGraphPanel.MouseDown += BeginDrag; coreGraphPanel.MouseMove += DragMove; coreGraphPanel.MouseUp += EndDrag;
        metricsColumn.MouseDown += BeginDrag; metricsColumn.MouseMove += DragMove; metricsColumn.MouseUp += EndDrag;
        MouseDown += BeginDrag; MouseMove += DragMove; MouseUp += EndDrag;
        BuildMenu();
        tray.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;
        Icon = tray.Icon;
        tray.Text = "GreebMonitor";
        tray.ContextMenuStrip = menu;
        tray.Visible = true;
        tray.DoubleClick += (_, _) => OpenSettings();
        InitializeTelemetry();
        ApplySettings();
        timer.Tick += (_, _) => UpdateMetrics();
        timer.Start();
        Shown += (_, _) => { RegisterHotkeys(); UpdateMetrics(); };
        FormClosed += (_, _) => Cleanup();
    }

    private static Label MetricLabel(string text) => new()
    {
        Text = text, AutoSize = true, ForeColor = Color.White,
        Font = new Font("Segoe UI", 13, FontStyle.Bold),
        BackColor = Color.Transparent
    };

    private static MonitorSettings LoadSettings()
    {
        try
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GreebMonitor", "settings.json");
            if (File.Exists(path)) return JsonSerializer.Deserialize<MonitorSettings>(File.ReadAllText(path)) ?? new();
        }
        catch { }
        return new();
    }

    private void SaveSettings()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(settingsPath)!);
            File.WriteAllText(settingsPath, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) { MessageBox.Show(this, "Не удалось сохранить настройки: " + ex.Message); }
    }

    private void BuildMenu()
    {
        menu.Items.Add("Настройки…", null, (_, _) => OpenSettings());
        menu.Items.Add(showItem);
        showItem.Click += (_, _) => ToggleOverlayVisibility();
        menu.Items.Add("Выбрать игру для FPS…", null, (_, _) => SelectGameAndStartCapture());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Выход", null, (_, _) => Close());
    }

    private void ShowContextMenu(Point location) => menu.Show(location);

    private void InitializeTelemetry()
    {
        try
        {
            totalCpu = new PerformanceCounter("Processor", "% Processor Time", "_Total");
            var category = new PerformanceCounterCategory("Processor");
            var instances = category.GetInstanceNames()
                .Where(name => name != "_Total" && int.TryParse(name, out _))
                .OrderBy(name => int.Parse(name, CultureInfo.InvariantCulture))
                .ToArray();
            coreCpuCounters = instances.Select(name => new PerformanceCounter("Processor", "% Processor Time", name)).ToArray();
            physicalCoreMap = GetPhysicalCoreMap();
            coreCpuLoads = new double[physicalCoreMap.Length];
            foreach (var counter in coreCpuCounters) _ = counter.NextValue();
            memoryCounter = new PerformanceCounter("Memory", "% Committed Bytes In Use");
            _ = totalCpu.NextValue(); _ = memoryCounter.NextValue();
        }
        catch { }
        try
        {
            hardware.Open();
            cpuHardware = hardware.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu);
        }
        catch { }
    }

    private void UpdateMetrics()
    {
        try
        {
            if (totalCpu is not null) cpuLoadValue = totalCpu.NextValue();
            var logicalLoads = new double[coreCpuCounters.Length];
            for (int i = 0; i < coreCpuCounters.Length; i++)
            {
                try { logicalLoads[i] = coreCpuCounters[i].NextValue(); } catch { logicalLoads[i] = double.NaN; }
            }
            for (int i = 0; i < physicalCoreMap.Length; i++)
            {
                var values = physicalCoreMap[i].Where(x => x >= 0 && x < logicalLoads.Length).Select(x => logicalLoads[x]).Where(double.IsFinite).ToArray();
                coreCpuLoads[i] = values.Length == 0 ? double.NaN : values.Average();
            }
            coreGraphPanel.SetValues(coreCpuLoads);
            ReadRam();
            ReadCpuTemperature();
            ReadGpu();
            currentFps = fpsCapture.GetFps();
            UpdateOverlayText();
        }
        catch { }
    }

    private void ReadRam()
    {
        var m = new MemoryStatusEx { dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (GlobalMemoryStatusEx(ref m))
        {
            ramTotal = m.ullTotalPhys / 1073741824d;
            ramUsed = (m.ullTotalPhys - m.ullAvailPhys) / 1073741824d;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    private static IEnumerable<IHardware> FlattenHardware(IHardware hw)
    {
        yield return hw;
        foreach (var child in hw.SubHardware)
            foreach (var nested in FlattenHardware(child)) yield return nested;
    }
    private static void UpdateHardwareTree(IHardware hw)
    {
        hw.Update();
        foreach (var child in hw.SubHardware) UpdateHardwareTree(child);
    }

    private void ReadCpuTemperature()
    {
        try
        {
            foreach (var h in hardware.Hardware) UpdateHardwareTree(h);
            var allHardware = hardware.Hardware.SelectMany(FlattenHardware).ToList();
            var sensors = allHardware
                .Where(h => h.HardwareType == HardwareType.Cpu || h.HardwareType == HardwareType.Motherboard ||
                    h.Name.Contains("CPU", StringComparison.OrdinalIgnoreCase) ||
                    h.Name.Contains("Ryzen", StringComparison.OrdinalIgnoreCase) ||
                    h.Name.Contains("AMD", StringComparison.OrdinalIgnoreCase))
                .SelectMany(h => h.Sensors.Select(s => (hardware: h, sensor: s)))
                .Where(x => x.sensor.SensorType == SensorType.Temperature && x.sensor.Value.HasValue
                    && x.sensor.Value.Value > 1 && x.sensor.Value.Value < 120
                    && (x.hardware.HardwareType == HardwareType.Cpu ||
                        x.sensor.Name.Contains("CPU", StringComparison.OrdinalIgnoreCase) ||
                        x.sensor.Name.Contains("Socket", StringComparison.OrdinalIgnoreCase) ||
                        x.sensor.Name.Contains("Tctl", StringComparison.OrdinalIgnoreCase) ||
                        x.sensor.Name.Contains("Tdie", StringComparison.OrdinalIgnoreCase) ||
                        x.sensor.Name.Contains("CCD", StringComparison.OrdinalIgnoreCase) ||
                        x.sensor.Name.Contains("Core", StringComparison.OrdinalIgnoreCase) ||
                        x.sensor.Name.Contains("Package", StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(x => x.hardware.HardwareType == HardwareType.Cpu)
                .Select(x => x.sensor)
                .ToList();
            if (!File.Exists(sensorLogPath))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(sensorLogPath)!);
                File.WriteAllLines(sensorLogPath, allHardware.SelectMany(h => h.Sensors.Select(s => $"{h.Name} / {s.Name} | {s.SensorType} | {(s.Value.HasValue ? s.Value.Value.ToString("0.0", CultureInfo.InvariantCulture) : "null")}")));
            }

            // Prefer the actual CPU package/die sensor; ignore inactive zero-degree sensors.
            var preferred = sensors
                .OrderByDescending(s =>
                    s.Name.Contains("Tctl", StringComparison.OrdinalIgnoreCase) ||
                    s.Name.Contains("Tdie", StringComparison.OrdinalIgnoreCase) ||
                    s.Name.Contains("CPU Die", StringComparison.OrdinalIgnoreCase) ||
                    s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase) ||
                    s.Name.Contains("CPU", StringComparison.OrdinalIgnoreCase));
            var temp = preferred.FirstOrDefault();
            if (temp?.Value is float value) cpuTemp = value;
            else cpuTemp = double.NaN;
        }
        catch { }
    }

    private void ReadGpu()
    {
        try
        {
            using var p = new Process();
            p.StartInfo = new ProcessStartInfo
            {
                FileName = "nvidia-smi.exe",
                Arguments = "--query-gpu=utilization.gpu,temperature.gpu,memory.used,memory.total --format=csv,noheader,nounits",
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
            };
            p.Start();
            string output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(700);
            var first = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (first is null) return;
            var f = first.Split(',', StringSplitOptions.TrimEntries);
            if (f.Length >= 4)
            {
                double.TryParse(f[0], NumberStyles.Any, CultureInfo.InvariantCulture, out gpuLoad);
                double.TryParse(f[1], NumberStyles.Any, CultureInfo.InvariantCulture, out gpuTemp);
                double.TryParse(f[2], NumberStyles.Any, CultureInfo.InvariantCulture, out gpuVramUsed);
                double.TryParse(f[3], NumberStyles.Any, CultureInfo.InvariantCulture, out gpuVramTotal);
            }
        }
        catch { }
    }

    private void UpdateOverlayText()
    {
        fpsLabel.Text = double.IsNaN(currentFps) ? (selectedPid > 0 ? "FPS  ожидание…" : "FPS  выберите игру в меню") : $"FPS  {currentFps:0}";
        gpuLabel.Text = $"GPU  {Fmt(gpuLoad, "%")}  {Fmt(gpuTemp, "°C")}" + (settings.Detailed ? $"  VRAM {Fmt(gpuVramUsed, " MB")}/{Fmt(gpuVramTotal, " MB")}" : "");
        cpuLabel.Text = $"CPU  {Fmt(cpuLoadValue, "%")}  {Fmt(cpuTemp, "°C")}";
        ramLabel.Text = $"RAM  {Fmt(ramUsed, " GB")}/{Fmt(ramTotal, " GB")}" + (settings.Detailed && memoryCounter is not null ? $"  Commit {SafeMemoryValue():0}%" : "");
        fpsLabel.Visible = settings.ShowFps;
        gpuLabel.Visible = settings.ShowGpuLoad || settings.ShowGpuTemp;
        cpuLabel.Visible = settings.ShowCpuLoad || settings.ShowCpuTemp || settings.ShowCpuCores;
        ramLabel.Visible = settings.ShowRam;
        gpuLabel.Text = ComposeMetric("GPU", settings.ShowGpuLoad ? Fmt(gpuLoad, "%") : null, settings.ShowGpuTemp ? Fmt(gpuTemp, "°C") : null) + (settings.Detailed ? $"  VRAM {Fmt(gpuVramUsed, "MB")}/{Fmt(gpuVramTotal, "MB")}" : "");
        cpuLabel.Text = ComposeMetric("CPU", settings.ShowCpuLoad ? Fmt(cpuLoadValue, "%") : null, settings.ShowCpuTemp ? Fmt(cpuTemp, "°C") : null);
        coreGraphPanel.Visible = settings.ShowCpuCores && coreCpuLoads.Length > 0;
        ramLabel.Text = settings.Detailed ? $"RAM  {Fmt(ramUsed, "GB")}/{Fmt(ramTotal, "GB")}  ({Fmt(ramTotal > 0 ? ramUsed / ramTotal * 100 : double.NaN, "%")})" : $"RAM  {Fmt(ramUsed, "GB")}/{Fmt(ramTotal, "GB")}";
        hotkeyHint.Text = $"{FormatHotkey(settings.ToggleCtrl, settings.ToggleAlt, settings.ToggleShift, settings.ToggleKey)} — HUD  ·  {FormatHotkey(settings.SettingsCtrl, settings.SettingsAlt, settings.SettingsShift, settings.SettingsKey)} — настройки";
        fpsLabel.ForeColor = ParseColor(settings.FpsColor);
        gpuLabel.ForeColor = ParseColor(settings.GpuColor);
        cpuLabel.ForeColor = ParseColor(settings.CpuColor);
        ramLabel.ForeColor = ParseColor(settings.RamColor);

        // Size every metric from its real rendered text. The complete row width is
        // the sum of visible label widths + their margins + panel padding.
        int metricsWidth = metricsLine.Padding.Horizontal;
        foreach (var label in new[] { fpsLabel, gpuLabel, cpuLabel, ramLabel })
        {
            if (!label.Visible) continue;
            int textWidth = TextRenderer.MeasureText(label.Text, label.Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;
            label.Width = textWidth + label.Padding.Horizontal + 8;
            metricsWidth += label.Width + label.Margin.Horizontal;
        }
        metricsLine.Width = Math.Max(1, metricsWidth);
        metricsColumn.Width = metricsLine.Width;
        hotkeyHint.Width = metricsLine.Width;
        hotkeyHint.AutoEllipsis = true;
        metricsLine.Dock = DockStyle.None;
        hotkeyHint.Dock = DockStyle.None;
        PerformLayout();
        PositionOverlay();
    }

    private static int[][] GetPhysicalCoreMap()
    {
        const int RelationProcessorCore = 0;
        uint length = 0;
        _ = GetLogicalProcessorInformationEx(RelationProcessorCore, IntPtr.Zero, ref length);
        if (length == 0) return Array.Empty<int[]>();
        IntPtr buffer = Marshal.AllocHGlobal((int)length);
        try
        {
            if (!GetLogicalProcessorInformationEx(RelationProcessorCore, buffer, ref length)) return Array.Empty<int[]>();
            var bytes = new byte[(int)length]; Marshal.Copy(buffer, bytes, 0, (int)length);
            var cores = new List<(ushort group, ulong mask)>();
            int offset = 0;
            while (offset + 8 <= bytes.Length)
            {
                uint relation = BitConverter.ToUInt32(bytes, offset);
                int size = (int)BitConverter.ToUInt32(bytes, offset + 4);
                if (size < 8 || offset + size > bytes.Length) break;
                if (relation == RelationProcessorCore && size >= 48)
                {
                    ushort count = BitConverter.ToUInt16(bytes, offset + 30);
                    for (int g = 0; g < count; g++)
                    {
                        int p = offset + 32 + g * 16;
                        if (p + 10 <= offset + size)
                            cores.Add((BitConverter.ToUInt16(bytes, p + 8), BitConverter.ToUInt64(bytes, p)));
                    }
                }
                offset += size;
            }
            if (cores.Count == 0) return Array.Empty<int[]>();
            var groupBases = new Dictionary<ushort, int>();
            int baseIndex = 0;
            foreach (var group in cores.Select(x => x.group).Distinct().OrderBy(x => x))
            {
                groupBases[group] = baseIndex;
                int maxBit = cores.Where(x => x.group == group).Select(x => x.mask == 0 ? 0 : 64 - System.Numerics.BitOperations.LeadingZeroCount(x.mask)).DefaultIfEmpty(0).Max();
                baseIndex += maxBit;
            }
            return cores.Select(core => Enumerable.Range(0, 64)
                .Where(bit => (core.mask & (1UL << bit)) != 0)
                .Select(bit => groupBases[core.group] + bit).ToArray()).Where(x => x.Length > 0).ToArray();
        }
        catch { return Array.Empty<int[]>(); }
        finally { Marshal.FreeHGlobal(buffer); }
    }
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetLogicalProcessorInformationEx(int relationshipType, IntPtr buffer, ref uint returnedLength);

    private static Color ParseColor(string? value)
    {
        try { return ColorTranslator.FromHtml(string.IsNullOrWhiteSpace(value) ? "#FFFFFF" : value); }
        catch { return Color.White; }
    }

    private static string ComposeMetric(string name, params string?[] values) => name + "  " + string.Join("  ", values.Where(x => !string.IsNullOrWhiteSpace(x)));
    private static string FormatHotkey(bool ctrl, bool alt, bool shift, Keys key)
    {
        var parts = new List<string>();
        if (ctrl) parts.Add("Ctrl");
        if (alt) parts.Add("Alt");
        if (shift) parts.Add("Shift");
        parts.Add(key.ToString());
        return string.Join("+", parts);
    }
    private static string Fmt(double value, string suffix) => double.IsNaN(value) ? "—" : (suffix == "%" ? $"{value:0}" : $"{value:0.0}") + suffix;
    private float SafeMemoryValue() { try { return memoryCounter?.NextValue() ?? float.NaN; } catch { return float.NaN; } }

    private void ApplySettings()
    {
        Opacity = Math.Clamp(settings.OpacityPercent, 30, 100) / 100d;
        Font = new Font("Segoe UI", Math.Clamp(settings.FontSize, 8, 30), FontStyle.Bold);
        foreach (var l in new[] { fpsLabel, gpuLabel, cpuLabel, ramLabel }) l.Font = Font;
        coreGraphPanel.Visible = settings.ShowCpuCores && coreCpuLoads.Length > 0;
        overlayPanel.FlowDirection = settings.Layout == OverlayLayout.Stacked ? FlowDirection.TopDown : FlowDirection.LeftToRight;
        overlayPanel.WrapContents = false;
        overlayPanel.Controls.SetChildIndex(metricsColumn, 0);
        overlayPanel.Controls.SetChildIndex(coreGraphPanel, 1);
        Padding = new Padding(settings.Margin, 6, settings.Margin, 6);
        userMoved = false;
        UpdateOverlayText();
        RegisterHotkeys();
    }

    private void PositionOverlay()
    {
        if (!IsHandleCreated) return;
        if (userMoved) return;
        var area = Screen.FromControl(this).WorkingArea;
        int x = settings.Position switch
        {
            OverlayPosition.TopRight or OverlayPosition.BottomRight => area.Right - Width - settings.Margin,
            OverlayPosition.TopCenter or OverlayPosition.BottomCenter => area.Left + (area.Width - Width) / 2,
            _ => area.Left + settings.Margin
        };
        int y = settings.Layout == OverlayLayout.BottomStrip || (settings.Layout == OverlayLayout.Stacked && settings.Position is OverlayPosition.BottomLeft or OverlayPosition.BottomRight or OverlayPosition.BottomCenter) ? area.Bottom - Height - settings.Margin : area.Top + settings.Margin;
        Location = new Point(Math.Max(area.Left, x), Math.Max(area.Top, y));
    }

    private void RegisterHotkeys()
    {
        if (!IsHandleCreated) return;
        if (hotkeyToggleRegistered) UnregisterHotKey(Handle, HotkeyToggle);
        if (hotkeySettingsRegistered) UnregisterHotKey(Handle, HotkeySettings);
        uint toggleMods = ModNoRepeat | (settings.ToggleCtrl ? ModControl : 0) | (settings.ToggleAlt ? ModAlt : 0) | (settings.ToggleShift ? ModShift : 0);
        uint settingsMods = ModNoRepeat | (settings.SettingsCtrl ? ModControl : 0) | (settings.SettingsAlt ? ModAlt : 0) | (settings.SettingsShift ? ModShift : 0);
        hotkeyToggleRegistered = RegisterHotKey(Handle, HotkeyToggle, toggleMods, (uint)settings.ToggleKey);
        hotkeySettingsRegistered = RegisterHotKey(Handle, HotkeySettings, settingsMods, (uint)settings.SettingsKey);
        if (!hotkeyToggleRegistered || !hotkeySettingsRegistered) MessageBox.Show(this, "Одна из горячих клавиш занята другой программой. Измените её в настройках GreebMonitor.", "GreebMonitor", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmHotkey)
        {
            if (m.WParam.ToInt32() == HotkeyToggle) ToggleOverlayVisibility();
            if (m.WParam.ToInt32() == HotkeySettings) OpenSettings();
        }
        base.WndProc(ref m);
    }

    private void ToggleOverlayVisibility()
    {
        Visible = !Visible;
        showItem.Text = Visible ? "Hide overlay" : "Show overlay";
    }

    private void OpenSettings()
    {
        if (settingsForm is { IsDisposed: false }) { settingsForm.Activate(); return; }
        settingsForm = new SettingsForm(settings);
        if (settingsForm.ShowDialog(this) == DialogResult.OK)
        {
            SaveSettings();
            ApplySettings();
        }
        settingsForm.Dispose();
        settingsForm = null;
    }

    private void SelectGameAndStartCapture()
    {
        using var picker = new ProcessPickerForm();
        if (picker.ShowDialog(this) != DialogResult.OK || picker.Selected is null) return;
        selectedPid = picker.Selected.Id;
        try
        {
            fpsCapture.Start(selectedPid);
            currentFps = double.NaN;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Не удалось запустить встроенный сбор FPS. Запустите GreebMonitor от имени администратора.\n\n" + ex.Message,
                "GreebMonitor", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void BeginDrag(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        dragging = true;
        userMoved = true;
        dragOffset = e.Location;
    }
    private void DragMove(object? sender, MouseEventArgs e)
    {
        if (!dragging) return;
        Point screen = (sender as Control)?.PointToScreen(e.Location) ?? Cursor.Position;
        Location = new Point(screen.X - dragOffset.X, screen.Y - dragOffset.Y);
    }
    private void EndDrag(object? sender, MouseEventArgs e) => dragging = false;

    private void Cleanup()
    {
        timer.Stop();
        if (hotkeyToggleRegistered) UnregisterHotKey(Handle, HotkeyToggle);
        if (hotkeySettingsRegistered) UnregisterHotKey(Handle, HotkeySettings);
        fpsCapture.Dispose();
        totalCpu?.Dispose();
        foreach (var counter in coreCpuCounters) counter.Dispose();
        memoryCounter?.Dispose();
        try { hardware.Close(); } catch { }
        tray.Visible = false; tray.Dispose(); menu.Dispose();
    }
}

internal sealed class SettingsForm : Form
{
    private readonly MonitorSettings s;
    private readonly CheckBox fps, gpuLoad, gpuTemp, cpuLoad, cpuTemp, cpuCores, ram, detailed;
    private ComboBox position = null!, layout = null!, toggleKey = null!, settingsKey = null!;
    private readonly NumericUpDown fontSize, opacity, margin;
    private CheckBox toggleCtrl = null!, toggleAlt = null!, toggleShift = null!, settingsCtrl = null!, settingsAlt = null!, settingsShift = null!;
    private readonly Button fpsColor, gpuColor, cpuColor, ramColor;
    private static readonly Color Surface = Color.FromArgb(31, 36, 46);
    private static readonly Color Accent = Color.FromArgb(103, 180, 255);

    public SettingsForm(MonitorSettings settings)
    {
        s = settings;
        Text = "GreebMonitor • Настройки";
        StartPosition = FormStartPosition.Manual;
        FormBorderStyle = FormBorderStyle.None;
        BackColor = Color.FromArgb(19, 23, 31);
        ForeColor = Color.FromArgb(235, 239, 245);
        Font = new Font("Segoe UI", 9.5f);

        var screen = Screen.FromPoint(Cursor.Position).WorkingArea;
        int targetWidth = 1080, targetHeight = 900;
        int actualWidth = Math.Min(targetWidth, screen.Width - 24);
        int actualHeight = Math.Min(targetHeight, screen.Height - 24);
        Size = new Size(actualWidth, actualHeight);
        MinimumSize = new Size(Math.Min(720, actualWidth), Math.Min(600, actualHeight));
        Location = new Point(screen.Left + (screen.Width - Width) / 2, screen.Top + (screen.Height - Height) / 2);

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(22), BackColor = BackColor };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        Controls.Add(root);
        root.Controls.Add(new Label { Text = "Настройки GreebMonitor", Dock = DockStyle.Fill, Font = new Font("Segoe UI", 22, FontStyle.Bold), ForeColor = Color.White, TextAlign = ContentAlignment.MiddleLeft }, 0, 0);

        var viewport = new Panel { Dock = DockStyle.Fill, AutoScroll = screen.Height < 940 || screen.Width < 1120, BackColor = BackColor };
        root.Controls.Add(viewport, 0, 1);
        var grid = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, RowCount = 2, BackColor = BackColor, Padding = new Padding(0, 0, 8, 8) };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        viewport.Controls.Add(grid);

        var display = Card(grid, "01  Показатели", "Выберите данные для игрового HUD", 0, 0);
        fps = AddCheck(display, "FPS", s.ShowFps);
        gpuLoad = AddCheck(display, "Загрузка видеокарты", s.ShowGpuLoad);
        gpuTemp = AddCheck(display, "Температура видеокарты", s.ShowGpuTemp);
        cpuLoad = AddCheck(display, "Загрузка процессора", s.ShowCpuLoad);
        cpuTemp = AddCheck(display, "Температура процессора", s.ShowCpuTemp);
        cpuCores = AddCheck(display, "Графики физических ядер CPU", s.ShowCpuCores);
        ram = AddCheck(display, "Использование оперативной памяти", s.ShowRam);
        detailed = AddCheck(display, "Расширенные данные (VRAM и RAM)", s.Detailed);

        var appearance = Card(grid, "02  Внешний вид", "Положение и читаемость HUD", 1, 0);
        position = AddCombo(appearance, "Положение на экране", Enum.GetNames<OverlayPosition>(), s.Position.ToString());
        layout = AddCombo(appearance, "Расположение блоков", new[] { "TopStrip", "BottomStrip", "Stacked" }, s.Layout.ToString());
        fontSize = AddNumber(appearance, "Размер текста", 8, 30, s.FontSize);
        opacity = AddNumber(appearance, "Непрозрачность", 30, 100, s.OpacityPercent);
        margin = AddNumber(appearance, "Отступ от края", 0, 100, s.Margin);

        var colors = Card(grid, "03  Цветовая схема", "Нажмите на цвет для его изменения", 0, 1);
        fpsColor = AddColor(colors, "FPS", s.FpsColor);
        gpuColor = AddColor(colors, "GPU", s.GpuColor);
        cpuColor = AddColor(colors, "CPU", s.CpuColor);
        ramColor = AddColor(colors, "RAM", s.RamColor);

        var hotkeys = Card(grid, "04  Горячие клавиши", "Работают даже во время игры", 1, 1);
        AddHotkeyRow(hotkeys, "Показать / скрыть HUD", s.ToggleKey, s.ToggleCtrl, s.ToggleAlt, s.ToggleShift, out toggleKey, out toggleCtrl, out toggleAlt, out toggleShift);
        AddHotkeyRow(hotkeys, "Открыть настройки", s.SettingsKey, s.SettingsCtrl, s.SettingsAlt, s.SettingsShift, out settingsKey, out settingsCtrl, out settingsAlt, out settingsShift);

        var footer = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Padding = new Padding(0, 10, 0, 0) };
        root.Controls.Add(footer, 0, 2);
        var save = ActionButton("Сохранить", Accent, Color.FromArgb(15, 25, 38));
        var cancel = ActionButton("Отмена", Color.FromArgb(48, 56, 70), Color.White);
        save.Click += (_, _) => { SaveToModel(); DialogResult = DialogResult.OK; Close(); };
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        footer.Controls.Add(save); footer.Controls.Add(cancel);
        AcceptButton = save; CancelButton = cancel;
    }
    private static FlowLayoutPanel Card(TableLayoutPanel parent, string title, string subtitle, int column, int row)
    {
        var card = new FlowLayoutPanel { Width = 490, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Surface, Padding = new Padding(18), Margin = new Padding(0, 0, 12, 14) };
        card.Controls.Add(new Label { Text = title, AutoSize = true, Font = new Font("Segoe UI", 12, FontStyle.Bold), ForeColor = Accent, Margin = new Padding(0, 0, 0, 3) });
        card.Controls.Add(new Label { Text = subtitle, AutoSize = true, ForeColor = Color.FromArgb(150, 162, 180), Margin = new Padding(0, 0, 0, 12) });
        parent.Controls.Add(card, column, row); return card;
    }
    private void SaveToModel()
    {
        s.ShowFps = fps.Checked; s.ShowGpuLoad = gpuLoad.Checked; s.ShowGpuTemp = gpuTemp.Checked;
        s.ShowCpuLoad = cpuLoad.Checked; s.ShowCpuTemp = cpuTemp.Checked; s.ShowCpuCores = cpuCores.Checked; s.ShowRam = ram.Checked; s.Detailed = detailed.Checked;
        s.Position = Enum.Parse<OverlayPosition>(position.SelectedItem!.ToString()!);
        s.Layout = layout.SelectedItem!.ToString() switch { "BottomStrip" => OverlayLayout.BottomStrip, "Stacked" => OverlayLayout.Stacked, _ => OverlayLayout.TopStrip };
        s.FontSize = (int)fontSize.Value; s.OpacityPercent = (int)opacity.Value; s.Margin = (int)margin.Value;
        s.FpsColor = (string)fpsColor.Tag!; s.GpuColor = (string)gpuColor.Tag!; s.CpuColor = (string)cpuColor.Tag!; s.RamColor = (string)ramColor.Tag!;
        s.ToggleKey = (Keys)toggleKey.SelectedItem!; s.ToggleCtrl = toggleCtrl.Checked; s.ToggleAlt = toggleAlt.Checked; s.ToggleShift = toggleShift.Checked;
        s.SettingsKey = (Keys)settingsKey.SelectedItem!; s.SettingsCtrl = settingsCtrl.Checked; s.SettingsAlt = settingsAlt.Checked; s.SettingsShift = settingsShift.Checked;
    }
    private static CheckBox AddCheck(Control parent, string text, bool value)
    {
        var c = new CheckBox { Text = text, Checked = value, AutoSize = true, ForeColor = Color.FromArgb(226, 232, 241), BackColor = Surface, Margin = new Padding(2, 5, 2, 5) };
        parent.Controls.Add(c); return c;
    }
    private static void AddPair(Control parent, string label, Control control)
    {
        var row = new TableLayoutPanel { Width = 450, Height = 38, ColumnCount = 2, BackColor = Surface, Margin = new Padding(0, 2, 0, 2) };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58)); row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
        row.Controls.Add(new Label { Text = label, AutoSize = true, ForeColor = Color.FromArgb(215, 222, 233), Anchor = AnchorStyles.Left }, 0, 0);
        control.Anchor = AnchorStyles.Left; row.Controls.Add(control, 1, 0); parent.Controls.Add(row);
    }
    private static ComboBox AddCombo(Control parent, string label, string[] items, string selected)
    {
        var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220, BackColor = Color.FromArgb(43, 50, 63), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
        c.Items.AddRange(items); c.SelectedItem = selected; AddPair(parent, label, c); return c;
    }
    private static NumericUpDown AddNumber(Control parent, string label, int min, int max, int value)
    {
        var n = new NumericUpDown { Minimum = min, Maximum = max, Value = Math.Clamp(value, min, max), Width = 100, BackColor = Color.FromArgb(43, 50, 63), ForeColor = Color.White };
        AddPair(parent, label, n); return n;
    }
    private static Button AddColor(Control parent, string label, string color)
    {
        var parsed = ColorTranslator.FromHtml(color);
        var b = new Button { Text = color, Tag = color, BackColor = parsed, ForeColor = Contrast(parsed), Width = 110, Height = 29, FlatStyle = FlatStyle.Flat };
        b.FlatAppearance.BorderSize = 0;
        b.Click += (_, _) => { using var d = new ColorDialog { Color = ColorTranslator.FromHtml((string)b.Tag!) }; if (d.ShowDialog() == DialogResult.OK) { var hex = ColorTranslator.ToHtml(d.Color); b.Tag = hex; b.Text = hex; b.BackColor = d.Color; b.ForeColor = Contrast(d.Color); } };
        AddPair(parent, label, b); return b;
    }
    private static Button ActionButton(string text, Color back, Color fore)
    {
        var b = new Button { Text = text, Width = 130, Height = 38, BackColor = back, ForeColor = fore, FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold), Margin = new Padding(8, 0, 0, 0), Cursor = Cursors.Hand };
        b.FlatAppearance.BorderSize = 0; return b;
    }
    private static Color Contrast(Color c) => (c.R * 299 + c.G * 587 + c.B * 114) / 1000 > 140 ? Color.Black : Color.White;
    private static void AddHotkeyRow(Control parent, string label, Keys key, bool ctrl, bool alt, bool shift,
        out ComboBox keyBox, out CheckBox ctrlBox, out CheckBox altBox, out CheckBox shiftBox)
    {
        var row = new FlowLayoutPanel { Width = 450, Height = 42, WrapContents = false, BackColor = Surface, Margin = new Padding(0, 3, 0, 3), Padding = new Padding(0, 8, 0, 0) };
        row.Controls.Add(new Label { Text = label, Width = 190, AutoSize = false, ForeColor = Color.White, TextAlign = ContentAlignment.MiddleLeft });
        ctrlBox = new CheckBox { Text = "Ctrl", Checked = ctrl, AutoSize = true, ForeColor = Color.White, BackColor = Surface };
        altBox = new CheckBox { Text = "Alt", Checked = alt, AutoSize = true, ForeColor = Color.White, BackColor = Surface };
        shiftBox = new CheckBox { Text = "Shift", Checked = shift, AutoSize = true, ForeColor = Color.White, BackColor = Surface };
        keyBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 100, BackColor = Color.FromArgb(43, 50, 63), ForeColor = Color.White };
        var keys = new[] { Keys.G, Keys.F1, Keys.F2, Keys.F3, Keys.F4, Keys.F5, Keys.F6, Keys.F7, Keys.F8, Keys.F9, Keys.F10, Keys.F11, Keys.F12, Keys.Insert, Keys.Home, Keys.End, Keys.PageUp, Keys.PageDown, Keys.O };
        keyBox.Items.AddRange(keys.Cast<object>().ToArray()); keyBox.SelectedItem = key;
        row.Controls.Add(ctrlBox); row.Controls.Add(altBox); row.Controls.Add(shiftBox); row.Controls.Add(keyBox); parent.Controls.Add(row);
    }
}

internal sealed class FpsEtwCapture : IDisposable
{
    private static readonly Guid DxgiProvider = new("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9");
    private readonly object gate = new();
    private readonly ConcurrentQueue<long> presentTicks = new();
    private TraceEventSession? session;
    private Task? worker;
    private int targetPid;

    public void Start(int processId)
    {
        if (processId <= 0) throw new ArgumentOutOfRangeException(nameof(processId));
        Stop();
        while (presentTicks.TryDequeue(out _)) { }
        targetPid = processId;
        string sessionName = "GreebMonitor-" + Guid.NewGuid().ToString("N");
        var newSession = new TraceEventSession(sessionName) { StopOnDispose = true };
        try
        {
            newSession.EnableProvider(DxgiProvider, TraceEventLevel.Verbose, ulong.MaxValue);
            newSession.Source.Dynamic.All += data =>
            {
                if (data.ProcessID != targetPid) return;
                string eventName = data.EventName ?? string.Empty;
                if (eventName.Equals("Present_Start", StringComparison.OrdinalIgnoreCase) ||
                    eventName.Equals("PresentMultiplaneOverlay_Start", StringComparison.OrdinalIgnoreCase))
                {
                    presentTicks.Enqueue(Stopwatch.GetTimestamp());
                }
            };
            lock (gate) session = newSession;
            worker = Task.Factory.StartNew(() =>
            {
                try { newSession.Source.Process(); }
                catch (Exception) { }
            }, TaskCreationOptions.LongRunning);
        }
        catch
        {
            newSession.Dispose();
            throw;
        }
    }

    public double GetFps()
    {
        long now = Stopwatch.GetTimestamp();
        long cutoff = now - Stopwatch.Frequency;
        while (presentTicks.TryPeek(out long oldest) && oldest < cutoff)
            presentTicks.TryDequeue(out _);
        return presentTicks.IsEmpty ? double.NaN : presentTicks.Count;
    }

    public void Dispose() => Stop();

    private void Stop()
    {
        TraceEventSession? old;
        lock (gate)
        {
            old = session;
            session = null;
            targetPid = 0;
        }
        try { old?.Dispose(); } catch { }
        try { worker?.Wait(1000); } catch { }
        worker = null;
    }
}

internal sealed class CoreGraphPanel : Control
{
    private readonly List<double>[] history = Enumerable.Range(0, 12).Select(_ => new List<double>()).ToArray();
    private double[] values = Array.Empty<double>();
    public CoreGraphPanel()
    {
        DoubleBuffered = true; BackColor = Color.FromArgb(18, 21, 27); ForeColor = Color.White;
    }
    public void SetValues(double[] next)
    {
        values = next.ToArray();
        for (int i = 0; i < values.Length && i < history.Length; i++)
        {
            history[i].Add(values[i]);
            if (history[i].Count > 36) history[i].RemoveAt(0);
        }
        Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (values.Length == 0) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        int count = values.Length, gap = 6, cellW = Math.Max(30, (ClientSize.Width - gap * (count - 1)) / count);
        using var bg = new SolidBrush(Color.FromArgb(34, 39, 48));
        using var accent = new Pen(Color.FromArgb(255, 112, 190, 132), 2f);
        using var textBrush = new SolidBrush(Color.Gainsboro);
        for (int i = 0; i < count; i++)
        {
            int x = i * (cellW + gap);
            var rect = new Rectangle(x, 0, cellW, Height - 2);
            e.Graphics.FillRoundedRectangle(bg, rect, 5);

            // Compact two-digit core number at the left; the graph runs beside it.
            string number = (i + 1).ToString("00", CultureInfo.InvariantCulture);
            using var numberFont = new Font(Font.FontFamily, 9, FontStyle.Bold);
            using var valueFont = new Font(Font.FontFamily, 10, FontStyle.Bold);
            string loadText = double.IsFinite(values[i]) ? values[i].ToString("0", CultureInfo.InvariantCulture) + "%" : "—";
            var valueSize = e.Graphics.MeasureString(loadText, valueFont);
            e.Graphics.DrawString(loadText, valueFont, textBrush, x + (cellW - valueSize.Width) / 2f, 3);
            e.Graphics.DrawString(number, numberFont, textBrush, x + (cellW - e.Graphics.MeasureString(number, numberFont).Width) / 2f, 20);

            var points = history[i];
            int graphX = x + 5;
            int graphWidth = Math.Max(8, cellW - 10);
            int graphTop = 36;
            int graphHeight = Math.Max(20, Height - 42);
            using var gridPen = new Pen(Color.FromArgb(55, 120, 130, 145), 1f);
            e.Graphics.DrawLine(gridPen, graphX, graphTop + graphHeight / 2, graphX + graphWidth, graphTop + graphHeight / 2);
            if (points.Count > 1)
            {
                var line = new PointF[points.Count];
                for (int j = 0; j < points.Count; j++)
                {
                    double sample = double.IsFinite(points[j]) ? Math.Clamp(points[j], 0, 100) : 0;
                    line[j] = new PointF(graphX + j * graphWidth / (float)(points.Count - 1),
                        graphTop + graphHeight - (float)sample * graphHeight / 100f);
                }
                e.Graphics.DrawLines(accent, line);
            }
            else if (points.Count == 1 && double.IsFinite(points[0]))
            {
                float y = graphTop + graphHeight - (float)Math.Clamp(points[0], 0, 100) * graphHeight / 100f;
                e.Graphics.DrawLine(accent, graphX, y, graphX + graphWidth, y);
            }
        }
    }
}

internal static class GraphicsExtensions
{
    public static void FillRoundedRectangle(this Graphics graphics, Brush brush, Rectangle bounds, int radius)
    {
        using var path = new GraphicsPath();
        int d = radius * 2;
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90); path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90); path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure(); graphics.FillPath(brush, path);
    }
}

internal sealed class ProcessPickerForm : Form
{
    public ProcessChoice? Selected => list.SelectedItem as ProcessChoice;
    private readonly ListBox list = new() { Dock = DockStyle.Fill };
    public ProcessPickerForm()
    {
        Text = "Выбор игры"; StartPosition = FormStartPosition.CenterParent; Size = new Size(420, 500);
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2 };
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(panel); panel.Controls.Add(list, 0, 0);
        foreach (var p in Process.GetProcesses())
        {
            try { if (p.Id != Environment.ProcessId && !string.IsNullOrWhiteSpace(p.MainWindowTitle)) list.Items.Add(new ProcessChoice { Id = p.Id, Name = p.ProcessName }); }
            catch { }
            finally { p.Dispose(); }
        }
        var ok = new Button { Text = "Выбрать", DialogResult = DialogResult.OK, AutoSize = true };
        panel.Controls.Add(ok, 0, 1); AcceptButton = ok;
    }
}
