using System.Diagnostics;
using System.IO;
using System.Text;

namespace AndroidEmulatorLauncher.Services;

public record AdbDevice(string Serial, string State);

public static class AdbService
{
    private static string? _adbPath;
    private static bool _probed;

    public static string? FindAdb()
    {
        if (_probed) return _adbPath;
        _probed = true;

        var candidates = new List<string?>
        {
            CombineOrNull(Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT"), "platform-tools", "adb.exe"),
            CombineOrNull(Environment.GetEnvironmentVariable("ANDROID_HOME"), "platform-tools", "adb.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Android", "Sdk", "platform-tools", "adb.exe"),
        };

        // 从 emulator.exe 所在目录推断 SDK 根
        try
        {
            var emu = EmulatorLocator.FindEmulator();
            if (!string.IsNullOrEmpty(emu))
            {
                var sdkRoot = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(emu)!, ".."));
                candidates.Add(Path.Combine(sdkRoot, "platform-tools", "adb.exe"));
            }
        }
        catch { }

        foreach (var c in candidates)
        {
            if (!string.IsNullOrEmpty(c) && File.Exists(c))
            {
                _adbPath = c;
                return c;
            }
        }

        // PATH 兜底
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathEnv.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var p = Path.Combine(dir.Trim(), "adb.exe");
                if (File.Exists(p)) { _adbPath = p; return p; }
            }
            catch { }
        }

        return null;
    }

    public static List<AdbDevice> ListDevices(int timeoutMs = 5000)
    {
        var adb = FindAdb();
        if (adb == null) return new();

        try
        {
            var output = RunAdb(adb, "devices", timeoutMs);
            var result = new List<AdbDevice>();

            foreach (var raw in output.Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length == 0) continue;
                if (line.StartsWith("List of devices", StringComparison.OrdinalIgnoreCase)) continue;
                if (line.StartsWith("*", StringComparison.Ordinal)) continue;

                var parts = line.Split(new[] { '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2)
                    result.Add(new AdbDevice(parts[0], parts[1]));
            }
            return result;
        }
        catch { return new(); }
    }

    /// <summary>返回 "1" 表示已 boot 完成。</summary>
    public static string? GetBootCompleted(string serial)
    {
        var adb = FindAdb();
        if (adb == null) return null;
        try { return RunAdb(adb, $"-s {serial} shell getprop sys.boot_completed", 3000).Trim(); }
        catch { return null; }
    }

    /// <summary>优先通过 emulator 控制台获取 AVD 名；失败返回 null。</summary>
    public static string? GetAvdName(string serial)
    {
        var adb = FindAdb();
        if (adb == null) return null;
        try
        {
            var output = RunAdb(adb, $"-s {serial} emu avd name", 3000);
            var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length > 0)
            {
                var name = lines[0].Trim();
                if (name.Length > 0 && !name.Equals("KO", StringComparison.OrdinalIgnoreCase))
                    return name;
            }
            return null;
        }
        catch { return null; }
    }

    public static void StartServer()
    {
        var adb = FindAdb();
        if (adb == null) return;
        try { RunAdb(adb, "start-server", 5000); }
        catch { }
    }

    private static string RunAdb(string adbPath, string arguments, int timeoutMs)
    {
        var psi = new ProcessStartInfo
        {
            FileName = adbPath,
            Arguments = arguments,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        using var p = Process.Start(psi);
        if (p == null) return "";

        var output = p.StandardOutput.ReadToEnd();
        p.WaitForExit(timeoutMs);
        return output;
    }

    public static async Task<int> RunAdbAsync(string arguments, Action<string>? onOutput = null)
    {
        var adb = FindAdb();
        if (adb == null) return -1;

        var psi = new ProcessStartInfo
        {
            FileName = adb,
            Arguments = arguments,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        using var p = new Process { StartInfo = psi };
        p.OutputDataReceived += (_, e) => { if (e.Data != null) onOutput?.Invoke(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) onOutput?.Invoke(e.Data); };

        if (!p.Start()) return -1;
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        await p.WaitForExitAsync();
        return p.ExitCode;
    }

    private static string? CombineOrNull(string? root, params string[] parts)
    {
        if (string.IsNullOrEmpty(root)) return null;
        var p = root;
        foreach (var part in parts) p = Path.Combine(p, part);
        return p;
    }
}