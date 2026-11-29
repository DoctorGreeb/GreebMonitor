using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using LibreHardwareMonitor.Hardware;
using System.Windows.Forms;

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

internal sealed class ProcessChoice
{
    public int Id { get; init; }
    public string Name { get; init; } = "";
    public override string ToString() => $"{Name}  (PID {Id})";
}

public sealed class MonitorForm : Form
{
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 1000 };
    private readonly Label title = MakeLabel("GREEB MONITOR", 12, true, Color.DeepSkyBlue);
    private readonly Label cpuSummary = MakeLabel("CPU: warming up");
    private readonly Label cpuThermals = MakeLabel("CPU temperature / clock: —");
    private readonly Label gpuSummary = MakeLabel("GPU: waiting for NVIDIA telemetry");
    private readonly Label ramSummary = MakeLabel("RAM: —");
    private readonly Label gameSummary = MakeLabel("GAME: select a process");
    private readonly Label fpsSummary = MakeLabel("FPS: —     Frametime: — ms");
    private readonly Label lowsSummary = MakeLabel("1% Low: —     0.1% Low: —");
    private readonly Label graphSummary = MakeLabel("CPU  ▁▁▁▁▁▁▁▁▁▁     GPU  ▁▁▁▁▁▁▁▁▁▁");
    private readonly Label status = MakeLabel("Ready");
    private readonly ComboBox processPicker = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
    private readonly Button refreshProcesses = new() { Text = "Refresh games", AutoSize = true };
    private readonly Button captureButton = new() { Text = "Start FPS capture", AutoSize = true };
    private readonly Button overlayButton = new() { Text = "Overlay mode", AutoSize = true };
    private readonly Button presentMonButton = new() { Text = "Locate PresentMon", AutoSize = true };
    private readonly CheckBox compactCheck = new() { Text = "Compact overlay", AutoSize = true, ForeColor = Color.Gainsboro };
    private readonly FlowLayoutPanel coresPanel = new() { Dock = DockStyle.Fill, AutoScroll = true, WrapContents = true };
    private readonly List<Label> coreLabels = new();
    private readonly List<ProgressBar> coreBars = new();
    private readonly List<float> cpuHistory = new();
    private readonly List<float> gpuHistory = new();
    private readonly List<double> frameTimes = new();
    private readonly DateTime startedAt = DateTime.Now;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MemoryStatusEx
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);
    private readonly int logicalCores = Environment.ProcessorCount;
    private PerformanceCounter? totalCpu;
    private PerformanceCounter? memoryCounter;
    private PerformanceCounter[]? coreCounters;
    private readonly Computer hardware = new() { IsCpuEnabled = true, IsGpuEnabled = true };
    private IHardware? cpuHardware;
    private string? presentMonPath;
    private string? captureCsvPath;
    private Process? presentMonProcess;
    private long previousProcessCpu;
    private DateTime previousProcessSample = DateTime.MinValue;
    private int selectedPid;
    private bool overlayMode;
    private FormBorderStyle previousBorder;
    private Size previousSize;
    private double previousOpacity;

    public MonitorForm()
    {
        Text = "GreebMonitor";
        Name = "GreebMonitor";
        ClientSize = new Size(720, 610);
        MinimumSize = new Size(620, 480);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(18, 21, 27);
        ForeColor = Color.Gainsboro;
        Font = new Font("Segoe UI", 9);
        TopMost = true;
        BuildUi();
        InitializeCounters();
        InitializeHardware();
        RefreshProcessesList();
        timer.Tick += (_, _) => RefreshStats();
        timer.Start();
        Shown += (_, _) => RefreshStats();
        FormClosing += (_, _) => StopCapture();
        FormClosed += (_, _) => DisposeResources();
    }

    private static Label MakeLabel(string text, float size = 9, bool bold = false, Color? color = null) =>
        new() { Text = text, AutoSize = true, ForeColor = color ?? Color.Gainsboro, Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular), Margin = new Padding(3, 5, 3, 5) };

    private void BuildUi()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 8, Padding = new Padding(12), BackColor = BackColor };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        for (int i = 0; i < 6; i++) root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(root);

        var header = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false };
        header.Controls.Add(title);
        header.Controls.Add(new Label { Text = "  •  CPU / GPU / FPS / frametime", AutoSize = true, ForeColor = Color.Gray, Margin = new Padding(8, 8, 3, 3) });
        root.Controls.Add(header, 0, 0);

        AddRow(root, cpuSummary);
        AddRow(root, cpuThermals);
        AddRow(root, gpuSummary);
        AddRow(root, ramSummary);
        AddRow(root, graphSummary);
        AddRow(root, gameSummary);

        var bottom = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, AutoSize = true };
        bottom.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        bottom.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        bottom.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var gameControls = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
        gameControls.Controls.Add(processPicker);
        gameControls.Controls.Add(refreshProcesses);
        gameControls.Controls.Add(captureButton);
        bottom.Controls.Add(gameControls, 0, 0);
        var options = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
        options.Controls.Add(presentMonButton);
        options.Controls.Add(overlayButton);
        options.Controls.Add(compactCheck);
        bottom.Controls.Add(options, 0, 1);
        var details = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
        details.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        details.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        details.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        details.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        details.Controls.Add(fpsSummary, 0, 0);
        details.Controls.Add(lowsSummary, 0, 1);
        details.Controls.Add(status, 0, 2);
        details.Controls.Add(coresPanel, 0, 3);
        bottom.Controls.Add(details, 0, 2);
        root.Controls.Add(bottom, 0, 7);

        refreshProcesses.Click += (_, _) => RefreshProcessesList();
        processPicker.SelectedIndexChanged += (_, _) => SelectProcess();
        captureButton.Click += (_, _) => ToggleCapture();
        presentMonButton.Click += (_, _) => LocatePresentMon();
        overlayButton.Click += (_, _) => ToggleOverlay();
        compactCheck.CheckedChanged += (_, _) => ApplyCompactMode();
    }

    private static void AddRow(TableLayoutPanel root, Control control)
    {
        var panel = new Panel { Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(0, 1, 0, 1) };
        control.Dock = DockStyle.Fill;
        panel.Controls.Add(control);
        root.Controls.Add(panel);
    }

    private void InitializeCounters()
    {
        try
        {
            totalCpu = new PerformanceCounter("Processor", "% Processor Time", "_Total");
            coreCounters = Enumerable.Range(0, logicalCores)
                .Select(i => new PerformanceCounter("Processor", "% Processor Time", i.ToString(CultureInfo.InvariantCulture)))
                .ToArray();
            memoryCounter = new PerformanceCounter("Memory", "% Committed Bytes In Use");
            _ = totalCpu.NextValue();
            foreach (var counter in coreCounters) _ = counter.NextValue();
            _ = memoryCounter.NextValue();
            for (int i = 0; i < logicalCores; i++)
            {
                var cell = new FlowLayoutPanel { Width = 165, Height = 30, WrapContents = false, Margin = new Padding(2) };
                var label = MakeLabel($"CPU{i:00}  0%");
                label.Width = 65;
                var bar = new ProgressBar { Width = 90, Height = 16, Maximum = 100, Margin = new Padding(2, 6, 2, 2) };
                cell.Controls.Add(label);
                cell.Controls.Add(bar);
                coresPanel.Controls.Add(cell);
                coreLabels.Add(label);
                coreBars.Add(bar);
            }
        }
        catch (Exception ex) { status.Text = "CPU counters: " + ex.Message; }
    }

    private void InitializeHardware()
    {
        try
        {
            hardware.Open();
            cpuHardware = hardware.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu);
            status.Text = "Hardware sensors initialized. CPU temperature depends on sensor support.";
        }
        catch (Exception ex) { status.Text = "Hardware sensor init: " + ex.Message; }
    }

    private void RefreshProcessesList()
    {
        int keep = (processPicker.SelectedItem as ProcessChoice)?.Id ?? selectedPid;
        var choices = new List<ProcessChoice>();
        foreach (var process in Process.GetProcesses())
        {
            try
            {
                if (string.IsNullOrWhiteSpace(process.MainWindowTitle) || process.Id == Environment.ProcessId) continue;
                choices.Add(new ProcessChoice { Id = process.Id, Name = process.ProcessName });
            }
            catch { }
            finally { process.Dispose(); }
        }
        choices = choices.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
        processPicker.BeginUpdate();
        processPicker.Items.Clear();
        foreach (var item in choices) processPicker.Items.Add(item);
        int index = choices.FindIndex(p => p.Id == keep);
        if (index < 0 && choices.Count > 0) index = choices.FindIndex(p => p.Name.Contains("gta", StringComparison.OrdinalIgnoreCase));
        if (index >= 0) processPicker.SelectedIndex = index;
        processPicker.EndUpdate();
        status.Text = $"Detected {choices.Count} visible applications.";
    }

    private void SelectProcess()
    {
        if (processPicker.SelectedItem is not ProcessChoice choice) return;
        selectedPid = choice.Id;
        previousProcessCpu = 0;
        previousProcessSample = DateTime.MinValue;
        gameSummary.Text = $"GAME: {choice.Name}.exe  | PID {choice.Id}";
        if (presentMonProcess is { HasExited: false })
        {
            StopCapture();
            StartCapture();
        }
    }

    private void RefreshStats()
    {
        try
        {
            if (totalCpu is not null)
            {
                float value = Math.Clamp(totalCpu.NextValue(), 0, 100);
                cpuSummary.Text = $"CPU TOTAL  {value:0}%     THREADS  {logicalCores}     UPTIME  {(DateTime.Now - startedAt):hh\\:mm\\:ss}";
                cpuHistory.Add(value);
                if (cpuHistory.Count > 40) cpuHistory.RemoveAt(0);
            }
            if (coreCounters is not null)
            {
                for (int i = 0; i < coreCounters.Length; i++)
                {
                    int value = Math.Clamp((int)Math.Round(coreCounters[i].NextValue()), 0, 100);
                    coreLabels[i].Text = $"CPU{i:00} {value,3}%";
                    coreBars[i].Value = value;
                }
            }
            if (memoryCounter is not null)
            {
                float committed = memoryCounter.NextValue();
                var memory = new MemoryStatusEx { dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>() };
                if (GlobalMemoryStatusEx(ref memory))
                {
                    double usedGb = (memory.ullTotalPhys - memory.ullAvailPhys) / 1073741824d;
                    double totalGb = memory.ullTotalPhys / 1073741824d;
                    ramSummary.Text = $"RAM  {usedGb:0.0}/{totalGb:0.0} GB used  |  Commit {committed:0}%";
                }
            }
            RefreshCpuSensors();
            RefreshSelectedProcess();
            RefreshGpu();
            RefreshFrameData();
            graphSummary.Text = $"CPU  {Spark(cpuHistory)}     GPU  {Spark(gpuHistory)}";
        }
        catch (Exception ex) { status.Text = "Update: " + ex.Message; }
    }

    private void RefreshCpuSensors()
    {
        if (cpuHardware is null) { cpuThermals.Text = "CPU TEMP / CLOCK  sensor unavailable (try administrator mode)"; return; }
        try
        {
            cpuHardware.Update();
            foreach (var sub in cpuHardware.SubHardware) sub.Update();
            var sensors = cpuHardware.Sensors.Concat(cpuHardware.SubHardware.SelectMany(h => h.Sensors)).ToList();
            var temp = sensors.Where(s => s.SensorType == SensorType.Temperature && s.Value.HasValue)
                .OrderByDescending(s => s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase) || s.Name.Contains("Tctl", StringComparison.OrdinalIgnoreCase))
                .FirstOrDefault();
            var clock = sensors.Where(s => s.SensorType == SensorType.Clock && s.Value.HasValue).OrderByDescending(s => s.Value).FirstOrDefault();
            cpuThermals.Text = $"CPU TEMP  {(temp?.Value is float t ? $"{t:0}°C ({temp.Name})" : "—")}     CLOCK  {(clock?.Value is float c ? $"{c:0} MHz" : "—")}";
        }
        catch { cpuThermals.Text = "CPU TEMP / CLOCK  sensor read unavailable"; }
    }

    private void RefreshSelectedProcess()
    {
        if (selectedPid <= 0) return;
        try
        {
            using var p = Process.GetProcessById(selectedPid);
            double cpuPercent = 0;
            DateTime now = DateTime.UtcNow;
            long cpuTime = p.TotalProcessorTime.Ticks;
            if (previousProcessSample != DateTime.MinValue)
            {
                double elapsed = (now - previousProcessSample).TotalMilliseconds;
                if (elapsed > 0) cpuPercent = (cpuTime - previousProcessCpu) / (elapsed * TimeSpan.TicksPerMillisecond) / Environment.ProcessorCount * 100;
            }
            previousProcessCpu = cpuTime;
            previousProcessSample = now;
            gameSummary.Text = $"GAME: {p.ProcessName}.exe  | CPU {Math.Clamp(cpuPercent, 0, 100):0}%  | RAM {p.WorkingSet64 / 1073741824d:0.00} GB  | PID {selectedPid}";
        }
        catch { gameSummary.Text = "GAME: process exited — choose another application"; }
    }

    private void RefreshGpu()
    {
        try
        {
            using var process = new Process();
            process.StartInfo = new ProcessStartInfo
            {
                FileName = "nvidia-smi.exe",
                Arguments = "--query-gpu=index,name,utilization.gpu,temperature.gpu,memory.used,memory.total,power.draw,clocks.gr --format=csv,noheader,nounits",
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
            };
            process.Start();
            string output = process.StandardOutput.ReadToEnd();
            process.WaitForExit(1200);
            var lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            var formatted = new List<string>();
            float maxLoad = 0;
            foreach (string line in lines)
            {
                var f = line.Split(',', StringSplitOptions.TrimEntries);
                if (f.Length < 8) continue;
                if (float.TryParse(f[2], NumberStyles.Any, CultureInfo.InvariantCulture, out float load)) maxLoad = Math.Max(maxLoad, load);
                formatted.Add($"GPU{f[0]} {f[1]}  {f[2]}%  {f[3]}°C  VRAM {f[4]}/{f[5]} MB  {f[6]} W  {f[7]} MHz");
            }
            gpuSummary.Text = formatted.Count == 0 ? "GPU: NVIDIA telemetry unavailable" : string.Join("   |   ", formatted);
            gpuHistory.Add(maxLoad);
            if (gpuHistory.Count > 40) gpuHistory.RemoveAt(0);
        }
        catch { gpuSummary.Text = "GPU: nvidia-smi.exe unavailable"; }
    }

    private void ToggleCapture()
    {
        if (presentMonProcess is { HasExited: false }) { StopCapture(); return; }
        StartCapture();
    }

    private void StartCapture()
    {
        if (selectedPid <= 0) { status.Text = "Select a running game/application first."; return; }
        if (string.IsNullOrWhiteSpace(presentMonPath) || !File.Exists(presentMonPath))
        {
            LocatePresentMon();
            if (string.IsNullOrWhiteSpace(presentMonPath)) return;
        }
        try
        {
            captureCsvPath = Path.Combine(AppContext.BaseDirectory, $"GreebMonitor-{selectedPid}.csv");
            if (File.Exists(captureCsvPath)) File.Delete(captureCsvPath);
            string processName = (processPicker.SelectedItem as ProcessChoice)?.Name ?? "";
            var psi = new ProcessStartInfo
            {
                FileName = presentMonPath,
                Arguments = $"--process_name \"{processName}.exe\" --output_file \"{captureCsvPath}\" --no_console_stats --v1_metrics",
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(presentMonPath)!
            };
            presentMonProcess = Process.Start(psi);
            captureButton.Text = "Stop FPS capture";
            status.Text = "PresentMon capture running. If metrics stay blank, run GreebMonitor as administrator.";
        }
        catch (Exception ex) { status.Text = "Could not start PresentMon: " + ex.Message; }
    }

    private void LocatePresentMon()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Select PresentMon console executable",
            Filter = "PresentMon executable|PresentMon*.exe;PresentMon.exe|Executable files|*.exe|All files|*.*"
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            presentMonPath = dialog.FileName;
            status.Text = "PresentMon: " + Path.GetFileName(presentMonPath);
            if (selectedPid > 0) StartCapture();
        }
    }

    private void StopCapture()
    {
        try
        {
            if (presentMonProcess is { HasExited: false }) presentMonProcess.Kill(true);
            presentMonProcess?.Dispose();
        }
        catch { }
        presentMonProcess = null;
        captureButton.Text = "Start FPS capture";
        status.Text = "FPS capture stopped.";
    }

    private void RefreshFrameData()
    {
        if (string.IsNullOrWhiteSpace(captureCsvPath) || !File.Exists(captureCsvPath)) return;
        try
        {
            using var reader = new StreamReader(captureCsvPath, Encoding.UTF8, true);
            string? headerLine = reader.ReadLine();
            if (string.IsNullOrWhiteSpace(headerLine)) return;
            var headers = headerLine.Split(',');
            int frameIndex = Array.FindIndex(headers, h => h.Trim().Equals("MsBetweenPresents", StringComparison.OrdinalIgnoreCase));
            if (frameIndex < 0) frameIndex = Array.FindIndex(headers, h => h.Trim().Equals("MsBetweenDisplayChange", StringComparison.OrdinalIgnoreCase));
            if (frameIndex < 0) { status.Text = "PresentMon CSV: frame-time column not found."; return; }
            var values = new List<double>();
            string? line;
            while ((line = reader.ReadLine()) is not null)
            {
                var fields = line.Split(',');
                if (fields.Length <= frameIndex) continue;
                if (double.TryParse(fields[frameIndex], NumberStyles.Any, CultureInfo.InvariantCulture, out double ms) && ms > 0 && ms < 1000)
                    values.Add(ms);
            }
            if (values.Count == 0) return;
            frameTimes.Clear();
            frameTimes.AddRange(values.TakeLast(30000));
            var recent = frameTimes.TakeLast(120).ToArray();
            double avg = recent.Average();
            fpsSummary.Text = $"FPS  {1000d / avg:0} avg (last 120 frames)     Frametime  {avg:0.00} ms     Samples {frameTimes.Count}";
            lowsSummary.Text = $"1% Low  {LowPercent(frameTimes, 0.01):0} FPS     0.1% Low  {LowPercent(frameTimes, 0.001):0} FPS";
        }
        catch (IOException) { }
        catch (Exception ex) { status.Text = "Frame data: " + ex.Message; }
    }

    private static double LowPercent(List<double> times, double fraction)
    {
        if (times.Count < 20) return 0;
        var slowest = times.OrderByDescending(x => x).Take(Math.Max(1, (int)Math.Ceiling(times.Count * fraction)));
        double averageMs = slowest.Average();
        return averageMs > 0 ? 1000d / averageMs : 0;
    }

    private static string Spark(List<float> values)
    {
        const string chars = "▁▂▃▄▅▆▇█";
        if (values.Count == 0) return "──────────";
        return new string(values.TakeLast(10).Select(v => chars[Math.Clamp((int)Math.Round(v / 100f * 7), 0, 7)]).ToArray());
    }

    protected override void WndProc(ref Message m)
    {
        const int WmNcHitTest = 0x84;
        const int HtCaption = 2;
        if (overlayMode && m.Msg == WmNcHitTest)
        {
            m.Result = (IntPtr)HtCaption;
            return;
        }
        base.WndProc(ref m);
    }

    private void ToggleOverlay()
    {
        overlayMode = !overlayMode;
        if (overlayMode)
        {
            previousBorder = FormBorderStyle;
            previousSize = Size;
            previousOpacity = Opacity;
            FormBorderStyle = FormBorderStyle.None;
            Opacity = 0.84;
            TopMost = true;
            compactCheck.Checked = true;
            status.Text = "Overlay mode enabled. Position the window before launching the game.";
        }
        else
        {
            FormBorderStyle = previousBorder;
            Opacity = previousOpacity <= 0 ? 1 : previousOpacity;
            Size = previousSize;
            compactCheck.Checked = false;
        }
    }

    private void ApplyCompactMode()
    {
        coresPanel.Visible = !compactCheck.Checked;
        ClientSize = compactCheck.Checked ? new Size(720, 260) : new Size(720, 610);
        if (overlayMode) Opacity = compactCheck.Checked ? 0.84 : 0.94;
    }

    private void DisposeResources()
    {
        timer.Stop();
        totalCpu?.Dispose();
        memoryCounter?.Dispose();
        if (coreCounters is not null) foreach (var counter in coreCounters) counter.Dispose();
        try { hardware.Close(); } catch { }
        StopCapture();
    }
}
