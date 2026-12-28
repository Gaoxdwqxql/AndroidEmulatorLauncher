using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AndroidEmulatorLauncher.Services;

public record ProcessInfo(int Pid, string Name, string CommandLine);

public static class ProcessManager
{
    /// <summary>按 AVD 名精准清理：杀掉命令行包含 -avd &lt;name&gt; 的 emulator.exe 及其进程树（含 qemu 子进程）。</summary>
    public static int KillByAvd(string avdName)
    {
        if (string.IsNullOrEmpty(avdName)) return 0;

        var procs = QueryEmulatorProcesses();
        int killed = 0;
        foreach (var proc in procs)
        {
            if (!MatchesAvd(proc.CommandLine, avdName)) continue;
            if (KillTree(proc.Pid)) killed++;
        }
        return killed;
    }

    /// <summary>清理所有 emulator 进程（保留给需要全清的场合）。</summary>
    public static int KillAll()
    {
        var procs = QueryEmulatorProcesses();
        int killed = 0;
        foreach (var proc in procs)
            if (KillTree(proc.Pid)) killed++;
        return killed;
    }

    private static bool KillTree(int pid)
    {
        try
        {
            var p = Process.GetProcessById(pid);
            p.Kill(entireProcessTree: true);
            return true;
        }
        catch { return false; }
    }

    private static bool MatchesAvd(string cmdline, string avdName)
    {
        if (string.IsNullOrEmpty(cmdline)) return false;
        var escaped = Regex.Escape(avdName);
        var pattern = $@"(?:^|\s)-avd\s+(?:""{escaped}""|{escaped})(?:\s|$)";
        return Regex.IsMatch(cmdline, pattern, RegexOptions.IgnoreCase);
    }

    private static List<ProcessInfo> QueryEmulatorProcesses()
    {
        try
        {
            // PowerShell + ConvertTo-Json，避开 wmic 弃用问题；-EncodedCommand 避免引号转义地狱
            const string ps =
                "Get-CimInstance Win32_Process -Filter \"Name='emulator.exe'\" | " +
                "Select-Object ProcessId,Name,CommandLine | ConvertTo-Json -Compress";

            var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(ps));

            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -NonInteractive -EncodedCommand {encoded}",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
            };

            using var p = Process.Start(psi);
            if (p == null) return new();

            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(6000);

            if (string.IsNullOrWhiteSpace(output)) return new();

            var result = new List<ProcessInfo>();
            using var doc = JsonDocument.Parse(output);
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in doc.RootElement.EnumerateArray())
                    TryParseEntry(el, result);
            }
            else if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                TryParseEntry(doc.RootElement, result);
            }
            return result;
        }
        catch { return new(); }
    }

    private static void TryParseEntry(JsonElement el, List<ProcessInfo> result)
    {
        if (el.ValueKind != JsonValueKind.Object) return;

        int pid = 0;
        string name = "", cmd = "";

        if (el.TryGetProperty("ProcessId", out var pidEl) && pidEl.ValueKind == JsonValueKind.Number)
            pid = pidEl.GetInt32();
        if (el.TryGetProperty("Name", out var nEl) && nEl.ValueKind == JsonValueKind.String)
            name = nEl.GetString() ?? "";
        if (el.TryGetProperty("CommandLine", out var cEl) && cEl.ValueKind == JsonValueKind.String)
            cmd = cEl.GetString() ?? "";

        if (pid > 0) result.Add(new ProcessInfo(pid, name, cmd));
    }
}