namespace AndroidEmulatorLauncher.Models;

public class DiagnosisRule
{
    public string Name { get; init; } = "";
    public string Cause { get; init; } = "";
    public string Fix { get; init; } = "";
    public string[] Strong { get; init; } = Array.Empty<string>();
    public string[] Weak { get; init; } = Array.Empty<string>();
}

public class DiagnosisHit
{
    public DiagnosisRule Rule { get; init; } = null!;
    public int Score { get; init; }
}

public static class DiagnosisRules
{
    public static readonly DiagnosisRule[] All =
    {
        new()
        {
            Name = "硬件虚拟化不可用",
            Cause = "模拟器需要 CPU 虚拟化（VT-x/AMD-V），当前系统上不可用或未被允许。",
            Fix =
                "1) BIOS/UEFI 中开启 VT-x / VT-d / SVM\n" +
                "2) Windows 关闭冲突项：Hyper-V、WSL2、内存完整性(核心隔离)、VMware\n" +
                "3) 临时绕过：给 emulator 加 -accel off（性能极差，仅用于验证）",
            Strong = new[]
            {
                "requires hardware acceleration", "haxm is not installed", "haxm is not enabled",
                "whpx is not enabled", "hypervisor is not enabled", "cannot enable hardware acceleration",
                "failed to initialize hax", "vt-x is not available", "acceleration is required"
            },
            Weak = new[] { "accel" }
        },
        new()
        {
            Name = "Vulkan 初始化失败",
            Cause = "模拟器的 Vulkan 后端不可用，常见于核显驱动过旧或 Vulkan 运行库缺失。",
            Fix =
                "1) 把 -gpu host 换成 -gpu auto\n" +
                "2) 仍然失败：改用 -gpu swiftshader_indirect（软件渲染）\n" +
                "3) 或去掉 -feature -Vulkan，走 GLES 后端",
            Strong = new[]
            {
                "vulkan-1.dll", "vk_error_incompatible_driver", "failed to initialize vulkan",
                "cannot initialize vulkan", "vulkan is not supported"
            },
            Weak = new[] { "vulkan" }
        },
        new()
        {
            Name = "OpenGL / GLES 上下文创建失败",
            Cause = "显卡驱动无法为模拟器创建 OpenGL 上下文。",
            Fix =
                "1) 更新显卡驱动（Intel Arc 建议用厂商最新驱动）\n" +
                "2) 改用 -gpu swiftshader_indirect",
            Strong = new[]
            {
                "failed to create gles context", "unable to create opengl context",
                "opengl es 3", "gles 2.0 is not supported"
            },
            Weak = new[] { "opengl", "gles" }
        },
        new()
        {
            Name = "AVD 不存在或已损坏",
            Cause = "AVD 名称拼写错误，或 AVD 目录被移动/删除导致配置损坏。",
            Fix =
                "1) 执行 emulator -list-avds 查看准确名称\n" +
                "2) 到 %USERPROFILE%\\.android\\avd 检查 AVD 目录\n" +
                "3) 损坏时在 Device Manager 中删除并重建",
            Strong = new[]
            {
                "unknown avd name", "could not find avd", "avd not found", "broken avd",
                "cannot find avd", "avd.ini"
            },
            Weak = new[] { "avd" }
        },
        new()
        {
            Name = "内存不足",
            Cause = "宿主可用内存不足，或 AVD 配置的 RAM 超过可用量。",
            Fix =
                "1) 关闭占用内存的程序\n" +
                "2) 调小 AVD 的 RAM（Device Manager → Edit → Show Advanced Settings）",
            Strong = new[]
            {
                "out of memory", "failed to allocate memory", "cannot allocate memory",
                "not enough memory"
            },
            Weak = Array.Empty<string>()
        },
        new()
        {
            Name = "模拟器内部崩溃",
            Cause = "模拟器进程异常终止（panic / 段错误），通常是驱动或 AVD 镜像问题。",
            Fix =
                "1) 查看日志末尾的调用栈\n" +
                "2) 尝试 -no-snapshot-load 冷启动\n" +
                "3) 仍崩溃：删除 AVD 的 snapshots 目录或重建 AVD",
            Strong = new[] { "panic:", "segmentation fault", "fatal error", "abort()" },
            Weak = Array.Empty<string>()
        },
        new()
        {
            Name = "adb / 端口冲突",
            Cause = "adb 服务异常或端口被占用。",
            Fix =
                "1) 执行 adb kill-server 后重试\n" +
                "2) 检查是否有其它模拟器/真机调试进程占用 5037",
            Strong = new[]
            {
                "cannot bind", "address already in use", "adb server didn't ack",
                "failed to start daemon", "adb server version"
            },
            Weak = new[] { "adb" }
        },
        new()
        {
            Name = "SDK 许可未接受",
            Cause = "缺少已接受的 SDK 许可，组件无法下载或启动。",
            Fix = "在 cmd 中执行：sdkmanager --licenses，然后全部输入 y",
            Strong = new[] { "has not been accepted", "license not accepted", "you have not accepted" },
            Weak = new[] { "license" }
        },
        new()
        {
            Name = "快照不兼容",
            Cause = "AVD 的快速启动快照与当前模拟器版本不匹配。",
            Fix =
                "1) 启动时加 -no-snapshot-load\n" +
                "2) 或删除 AVD 目录下的 snapshots 文件夹",
            Strong = new[] { "snapshots are not compatible", "invalid snapshot", "failed to load snapshot" },
            Weak = new[] { "snapshot" }
        },
        new()
        {
            Name = "模拟器组件缺失",
            Cause = "emulator 程序或引擎文件缺失，SDK 安装不完整。",
            Fix = "用 SDK Manager 重新安装 Android Emulator 组件",
            Strong = new[] { "missing emulator engine program", "cannot find emulator engine" },
            Weak = Array.Empty<string>()
        },
        new()
        {
            Name = "启动参数错误",
            Cause = "命令行参数不被当前模拟器版本支持。",
            Fix = "核对参数拼写；-feature -Vulkan 这类写法要求较新的 emulator",
            Strong = new[] { "invalid option", "unknown option", "unrecognized option", "unknown argument" },
            Weak = Array.Empty<string>()
        },
    };
}