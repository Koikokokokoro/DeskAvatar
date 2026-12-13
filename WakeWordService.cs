using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace DeskAvatar;

/// <summary>
/// Manages the offline CPU-only (0 VRAM) SenseVoice wake-word listener subprocess.
/// </summary>
public sealed class WakeWordService : IDisposable
{
    private Process? _proc;
    private CancellationTokenSource? _cts;

    public bool IsRunning => _proc != null && !_proc.HasExited;
    public string StatusText { get; private set; } = "未启用";

    public event Action<string>? StatusChanged;
    public event Action<string>? WakeTriggered;
    public event Action<string, string>? CommandRecognized;

    public void Restart(bool enabled, string keywords, string micName, double threshold)
    {
        Stop();
        KillOrphanWorkers();
        if (!enabled)
        {
            SetStatus("未启用");
            return;
        }

        var pyExe = VtuberConfigHelper.ResolveRuntimePython();
        var modelDir = VtuberConfigHelper.ResolveSenseVoiceModelDir();
        var workerScript = Path.Combine(AppContext.BaseDirectory, "vrm", "wake_word_worker.py");

        if (!File.Exists(pyExe) || !Directory.Exists(modelDir) || !File.Exists(workerScript))
        {
            SetStatus("缺少本地 SenseVoice 模型或 Python 环境");
            return;
        }

        try
        {
            _cts = new CancellationTokenSource();
            var kw = string.IsNullOrWhiteSpace(keywords) ? "心奈,日和" : keywords.Trim();
            var mic = string.IsNullOrWhiteSpace(micName) ? "" : micName.Trim();
            var thr = Math.Clamp(threshold, 0.005, 0.1).ToString("F4", System.Globalization.CultureInfo.InvariantCulture);

            var psi = new ProcessStartInfo
            {
                FileName = pyExe,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = AppContext.BaseDirectory
            };
            psi.ArgumentList.Add("-u");
            psi.ArgumentList.Add(workerScript);
            psi.ArgumentList.Add("--model-dir");
            psi.ArgumentList.Add(modelDir);
            psi.ArgumentList.Add("--keywords");
            psi.ArgumentList.Add(kw);
            psi.ArgumentList.Add("--mic");
            psi.ArgumentList.Add(mic);
            psi.ArgumentList.Add("--threshold");
            psi.ArgumentList.Add(thr);
            psi.ArgumentList.Add("--parent-pid");
            psi.ArgumentList.Add(Environment.ProcessId.ToString());
            psi.Environment["PYTHONIOENCODING"] = "utf-8";

            _proc = Process.Start(psi);
            if (_proc == null)
            {
                SetStatus("启动唤醒进程失败");
                return;
            }

            SetStatus("加载模型中...");
            var procRef = _proc;
            var ct = _cts.Token;
            _ = Task.Run(() => ReadLoopAsync(procRef, ct), ct);
        }
        catch (Exception ex)
        {
            SetStatus($"启动失败: {ex.Message}");
        }
    }

    private async Task ReadLoopAsync(Process proc, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && !proc.HasExited)
            {
                var line = await proc.StandardOutput.ReadLineAsync(ct);
                if (line == null) break;
                if (string.IsNullOrWhiteSpace(line)) continue;

                try
                {
                    using var doc = JsonDocument.Parse(line);
                    var r = doc.RootElement;
                    var ev = r.TryGetProperty("event", out var evEl) ? (evEl.GetString() ?? "") : "";
                    if (ev == "ready")
                    {
                        SetStatus("监听中 (0 显存)");
                    }
                    else if (ev == "wake")
                    {
                        var kw = r.TryGetProperty("keyword", out var kwEl) ? (kwEl.GetString() ?? "") : "";
                        WakeTriggered?.Invoke(kw);
                    }
                    else if (ev == "command")
                    {
                        var kw = r.TryGetProperty("keyword", out var kwEl) ? (kwEl.GetString() ?? "") : "";
                        var txt = r.TryGetProperty("text", out var tEl) ? (tEl.GetString() ?? "") : "";
                        if (!string.IsNullOrWhiteSpace(txt))
                            CommandRecognized?.Invoke(kw, txt);
                    }
                    else if (ev == "error")
                    {
                        var msg = r.TryGetProperty("message", out var mEl) ? (mEl.GetString() ?? "未知错误") : "未知错误";
                        SetStatus($"错误: {msg}");
                    }
                }
                catch { }
            }
        }
        catch { }
    }

    private void SetStatus(string s)
    {
        StatusText = s;
        StatusChanged?.Invoke(s);
    }

    private static void KillOrphanWorkers()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "powershell",
                Arguments = "-NoProfile -Command \"Get-CimInstance Win32_Process -Filter \\\"Name like 'python%'\\\" | Where-Object { $_.CommandLine -like '*wake_word_worker.py*' } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }\"",
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            p?.WaitForExit(3000);
        }
        catch { }
    }

    public void Stop()
    {
        try { _cts?.Cancel(); } catch { }
        if (_proc != null)
        {
            try
            {
                if (!_proc.HasExited) _proc.Kill(entireProcessTree: true);
            }
            catch { }
            _proc.Dispose();
            _proc = null;
        }
        _cts?.Dispose();
        _cts = null;
    }

    public void Dispose() => Stop();
}
