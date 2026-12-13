using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace DeskAvatar;

public sealed class StartupPluginCommandItem
{
    public string PluginId { get; set; } = "";
    public string Command { get; set; } = "";
    public string Args { get; set; } = "";
}

public sealed class PluginCommandInfo
{
    public string Name { get; init; } = "";
    public List<string> Aliases { get; init; } = new();
    public string Description { get; init; } = "";
    public string PluginId { get; init; } = "";
    public string PluginName { get; init; } = "";

    public bool MatchesPrefix(string prefix)
    {
        if (string.IsNullOrWhiteSpace(prefix) || prefix == "/") return true;
        if (Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;
        return Aliases.Any(a => a.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
    }

    public bool MatchesExact(string cmdToken)
    {
        if (string.Equals(Name, cmdToken, StringComparison.OrdinalIgnoreCase)) return true;
        return Aliases.Any(a => string.Equals(a, cmdToken, StringComparison.OrdinalIgnoreCase));
    }
}

public sealed class PetPluginInfo
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Version { get; init; } = "1.0.0";
    public string Runtime { get; init; } = "ws-external";
    public string Description { get; init; } = "";
    public string EntryPath { get; init; } = "";
    public bool RunOnStartup { get; init; } = true;
    public bool OneShot { get; init; } = true;
    public bool Enabled { get; set; } = true;
    public List<PluginCommandInfo> Commands { get; init; } = new();
}

/// <summary>
/// Generic plugin manager implementing pet-plugin-spec/1.0 (ws-external protocol plugins + slash commands).
/// </summary>
public sealed class PluginManager : IDisposable
{
    private readonly ConcurrentDictionary<string, Process> _running = new();
    private readonly object _reloadLock = new();
    private FileSystemWatcher? _watcher;
    private System.Threading.Timer? _debounceTimer;
    private Func<IEnumerable<string>>? _getDisabledIds;
    private Func<(string WsUrl, string WsToken)>? _getWsInfo;

    public List<PetPluginInfo> Plugins { get; private set; } = new();
    public event Action? PluginsReloaded;

    public static string PluginsRoot => Path.Combine(AppContext.BaseDirectory, "plugins");

    public void StartWatching(Func<IEnumerable<string>> getDisabledIds, Func<(string WsUrl, string WsToken)> getWsInfo)
    {
        _getDisabledIds = getDisabledIds;
        _getWsInfo = getWsInfo;
        Directory.CreateDirectory(PluginsRoot);

        try
        {
            _watcher?.Dispose();
            _watcher = new FileSystemWatcher(PluginsRoot)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.DirectoryName,
                EnableRaisingEvents = true
            };
            FileSystemEventHandler onFs = (_, e) =>
            {
                var ext = Path.GetExtension(e.FullPath).ToLowerInvariant();
                if (ext is ".json" or ".py" or "")
                    ScheduleDebouncedReload();
            };
            _watcher.Changed += onFs;
            _watcher.Created += onFs;
            _watcher.Deleted += onFs;
            _watcher.Renamed += (_, _) => ScheduleDebouncedReload();
        }
        catch { }
    }

    private void ScheduleDebouncedReload()
    {
        _debounceTimer?.Dispose();
        _debounceTimer = new System.Threading.Timer(_ =>
        {
            if (_getDisabledIds == null || _getWsInfo == null) return;
            var (url, token) = _getWsInfo();
            HotReload(_getDisabledIds(), url, token);
        }, null, 450, Timeout.Infinite);
    }

    public int HotReload(IEnumerable<string> disabledIds, string wsUrl, string wsToken, bool restartDaemons = true)
    {
        lock (_reloadLock)
        {
            StopAll();
            Discover(disabledIds);
            if (restartDaemons)
            {
                foreach (var p in Plugins)
                {
                    if (p.Enabled && !p.OneShot && p.RunOnStartup && p.Runtime == "ws-external")
                        LaunchPlugin(p, wsUrl, wsToken, delaySec: 0.5, command: "", args: "");
                }
            }
        }
        PluginsReloaded?.Invoke();
        return Plugins.Count;
    }

    public void Discover(IEnumerable<string> disabledIds)
    {
        var disabled = new HashSet<string>(disabledIds ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        var list = new List<PetPluginInfo>();
        Directory.CreateDirectory(PluginsRoot);

        foreach (var dir in Directory.EnumerateDirectories(PluginsRoot))
        {
            var manifestPath = Path.Combine(dir, "_manifest.json");
            if (!File.Exists(manifestPath)) continue;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
                var r = doc.RootElement;
                var id = r.TryGetProperty("id", out var idEl) ? (idEl.GetString() ?? "") : Path.GetFileName(dir);
                var name = r.TryGetProperty("name", out var nEl) ? (nEl.GetString() ?? id) : id;
                var entry = r.TryGetProperty("entry", out var eEl) ? (eEl.GetString() ?? "plugin.py") : "plugin.py";
                var entryPath = Path.Combine(dir, entry);
                if (!File.Exists(entryPath)) continue;

                var cmds = new List<PluginCommandInfo>();
                if (r.TryGetProperty("commands", out var cmdsEl) && cmdsEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var c in cmdsEl.EnumerateArray())
                    {
                        var cname = c.TryGetProperty("name", out var cn) ? (cn.GetString() ?? "").Trim() : "";
                        if (string.IsNullOrWhiteSpace(cname)) continue;
                        if (!cname.StartsWith('/')) cname = "/" + cname;
                        var aliases = new List<string>();
                        if (c.TryGetProperty("aliases", out var al) && al.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var a in al.EnumerateArray())
                            {
                                var s = (a.GetString() ?? "").Trim();
                                if (!string.IsNullOrWhiteSpace(s))
                                    aliases.Add(s.StartsWith('/') ? s : "/" + s);
                            }
                        }
                        cmds.Add(new PluginCommandInfo
                        {
                            Name = cname,
                            Aliases = aliases,
                            Description = c.TryGetProperty("description", out var cd) ? (cd.GetString() ?? "") : "",
                            PluginId = id,
                            PluginName = name
                        });
                    }
                }

                list.Add(new PetPluginInfo
                {
                    Id = id,
                    Name = name,
                    Version = r.TryGetProperty("version", out var vEl) ? (vEl.GetString() ?? "1.0.0") : "1.0.0",
                    Runtime = r.TryGetProperty("runtime", out var rtEl) ? (rtEl.GetString() ?? "ws-external") : "ws-external",
                    Description = r.TryGetProperty("description", out var dEl) ? (dEl.GetString() ?? "") : "",
                    EntryPath = entryPath,
                    RunOnStartup = !r.TryGetProperty("run_on_startup", out var rsEl) || rsEl.ValueKind != JsonValueKind.False,
                    OneShot = !r.TryGetProperty("one_shot", out var osEl) || osEl.ValueKind != JsonValueKind.False,
                    Enabled = !disabled.Contains(id),
                    Commands = cmds
                });
            }
            catch { }
        }
        Plugins = list;
    }

    public List<PluginCommandInfo> GetActiveCommands()
        => Plugins.Where(p => p.Enabled).SelectMany(p => p.Commands).ToList();

    public void RunStartupPlugins(string wsUrl, string wsToken, IReadOnlyList<StartupPluginCommandItem>? startupSequence = null, bool customized = false)
    {
        // 1. Always launch enabled long-running daemon plugins (!OneShot)
        foreach (var p in Plugins)
        {
            if (p.Enabled && !p.OneShot && p.RunOnStartup && p.Runtime == "ws-external")
                LaunchPlugin(p, wsUrl, wsToken, delaySec: 2.0, command: "", args: "");
        }

        // 2. Build ordered OneShot startup command queue
        var queue = new List<(PetPluginInfo Plugin, string Command, string Args)>();
        if (customized)
        {
            if (startupSequence != null)
            {
                foreach (var item in startupSequence)
                {
                    if (string.IsNullOrWhiteSpace(item.PluginId)) continue;
                    var p = Plugins.FirstOrDefault(x => string.Equals(x.Id, item.PluginId, StringComparison.OrdinalIgnoreCase));
                    if (p == null || !p.Enabled || p.Runtime != "ws-external") continue;
                    queue.Add((p, (item.Command ?? "").Trim(), (item.Args ?? "").Trim()));
                }
            }
        }
        else
        {
            foreach (var p in Plugins)
            {
                if (p.Enabled && p.OneShot && p.RunOnStartup && p.Runtime == "ws-external")
                {
                    var defaultCmd = p.Commands.FirstOrDefault()?.Name ?? "";
                    queue.Add((p, defaultCmd, ""));
                }
            }
        }

        if (queue.Count == 0) return;
        _ = RunCommandSequenceAsync(queue, wsUrl, wsToken, initialDelayMs: 4500);
    }

    public void RunStartupSequenceNow(string wsUrl, string wsToken, IReadOnlyList<StartupPluginCommandItem> startupSequence)
    {
        var queue = new List<(PetPluginInfo Plugin, string Command, string Args)>();
        foreach (var item in startupSequence)
        {
            if (string.IsNullOrWhiteSpace(item.PluginId)) continue;
            var p = Plugins.FirstOrDefault(x => string.Equals(x.Id, item.PluginId, StringComparison.OrdinalIgnoreCase));
            if (p == null || !p.Enabled || p.Runtime != "ws-external") continue;
            queue.Add((p, (item.Command ?? "").Trim(), (item.Args ?? "").Trim()));
        }
        if (queue.Count == 0) return;
        _ = RunCommandSequenceAsync(queue, wsUrl, wsToken, initialDelayMs: 0);
    }

    private async Task RunCommandSequenceAsync(List<(PetPluginInfo Plugin, string Command, string Args)> queue, string wsUrl, string wsToken, int initialDelayMs)
    {
        try
        {
            if (initialDelayMs > 0) await Task.Delay(initialDelayMs);
            for (int i = 0; i < queue.Count; i++)
            {
                var (plugin, cmd, args) = queue[i];
                var proc = LaunchPluginProcess(plugin, wsUrl, wsToken, delaySec: 0, command: cmd, args: args);
                if (proc != null)
                {
                    try
                    {
                        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(18));
                        await proc.WaitForExitAsync(cts.Token);
                    }
                    catch { }
                    finally
                    {
                        if (plugin.OneShot)
                        {
                            try { proc.Dispose(); } catch { }
                        }
                    }
                }
                if (i < queue.Count - 1) await Task.Delay(700);
            }
        }
        catch { }
    }

    public bool RunPluginNow(string pluginId, string wsUrl, string wsToken, string command = "", string args = "")
    {
        var p = Plugins.FirstOrDefault(x => string.Equals(x.Id, pluginId, StringComparison.OrdinalIgnoreCase));
        if (p == null || p.Runtime != "ws-external") return false;
        return LaunchPlugin(p, wsUrl, wsToken, delaySec: 0, command: command, args: args);
    }

    public bool TryExecuteSlashCommand(string rawInput, string wsUrl, string wsToken, out PluginCommandInfo? matched)
    {
        matched = null;
        var trimmed = (rawInput ?? "").Trim();
        if (!trimmed.StartsWith('/')) return false;

        var spaceIdx = trimmed.IndexOf(' ');
        var token = spaceIdx > 0 ? trimmed[..spaceIdx] : trimmed;
        var cmdArgs = spaceIdx > 0 ? trimmed[(spaceIdx + 1)..].Trim() : "";

        foreach (var cmd in GetActiveCommands())
        {
            if (cmd.MatchesExact(token))
            {
                matched = cmd;
                return RunPluginNow(cmd.PluginId, wsUrl, wsToken, command: cmd.Name, args: cmdArgs);
            }
        }
        return false;
    }

    private bool LaunchPlugin(PetPluginInfo p, string wsUrl, string wsToken, double delaySec, string command, string args)
        => LaunchPluginProcess(p, wsUrl, wsToken, delaySec, command, args) != null;

    private Process? LaunchPluginProcess(PetPluginInfo p, string wsUrl, string wsToken, double delaySec, string command, string args)
    {
        var pyExe = VtuberConfigHelper.ResolveRuntimePython();
        if (!File.Exists(pyExe) || !File.Exists(p.EntryPath)) return null;

        try
        {
            if (!p.OneShot && _running.TryRemove(p.Id, out var oldProc))
            {
                try { if (!oldProc.HasExited) oldProc.Kill(entireProcessTree: true); } catch { }
                oldProc.Dispose();
            }

            var psi = new ProcessStartInfo
            {
                FileName = pyExe,
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(p.EntryPath)!
            };
            psi.ArgumentList.Add("-u");
            psi.ArgumentList.Add(p.EntryPath);
            psi.ArgumentList.Add("--ws-url");
            psi.ArgumentList.Add(wsUrl);
            psi.ArgumentList.Add("--token");
            psi.ArgumentList.Add(wsToken ?? "");
            psi.ArgumentList.Add("--delay");
            psi.ArgumentList.Add(delaySec.ToString("F1", System.Globalization.CultureInfo.InvariantCulture));
            if (!string.IsNullOrWhiteSpace(command))
            {
                psi.ArgumentList.Add("--command");
                psi.ArgumentList.Add(command);
            }
            if (!string.IsNullOrWhiteSpace(args))
            {
                psi.ArgumentList.Add("--args");
                psi.ArgumentList.Add(args);
            }
            psi.ArgumentList.Add("--parent-pid");
            psi.ArgumentList.Add(Environment.ProcessId.ToString());
            psi.Environment["PYTHONIOENCODING"] = "utf-8";

            var proc = Process.Start(psi);
            if (proc == null) return null;
            if (!p.OneShot) _running[p.Id] = proc;
            return proc;
        }
        catch
        {
            return null;
        }
    }

    public void StopAll()
    {
        foreach (var kv in _running)
        {
            try { if (!kv.Value.HasExited) kv.Value.Kill(entireProcessTree: true); } catch { }
            kv.Value.Dispose();
        }
        _running.Clear();
    }

    public void Dispose()
    {
        try { _watcher?.Dispose(); } catch { }
        try { _debounceTimer?.Dispose(); } catch { }
        StopAll();
    }
}
