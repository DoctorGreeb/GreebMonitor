using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace GameMonitor;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MonitorForm());
    }
}

public sealed class MonitorForm : Form
{
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 1000 };
    private readonly Label cpu = new();
    private readonly Label gpu = new();
    private readonly Label ram = new();
    private readonly Label uptime = new();
    private readonly List<ProgressBar> bars = new();
    private readonly List<Label> coreLabels = new();
    private PerformanceCounter[]? coreCounters;
    private PerformanceCounter? totalCpu;
    private PerformanceCounter? memoryCounter;
    private readonly DateTime startedAt = DateTime.Now;
    private readonly int logicalCores = Environment.ProcessorCount;

    public MonitorForm()
    {
        Text = "GreebMonitor";
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Location = new Point(20, 20);
        BackColor = Color.FromArgb(20, 22, 27);
        ForeColor = Color.White;
        Font = new Font("Consolas", 9);
        BuildUi();
        InitializeCounters();
        timer.Tick += (_, _) => RefreshStats();
        timer.Start();
        Shown += (_, _) => RefreshStats();
        FormClosed += (_, _) => DisposeCounters();
    }

    private void BuildUi()
    {
        int rows = (logicalCores + 1) / 2;
        ClientSize = new Size(460, 126 + rows * 25);

        var heading = new Label
        {
            Text = "GREEB MONITOR",
            Font = new Font("Consolas", 12, FontStyle.Bold),
            ForeColor = Color.DeepSkyBlue,
            AutoSize = true,
            Location = new Point(12, 10)
        };
        cpu.SetBounds(12, 39, 430, 20);
        gpu.SetBounds(12, 61, 435, 34);
        ram.SetBounds(12, 97, 200, 20);
        uptime.SetBounds(230, 97, 210, 20);
        Controls.AddRange(new Control[] { heading, cpu, gpu, ram, uptime });

        for (int i = 0; i < logicalCores; i++)
        {
            int col = i % 2, row = i / 2;
            var label = new Label
            {
                Text = $"CPU{i:00}   0%",
                Location = new Point(12 + col * 225, 126 + row * 25),
                Size = new Size(70, 19),
                TextAlign = ContentAlignment.MiddleLeft
            };
            var bar = new ProgressBar
            {
                Location = new Point(82 + col * 225, 128 + row * 25),
                Size = new Size(130, 15),
                Minimum = 0,
                Maximum = 100
            };
            coreLabels.Add(label);
            bars.Add(bar);
            Controls.Add(label);
            Controls.Add(bar);
        }
    }

    private void InitializeCounters()
    {
        try
        {
            totalCpu = new PerformanceCounter("Processor", "% Processor Time", "_Total");
            coreCounters = Enumerable.Range(0, logicalCores)
                .Select(i => new PerformanceCounter("Processor", "% Processor Time", i.ToString()))
                .ToArray();
            memoryCounter = new PerformanceCounter("Memory", "% Committed Bytes In Use");
            _ = totalCpu.NextValue();
            foreach (var counter in coreCounters) _ = counter.NextValue();
            _ = memoryCounter.NextValue();
        }
        catch (Exception ex)
        {
            cpu.Text = "CPU counters unavailable: " + ex.Message;
        }
    }

    private void RefreshStats()
    {
        try
        {
            if (totalCpu is not null)
                cpu.Text = $"CPU TOTAL  {totalCpu.NextValue():0}%     LOGICAL THREADS  {logicalCores}";
            if (coreCounters is not null)
            {
                for (int i = 0; i < coreCounters.Length; i++)
                {
                    int value = Math.Clamp((int)Math.Round(coreCounters[i].NextValue()), 0, 100);
                    coreLabels[i].Text = $"CPU{i:00} {value,3}%";
                    bars[i].Value = value;
                }
            }
            if (memoryCounter is not null)
                ram.Text = $"RAM COMMITTED  {memoryCounter.NextValue():0}%";
            uptime.Text = $"UPTIME  {(DateTime.Now - startedAt):hh\\:mm\\:ss}";
        }
        catch (Exception ex)
        {
            cpu.Text = "Monitoring error: " + ex.Message;
        }

        gpu.Text = ReadNvidiaStats();
    }

    private static string ReadNvidiaStats()
    {
        try
        {
            using var process = new Process();
            process.StartInfo = new ProcessStartInfo
            {
                FileName = "nvidia-smi.exe",
                Arguments = "--query-gpu=index,name,utilization.gpu,temperature.gpu,memory.used,memory.total,power.draw,clocks.gr,clocks.mem --format=csv,noheader,nounits",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            process.Start();
            string output = process.StandardOutput.ReadToEnd();
            process.WaitForExit(1500);

            var lines = output.Split(new[] { '\\r', '\\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length == 0) return "NVIDIA GPU: no data (check NVIDIA driver / nvidia-smi)";
            return string.Join(Environment.NewLine, lines.Select(line =>
            {
                var fields = line.Split(',', StringSplitOptions.TrimEntries);
                if (fields.Length < 9) return "GPU: " + line;
                return $"GPU{fields[0]} {fields[2]}%  {fields[3]}°C  VRAM {fields[4]}/{fields[5]} MB  {fields[6]} W  Core {fields[7]} MHz";
            }));
        }
        catch
        {
            return "NVIDIA GPU: nvidia-smi.exe unavailable";
        }
    }

    private void DisposeCounters()
    {
        timer.Stop();
        totalCpu?.Dispose();
        memoryCounter?.Dispose();
        if (coreCounters is not null)
            foreach (var counter in coreCounters) counter.Dispose();
    }
}
