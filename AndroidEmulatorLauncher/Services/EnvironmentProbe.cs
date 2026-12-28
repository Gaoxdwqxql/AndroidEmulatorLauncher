using System.IO;
using AndroidEmulatorLauncher.Models;

namespace AndroidEmulatorLauncher.Services;

public static class EnvironmentProbe
{
    public static EnvCheck Probe()
    {
        var r = new EnvCheck();

        bool vtx = NativeMethods.IsProcessorFeaturePresent(NativeMethods.PF_VIRT_FIRMWARE_ENABLED);
        r.Vtx = vtx ? "固件已启用" : "未检测到（可能已被 Hyper-V 占用，或 BIOS 未开启）";

        var sysDir = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var vk = Path.Combine(sysDir, "vulkan-1.dll");
        r.Vulkan = File.Exists(vk) ? "已找到 vulkan-1.dll" : "未找到 vulkan-1.dll";

        var candidates = new[]
        {
            CombineOrNull(Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT"), "platform-tools", "adb.exe"),
            CombineOrNull(Environment.GetEnvironmentVariable("ANDROID_HOME"), "platform-tools", "adb.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                         "Android", "Sdk", "platform-tools", "adb.exe"),
        };
        r.Adb = "未找到 adb.exe";
        foreach (var c in candidates)
        {
            if (!string.IsNullOrEmpty(c) && File.Exists(c)) { r.Adb = c; break; }
        }
        return r;
    }

    private static string? CombineOrNull(string? root, params string[] parts)
    {
        if (string.IsNullOrEmpty(root)) return null;
        var p = root;
        foreach (var part in parts) p = Path.Combine(p, part);
        return p;
    }
}