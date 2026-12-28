using System.IO;

namespace AndroidEmulatorLauncher.Services;

public static class LogManager
{
    public const int KeepLogs = 10;

    public static string GetLogDir()
    {
        // 与原 C++ 一致：D 盘存在就走 D:\Application\.public_appdata\...
        if (Directory.Exists("D:\\"))
            return Path.Combine("D:\\Application\\.public_appdata", "AndroidEmulatorLauncher", "log");
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(local, "AndroidEmulatorLauncher", "log");
    }

    public static void CleanupOldLogs(string dir, int keep)
    {
        if (!Directory.Exists(dir)) return;
        try
        {
            var items = Directory.EnumerateFiles(dir, "*.log")
                .Select(p => (Path: p, Time: File.GetLastWriteTimeUtc(p)))
                .OrderByDescending(x => x.Time)
                .ToList();
            for (int i = keep; i < items.Count; i++)
            {
                try { File.Delete(items[i].Path); } catch { }
            }
        }
        catch { }
    }
}