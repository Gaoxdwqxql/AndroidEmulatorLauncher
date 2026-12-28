using System.Collections.Generic;
using System.Text;

namespace AndroidEmulatorLauncher.Models;

public class LaunchOptions
{
    public string PresetName { get; set; } = LaunchPresets.Default;
    public string GpuMode { get; set; } = "host";
    public bool DisableVulkan { get; set; } = true;
    public int? MemoryMb { get; set; }
    public int? Cores { get; set; }
    public string SnapshotMode { get; set; } = "default"; // default | cold | nosave
    public bool WritableSystem { get; set; }
    public bool NoBootAnim { get; set; }
    public bool Verbose { get; set; }
    public bool NoAudio { get; set; }
    public string HttpProxy { get; set; } = "";
    public string DnsServer { get; set; } = "";
    public string ExtraArgs { get; set; } = "";

    public LaunchOptions Clone() => (LaunchOptions)MemberwiseClone();

    public string BuildArguments(string avd)
    {
        var sb = new StringBuilder();
        sb.Append($"-avd \"{avd}\"");

        if (!string.IsNullOrWhiteSpace(GpuMode))
            sb.Append($" -gpu {GpuMode}");

        if (DisableVulkan)
            sb.Append(" -feature -Vulkan");

        if (MemoryMb is > 0)
            sb.Append($" -memory {MemoryMb.Value}");

        if (Cores is > 0)
            sb.Append($" -cores {Cores.Value}");

        switch (SnapshotMode)
        {
            case "cold": sb.Append(" -no-snapshot-load"); break;
            case "nosave": sb.Append(" -no-snapshot-save"); break;
        }

        if (WritableSystem) sb.Append(" -writable-system");
        if (NoBootAnim) sb.Append(" -no-boot-anim");
        if (Verbose) sb.Append(" -verbose");
        if (NoAudio) sb.Append(" -no-audio");

        if (!string.IsNullOrWhiteSpace(HttpProxy))
            sb.Append($" -http-proxy \"{HttpProxy.Trim()}\"");

        if (!string.IsNullOrWhiteSpace(DnsServer))
            sb.Append($" -dns-server {DnsServer.Trim()}");

        if (!string.IsNullOrWhiteSpace(ExtraArgs))
            sb.Append(" " + ExtraArgs.Trim());

        return sb.ToString();
    }

    public string Summary()
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(GpuMode)) parts.Add($"GPU {GpuMode}");
        if (MemoryMb is > 0) parts.Add($"{MemoryMb}MB");
        if (Cores is > 0) parts.Add($"{Cores} 核");
        if (SnapshotMode == "cold") parts.Add("冷启动");
        if (SnapshotMode == "nosave") parts.Add("不存快照");
        if (WritableSystem) parts.Add("可写系统");
        if (Verbose) parts.Add("详细日志");
        if (!string.IsNullOrWhiteSpace(ExtraArgs)) parts.Add("自定义参数");
        return parts.Count == 0 ? PresetName : string.Join(" · ", parts);
    }
}

public static class LaunchPresets
{
    public const string Default = "默认";
    public const string Compatible = "兼容稳定";
    public const string Software = "软件渲染";
    public const string Debug = "调试";
    public const string Custom = "自定义";

    public static readonly string[] All = { Default, Compatible, Software, Debug, Custom };

    public static LaunchOptions Create(string name)
    {
        var o = new LaunchOptions { PresetName = name };
        switch (name)
        {
            case Default:
                o.GpuMode = "host";
                o.DisableVulkan = true;
                break;

            case Compatible:
                o.GpuMode = "auto";
                o.DisableVulkan = false;
                o.SnapshotMode = "cold";
                o.NoBootAnim = true;
                break;

            case Software:
                o.GpuMode = "swiftshader_indirect";
                o.DisableVulkan = true;
                o.NoBootAnim = true;
                o.NoAudio = true;
                break;

            case Debug:
                o.GpuMode = "auto";
                o.DisableVulkan = false;
                o.Verbose = true;
                o.NoBootAnim = true;
                break;

            case Custom:
                o.PresetName = Custom;
                break;
        }
        return o;
    }
}