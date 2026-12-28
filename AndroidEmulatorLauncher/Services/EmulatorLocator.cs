using System.Diagnostics;
using System.IO;
using System.Text;

namespace AndroidEmulatorLauncher.Services;

public static class EmulatorLocator
{
    public static string? FindEmulator()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var candidates = new List<string?>
        {
            Path.Combine(local, "Android", "Sdk", "emulator", "emulator.exe"),
            @"C:\Users\swq\AppData\Local\Android\Sdk\emulator\emulator.exe",
            CombineOrNull(Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT"), "emulator", "emulator.exe"),
            CombineOrNull(Environment.GetEnvironmentVariable("ANDROID_HOME"), "emulator", "emulator.exe"),
        };
        foreach (var c in candidates)
            if (!string.IsNullOrEmpty(c) && File.Exists(c)) return c;
        return null;
    }

    public static List<string> ListAvds(string emulatorPath)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = emulatorPath,
                Arguments = "-list-avds",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
            };
            using var p = Process.Start(psi);
            if (p == null) return new List<string>();
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(10000);
            return output
                .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(l => l.Trim())
                .Where(l => l.Length > 0)
                .ToList();
        }
        catch { return new List<string>(); }
    }

    private static string? CombineOrNull(string? root, params string[] parts)
    {
        if (string.IsNullOrEmpty(root)) return null;
        var p = root;
        foreach (var part in parts) p = Path.Combine(p, part);
        return p;
    }
}