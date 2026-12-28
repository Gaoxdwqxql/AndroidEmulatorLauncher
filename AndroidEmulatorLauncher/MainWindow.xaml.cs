using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using AndroidEmulatorLauncher.Models;
using AndroidEmulatorLauncher.Services;
using Path = System.IO.Path;

namespace AndroidEmulatorLauncher;

public partial class MainWindow : Window
{
    // 与原 C++ 一致：运行超过 15 秒即认为"已经跑起来过"
    private const ulong BootedSeconds = 15;

    // 输出区最多保留的 Paragraph 数
    private const int MaxLogBlocks = 3000;

    // 每次 flush 最多追加的行数（避免大爆发卡 UI）
    private const int MaxLinesPerFlush = 200;

    private readonly EmulatorRunner _runner = new();
    private readonly StringBuilder _outputBuffer = new();
    private readonly object _outputLock = new();
    private readonly DispatcherTimer _flushTimer;
    private readonly DispatcherTimer _progressTimer;
    private readonly AppSettings _settings;

    private string? _emulatorPath;
    private string? _currentLogPath;
    private string _currentAvd = "";
    private bool _userStopped;
    private int _toastSeq;
    private int _maxLineChars;

    // P1：启动进度追踪
    private string _progressStage = "";
    private DateTime _progressStart;
    private string? _currentSerial;

    // P2：启动参数
    private LaunchOptions _launchOptions = new();

    // APK / 文件传输互斥
    private bool _adbTransferring;

    // 日志高亮规则：顺序即优先级，先匹配先赢
    private static readonly (string[] Keys, string BrushKey)[] LogHighlightRules =
    {
        (new[] { "error", "fatal", "panic", "failed", "cannot", "unable",
                 "exception", "traceback", "segfault", "segmentation" }, "Danger"),
        (new[] { "warning", "warn:", "deprecated" }, "Warning"),
        (new[] { "success", "boot completed", "boot_completed", " ok ", "done" }, "Success"),
        (new[] { "info", "note:", "hint:" }, "Accent"),
    };

    public MainWindow()
    {
        InitializeComponent();

        // 动态宽度：窗口变化时重算 FlowDocument 的 PageWidth / ColumnWidth
        OutputBox.SizeChanged += (_, _) => UpdateDocumentWidth();

        // 支持拖放 APK / 文件
        AllowDrop = true;
        DragOver += OnDragOver;
        Drop += OnDrop;

        _settings = SettingsService.Load();

        _runner.OutputReceived += OnRunnerOutput;
        _runner.Exited += OnRunnerExited;

        _flushTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _flushTimer.Tick += (_, _) => FlushOutput();
        _flushTimer.Start();

        // P1：启动进度计时器（每秒刷新 "启动中… (N 秒)"）
        _progressTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _progressTimer.Tick += (_, _) =>
        {
            if (string.IsNullOrEmpty(_progressStage)) return;
            var sec = (int)(DateTime.UtcNow - _progressStart).TotalSeconds;
            StatusText.Text = $"{_progressStage}… ({sec} 秒)";
        };

        StartBtn.Click += StartBtn_Click;
        StopBtn.Click += StopBtn_Click;
        RefreshBtn.Click += async (_, _) => await RefreshAvdsAsync();
        OptionsBtn.Click += OptionsBtn_Click;
        AvdCombo.SelectionChanged += (_, _) => UpdateOptionsSummary();

        PreviewKeyDown += OnPreviewKeyDown;
        Closing += OnClosing;

        ThemeService.ThemeChanged += UpdateThemeIcon;

        Loaded += async (_, _) =>
        {
            UpdateThemeIcon();
            RestoreWindowState();
            UpdateDocumentWidth();
            InjectTransferButtons();   // 动态注入 安装 APK / 传输文件 按钮
            await InitAsync();
        };
    }

    // ================================================================ 动态按钮 / 拖放
    private void InjectTransferButtons()
    {
        if (StartBtn.Parent is not Panel panel) return;
        if (panel.Children.OfType<Button>().Any(b => Equals(b.Tag, "adb-injected"))) return;

        var ghostStyle = TryFindResource("GhostButton") as Style;

        var apkBtn = new Button
        {
            Content = "安装 APK",
            Style = ghostStyle,
            Height = 40,
            Margin = new Thickness(8, 0, 0, 0),
            Tag = "adb-injected",
            ToolTip = "安装 APK 到当前模拟器（也可直接拖入 .apk 文件）",
            Cursor = Cursors.Hand,
        };
        apkBtn.Click += InstallApk_Click;
        panel.Children.Add(apkBtn);

        var pushBtn = new Button
        {
            Content = "传输文件",
            Style = ghostStyle,
            Height = 40,
            Margin = new Thickness(8, 0, 0, 0),
            Tag = "adb-injected",
            ToolTip = "传输文件到 /sdcard/Download/（也可直接拖入文件）",
            Cursor = Cursors.Hand,
        };
        pushBtn.Click += PushFile_Click;
        panel.Children.Add(pushBtn);
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        e.Handled = true;

        foreach (var file in files)
        {
            if (Directory.Exists(file)) continue;

            if (file.EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
                await InstallApkAsync(file);
            else
                await PushFileAsync(file);
        }
    }

    // ================================================================ APK 安装 / 文件传输
    private async void InstallApk_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "选择要安装的 APK",
            Filter = "Android 安装包 (*.apk)|*.apk|所有文件 (*.*)|*.*",
            CheckFileExists = true,
        };
        if (dlg.ShowDialog(this) != true) return;
        await InstallApkAsync(dlg.FileName);
    }

    private async void PushFile_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "选择要传输的文件",
            Filter = "所有文件 (*.*)|*.*",
            CheckFileExists = true,
        };
        if (dlg.ShowDialog(this) != true) return;
        await PushFileAsync(dlg.FileName);
    }

    private async Task InstallApkAsync(string apkPath)
    {
        if (_adbTransferring)
        {
            _ = ShowToastAsync("已有传输任务在进行中");
            return;
        }

        if (AdbService.FindAdb() == null)
        {
            _ = ShowToastAsync("未找到 adb.exe，无法安装 APK");
            return;
        }

        _adbTransferring = true;
        try
        {
            var serial = await ResolveTargetSerialAsync();
            if (serial == null)
            {
                _ = ShowToastAsync("没有在线设备，请先启动模拟器");
                return;
            }

            var fileName = Path.GetFileName(apkPath);
            var prevStage = _progressStage;
            var prevStart = _progressStart;

            Dispatcher.Invoke(() =>
            {
                AppendAdbLog($"开始安装: {fileName}");
                AppendAdbLog($"目标设备: {serial}");
                SetStatus($"安装 APK: {fileName}", StatusKind.Busy);
            });

            bool success = false;
            var args = $"-s {serial} install -r \"{apkPath}\"";
            int code = await AdbService.RunAdbAsync(args, line =>
            {
                var l = line.Trim();
                if (l.Contains("Success", StringComparison.OrdinalIgnoreCase))
                    success = true;
                if (l.Length > 0)
                    Dispatcher.BeginInvoke(() => AppendAdbLog(l));
            });

            Dispatcher.Invoke(() =>
            {
                if (code == 0 && success)
                {
                    AppendAdbLog($"安装成功: {fileName}");
                    _ = ShowToastAsync($"APK 安装成功：{fileName}");
                }
                else
                {
                    AppendAdbLog($"安装失败: {fileName}（退出码 {code}）");
                    _ = ShowToastAsync($"APK 安装失败：{fileName}");
                }
                RestoreStatusAfterAdb(prevStage, prevStart);
            });
        }
        catch (Exception ex)
        {
            _ = ShowToastAsync($"安装异常: {ex.Message}");
        }
        finally
        {
            _adbTransferring = false;
        }
    }

    private async Task PushFileAsync(string localPath)
    {
        if (_adbTransferring)
        {
            _ = ShowToastAsync("已有传输任务在进行中");
            return;
        }

        if (AdbService.FindAdb() == null)
        {
            _ = ShowToastAsync("未找到 adb.exe，无法传输文件");
            return;
        }

        _adbTransferring = true;
        try
        {
            var serial = await ResolveTargetSerialAsync();
            if (serial == null)
            {
                _ = ShowToastAsync("没有在线设备，请先启动模拟器");
                return;
            }

            var fileName = Path.GetFileName(localPath);
            var prevStage = _progressStage;
            var prevStart = _progressStart;

            Dispatcher.Invoke(() =>
            {
                AppendAdbLog($"开始传输: {fileName}  ->  /sdcard/Download/");
                AppendAdbLog($"目标设备: {serial}");
                SetStatus($"传输文件: {fileName}", StatusKind.Busy);
            });

            var args = $"-s {serial} push \"{localPath}\" \"/sdcard/Download/\"";
            int code = await AdbService.RunAdbAsync(args, line =>
            {
                var l = line.Trim();
                if (l.Length > 0)
                    Dispatcher.BeginInvoke(() => AppendAdbLog(l));
            });

            Dispatcher.Invoke(() =>
            {
                if (code == 0)
                {
                    AppendAdbLog($"传输完成: {fileName}");
                    _ = ShowToastAsync($"已传输到 /sdcard/Download/{fileName}");
                }
                else
                {
                    AppendAdbLog($"传输失败: {fileName}（退出码 {code}）");
                    _ = ShowToastAsync($"文件传输失败：{fileName}");
                }
                RestoreStatusAfterAdb(prevStage, prevStart);
            });
        }
        catch (Exception ex)
        {
            _ = ShowToastAsync($"传输异常: {ex.Message}");
        }
        finally
        {
            _adbTransferring = false;
        }
    }

    private async Task<string?> ResolveTargetSerialAsync()
    {
        return await Task.Run(() =>
        {
            var devices = AdbService.ListDevices()
                .Where(d => d.State == "device")
                .ToList();

            if (devices.Count == 0) return null;

            // 1) 优先用启动时记录的 serial
            if (!string.IsNullOrEmpty(_currentSerial))
            {
                var cur = devices.FirstOrDefault(d => d.Serial == _currentSerial);
                if (cur != null) return cur.Serial;
            }

            // 2) 按当前选中的 AVD 名匹配
            var currentAvd = _currentAvd;
            if (!string.IsNullOrEmpty(currentAvd))
            {
                foreach (var d in devices)
                {
                    var name = AdbService.GetAvdName(d.Serial);
                    if (string.Equals(name, currentAvd, StringComparison.OrdinalIgnoreCase))
                        return d.Serial;
                }
            }

            // 3) 只有一个在线设备时直接用
            return devices.Count == 1 ? devices[0].Serial : null;
        });
    }

    private void RestoreStatusAfterAdb(string prevStage, DateTime prevStart)
    {
        if (!string.IsNullOrEmpty(_progressStage))
        {
            // 启动还在进行：进度计时器会继续刷新
            return;
        }

        if (_runner.IsRunning && !_userStopped)
        {
            SetStatus($"{_currentAvd} 运行中", StatusKind.Running);
        }
        else
        {
            SetStatus("就绪", StatusKind.Idle);
        }
    }

    private void AppendAdbLog(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;

        var doc = OutputBox.Document;
        AppendLogLine(doc, $"[ADB] {line}");

        while (doc.Blocks.Count > MaxLogBlocks && doc.Blocks.FirstBlock != null)
            doc.Blocks.Remove(doc.Blocks.FirstBlock);

        OutputBox.ScrollToEnd();
    }

    // ================================================================ 快捷键
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var mod = Keyboard.Modifiers;

        if (e.Key == Key.Enter && mod == ModifierKeys.Control)
        {
            if (StartBtn.IsEnabled) { StartBtn_Click(sender, e); e.Handled = true; }
        }
        else if (e.Key == Key.Escape)
        {
            if (StopBtn.IsEnabled) { StopBtn_Click(sender, e); e.Handled = true; }
        }
        else if (e.Key == Key.R && mod == ModifierKeys.Control)
        {
            if (RefreshBtn.IsEnabled)
            {
                RefreshBtn.RaiseEvent(new RoutedEventArgs(
                    System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                e.Handled = true;
            }
        }
        else if (e.Key == Key.L && mod == ModifierKeys.Control)
        {
            ClearOutput_Click(sender, e);
            e.Handled = true;
        }
        else if (e.Key == Key.T && mod == ModifierKeys.Control)
        {
            ThemeBtn_Click(sender, e);
            e.Handled = true;
        }
    }

    // ================================================================ 主题
    private void ThemeBtn_Click(object sender, RoutedEventArgs e)
    {
        ThemeService.Toggle();
        _settings.Theme = ThemeService.IsDark ? "Dark" : "Light";
        _ = ShowToastAsync($"已切换到{(ThemeService.IsDark ? "暗色" : "亮色")}主题");
    }

    private void UpdateThemeIcon()
    {
        var key = ThemeService.IsDark ? "IconMoon" : "IconSun";
        ThemeIcon.Data = (Geometry)FindResource(key);
        ThemeBtn.ToolTip = $"切换到{(ThemeService.IsDark ? "亮色" : "暗色")}主题 (Ctrl+T)";
    }

    // ================================================================ 状态
    private enum StatusKind { Idle, Busy, Running, Success, Error }

    private void SetStatus(string text, StatusKind kind = StatusKind.Idle)
    {
        StatusText.Text = text;

        var colorKey = kind switch
        {
            StatusKind.Success => "Success",
            StatusKind.Running => "Success",
            StatusKind.Error => "Danger",
            StatusKind.Busy => "Accent",
            _ => "Text2",
        };
        var textKey = kind switch
        {
            StatusKind.Success => "Success",
            StatusKind.Running => "Success",
            StatusKind.Error => "Danger",
            StatusKind.Busy => "Text0",
            _ => "Text1",
        };

        StatusText.SetResourceReference(TextElement.ForegroundProperty, textKey);

        if (kind == StatusKind.Busy)
        {
            StatusDot.Visibility = Visibility.Collapsed;

            StatusSpinner.Visibility = Visibility.Visible;
            if (StatusSpinner.RenderTransform is RotateTransform rt)
            {
                var anim = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.9))
                {
                    RepeatBehavior = RepeatBehavior.Forever,
                };
                rt.BeginAnimation(RotateTransform.AngleProperty, anim);
            }
        }
        else
        {
            StatusSpinner.Visibility = Visibility.Collapsed;
            if (StatusSpinner.RenderTransform is RotateTransform rt)
            {
                rt.BeginAnimation(RotateTransform.AngleProperty, null);
                rt.Angle = 0;
            }

            StatusDot.Visibility = Visibility.Visible;
            StatusDot.SetResourceReference(
                System.Windows.Shapes.Shape.FillProperty, colorKey);
        }
    }

    // ================================================================ P1：启动进度辅助
    private void BeginLaunchProgress()
    {
        _progressStart = DateTime.UtcNow;
        _progressStage = "";
        _progressTimer.Start();
    }

    private void SetProgressStage(string stage)
    {
        _progressStage = stage;
        SetStatus($"{stage}…", StatusKind.Busy);
    }

    private void EndLaunchProgress()
    {
        _progressStage = "";
        _progressTimer.Stop();
    }

    // ================================================================ Toast
    private async Task ShowToastAsync(string message, int durationMs = 1800)
    {
        var seq = ++_toastSeq;
        ToastText.Text = message;
        Toast.Visibility = Visibility.Visible;
        Toast.BeginAnimation(OpacityProperty,
            new DoubleAnimation(1, TimeSpan.FromMilliseconds(150)));

        await Task.Delay(durationMs);
        if (seq != _toastSeq) return;

        var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(300));
        fade.Completed += (_, _) =>
        {
            if (seq == _toastSeq) Toast.Visibility = Visibility.Collapsed;
        };
        Toast.BeginAnimation(OpacityProperty, fade);
    }

    // ================================================================ 环境 chip
    private void ApplyEnvChip(System.Windows.Shapes.Path icon,
                              TextBlock text,
                              string shortLabel, bool ok, bool warning = false,
                              string? tooltip = null)
    {
        text.Text = shortLabel;

        var iconKey = ok ? "IconCheck" : (warning ? "IconWarning" : "IconClose");
        icon.Data = (Geometry)FindResource(iconKey);

        var colorKey = ok ? "Success" : (warning ? "Warning" : "Danger");
        icon.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, colorKey);

        if (!string.IsNullOrEmpty(tooltip))
        {
            text.ToolTip = tooltip;
            ToolTipService.SetToolTip(icon, tooltip);
        }
    }

    // ================================================================ 初始化
    private async Task InitAsync()
    {
        _launchOptions = _settings.LaunchOptions ?? new LaunchOptions();
        UpdateOptionsSummary();

        ShowOutputCheck.IsChecked = _settings.ShowOutput;
        RecordLogCheck.IsChecked = _settings.RecordLog;

        _emulatorPath = EmulatorLocator.FindEmulator();
        if (_emulatorPath == null)
        {
            AvdCombo.Items.Add("(未找到 emulator.exe)");
            AvdCombo.IsEnabled = false;
            StartBtn.IsEnabled = false;
            SetStatus("未找到 emulator.exe", StatusKind.Error);
            return;
        }

        var env = await Task.Run(EnvironmentProbe.Probe);

        ApplyEnvChip(VtxIcon, VtxText, "VT-x",
            ok: env.Vtx.Contains("已启用"),
            tooltip: $"固件虚拟化: {env.Vtx}");

        ApplyEnvChip(VulkanIcon, VulkanText, "Vulkan",
            ok: env.Vulkan.Contains("已找到"),
            warning: !env.Vulkan.Contains("已找到"),
            tooltip: $"Vulkan: {env.Vulkan}");

        ApplyEnvChip(AdbIcon, AdbText, "adb",
            ok: !env.Adb.Contains("未找到"),
            tooltip: $"adb: {env.Adb}");

        await RefreshAvdsAsync();
    }

    private async Task RefreshAvdsAsync()
    {
        if (_emulatorPath == null) return;
        SetStatus("读取 AVD 列表...", StatusKind.Busy);

        var avds = await Task.Run(() => EmulatorLocator.ListAvds(_emulatorPath));

        AvdCombo.Items.Clear();
        foreach (var a in avds) AvdCombo.Items.Add(a);

        if (AvdCombo.Items.Count > 0)
        {
            var idx = -1;
            if (!string.IsNullOrEmpty(_settings.LastAvd))
            {
                for (int i = 0; i < avds.Count; i++)
                    if (avds[i] == _settings.LastAvd) { idx = i; break; }
            }
            AvdCombo.SelectedIndex = idx >= 0 ? idx : 0;
        }

        UpdateOptionsSummary();
        SetStatus($"共 {avds.Count} 个 AVD", StatusKind.Idle);
    }

    // ================================================================ P2：启动参数
    private void OptionsBtn_Click(object sender, RoutedEventArgs e)
    {
        var avd = AvdCombo.SelectedItem as string ?? "";
        var dlg = new LaunchOptionsDialog(_launchOptions, avd) { Owner = this };

        if (dlg.ShowDialog() == true)
        {
            _launchOptions = dlg.Result;
            _settings.LaunchOptions = _launchOptions;
            UpdateOptionsSummary();
            _ = ShowToastAsync("启动参数已更新");
        }
    }

    private void UpdateOptionsSummary()
    {
        if (OptionsSummaryText == null) return;

        var avd = AvdCombo.SelectedItem as string ?? "AVD";
        var args = _launchOptions.BuildArguments(avd);

        OptionsSummaryText.Text = _launchOptions.Summary();
        OptionsSummaryText.ToolTip = args;
        ToolTipService.SetToolTip(OptionsBtn, args);
    }

    // ================================================================ 启动 / 停止
    private async void StartBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_emulatorPath == null) return;

        if (AvdCombo.SelectedItem is not string avd || string.IsNullOrEmpty(avd))
        {
            MessageBox.Show(this, "请先选择一个 AVD", "提示",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        StartBtn.IsEnabled = false;
        StopBtn.IsEnabled = true;
        _userStopped = false;
        _currentSerial = null;
        _currentAvd = avd;
        _settings.LastAvd = avd;
        _settings.ShowOutput = ShowOutputCheck.IsChecked == true;
        _settings.RecordLog = RecordLogCheck.IsChecked == true;

        ClearOutput();
        DiagnosisPanel.Visibility = Visibility.Collapsed;

        BeginLaunchProgress();

        // P1：精准清理 —— 只杀目标 AVD 的旧进程
        SetProgressStage("清理旧进程");
        var killed = await Task.Run(() => ProcessManager.KillByAvd(avd));
        if (killed > 0)
            AppendNotice($"[系统] 已清理 {killed} 个属于 {avd} 的旧进程");

        // P1：启动 adb server 并记录当前设备快照
        SetProgressStage("准备 ADB");
        await Task.Run(() => AdbService.StartServer());
        var beforeSerials = await Task.Run(() =>
            AdbService.ListDevices().Select(d => d.Serial).ToHashSet());

        _currentLogPath = null;
        if (RecordLogCheck.IsChecked == true)
        {
            var dir = LogManager.GetLogDir();
            try { Directory.CreateDirectory(dir); } catch { }
            _currentLogPath = Path.Combine(dir, $"{avd}_{DateTime.Now:yyyyMMdd_HHmmss}.log");
        }

        SetProgressStage("启动 emulator");

        var launchArgs = _launchOptions.BuildArguments(avd);
        AppendNotice($"[系统] 启动参数: {launchArgs}");

        bool ok = _runner.Start(
            _emulatorPath, launchArgs, _currentLogPath,
            showOutput: ShowOutputCheck.IsChecked == true);

        if (!ok)
        {
            EndLaunchProgress();
            SetStatus("无法启动模拟器进程", StatusKind.Error);
            StartBtn.IsEnabled = true;
            StopBtn.IsEnabled = false;
            _ = ShowToastAsync("启动失败：无法创建进程");
            return;
        }

        _ = Task.Run(() => WaitForBootAsync(avd, beforeSerials));
    }

    private void StopBtn_Click(object sender, RoutedEventArgs e)
    {
        _userStopped = true;
        _currentSerial = null;
        EndLaunchProgress();
        SetStatus("正在停止...", StatusKind.Busy);
        _runner.Stop();
    }

    // ================================================================ P1：Boot 探测
    private async Task WaitForBootAsync(string avd, HashSet<string> beforeSerials)
    {
        if (AdbService.FindAdb() == null) return;

        // ---- 阶段 1：等待新设备出现在 adb devices ----
        string? serial = null;
        var deadline = DateTime.UtcNow.AddSeconds(90);

        while (DateTime.UtcNow < deadline && _runner.IsRunning && !_userStopped)
        {
            var devices = AdbService.ListDevices();
            foreach (var d in devices)
            {
                if (beforeSerials.Contains(d.Serial)) continue;

                var name = AdbService.GetAvdName(d.Serial);
                if (string.IsNullOrEmpty(name) ||
                    string.Equals(name, avd, StringComparison.OrdinalIgnoreCase))
                {
                    serial = d.Serial;
                    _currentSerial = serial;
                    break;
                }
            }
            if (serial != null) break;
            await Task.Delay(700);
        }

        if (serial == null || !_runner.IsRunning || _userStopped) return;

        Dispatcher.BeginInvoke(() =>
        {
            if (_currentAvd != avd || !_runner.IsRunning || _userStopped) return;
            SetProgressStage($"Android 启动中 ({serial})");
        });

        // ---- 阶段 2：等待 sys.boot_completed = 1 ----
        deadline = DateTime.UtcNow.AddSeconds(180);
        while (DateTime.UtcNow < deadline && _runner.IsRunning && !_userStopped)
        {
            var boot = AdbService.GetBootCompleted(serial);
            if (boot == "1") break;
            await Task.Delay(1000);
        }

        if (!_runner.IsRunning || _userStopped) return;

        // ---- 阶段 3：完成 ----
        Dispatcher.BeginInvoke(() => CompleteBoot(avd));
    }

    private void CompleteBoot(string avd)
    {
        if (_currentAvd != avd || !_runner.IsRunning || _userStopped)
        {
            EndLaunchProgress();
            return;
        }

        var elapsed = (int)(DateTime.UtcNow - _progressStart).TotalSeconds;
        EndLaunchProgress();
        SetStatus($"{avd} 运行中（启动 {elapsed} 秒）", StatusKind.Running);
        _ = ShowToastAsync($"{avd} 已启动（{elapsed} 秒）");
    }

    // ================================================================ 输出区工具
    private void CopyOutput_Click(object sender, RoutedEventArgs e)
    {
        if (OutputBox.Document.Blocks.Count == 0)
        {
            _ = ShowToastAsync("没有可复制的内容");
            return;
        }
        try
        {
            var range = new TextRange(
                OutputBox.Document.ContentStart,
                OutputBox.Document.ContentEnd);
            var text = range.Text;
            if (string.IsNullOrEmpty(text))
            {
                _ = ShowToastAsync("没有可复制的内容");
                return;
            }
            Clipboard.SetText(text);
            _ = ShowToastAsync("已复制到剪贴板");
        }
        catch
        {
            _ = ShowToastAsync("复制失败");
        }
    }

    private void ClearOutput_Click(object sender, RoutedEventArgs e)
    {
        ClearOutput();
        _ = ShowToastAsync("已清空输出");
    }

    private void OpenLogDir_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dir = LogManager.GetLogDir();
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo
            {
                FileName = dir,
                UseShellExecute = true,
            });
        }
        catch
        {
            _ = ShowToastAsync("无法打开日志目录");
        }
    }

    // ================================================================ 输出渲染
    private void OnRunnerOutput(string line)
    {
        lock (_outputLock) _outputBuffer.Append(line).Append('\n');
    }

    private void FlushOutput()
    {
        if (ShowOutputCheck.IsChecked != true) return;

        string chunk;
        lock (_outputLock)
        {
            if (_outputBuffer.Length == 0) return;
            chunk = _outputBuffer.ToString();
            _outputBuffer.Clear();
        }

        var sv = FindScrollViewer(OutputBox);
        bool atBottom = sv == null ||
                        sv.VerticalOffset + sv.ViewportHeight >= sv.ExtentHeight - 10;

        AppendChunkToOutput(chunk);

        if (atBottom) OutputBox.ScrollToEnd();
    }

    private void AppendChunkToOutput(string chunk)
    {
        var doc = OutputBox.Document;
        var lines = chunk.Split('\n');

        int added = 0;
        bool widthChanged = false;

        foreach (var raw in lines)
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0) continue;

            if (line.Length > _maxLineChars)
            {
                _maxLineChars = line.Length;
                widthChanged = true;
            }

            AppendLogLine(doc, line);

            if (++added >= MaxLinesPerFlush) break;
        }

        while (doc.Blocks.Count > MaxLogBlocks && doc.Blocks.FirstBlock != null)
        {
            doc.Blocks.Remove(doc.Blocks.FirstBlock);
        }

        if (widthChanged) UpdateDocumentWidth();
    }

    private void AppendLogLine(FlowDocument doc, string line)
    {
        var para = new Paragraph();
        var run = new Run(line);

        var low = line.ToLowerInvariant();
        string? matchedBrush = null;

        foreach (var (keys, brushKey) in LogHighlightRules)
        {
            foreach (var k in keys)
            {
                if (low.Contains(k, StringComparison.Ordinal))
                {
                    matchedBrush = brushKey;
                    break;
                }
            }
            if (matchedBrush != null) break;
        }

        run.SetResourceReference(TextElement.ForegroundProperty,
            matchedBrush ?? "TerminalFg");

        para.Inlines.Add(run);
        doc.Blocks.Add(para);
    }

    private void UpdateDocumentWidth()
    {
        var sv = FindScrollViewer(OutputBox);
        double viewport = sv != null && sv.ViewportWidth > 0 ? sv.ViewportWidth : 800;

        double contentWidth = _maxLineChars * 7.4 + 28;
        double pageWidth = Math.Max(viewport, contentWidth);

        OutputBox.Document.PageWidth = pageWidth;
        OutputBox.Document.ColumnWidth = pageWidth;
    }

    private void ClearOutput()
    {
        OutputBox.Document.Blocks.Clear();
        _maxLineChars = 0;
        lock (_outputLock) _outputBuffer.Clear();
        UpdateDocumentWidth();
    }

    private void AppendNotice(string text)
    {
        var doc = OutputBox.Document;
        var para = new Paragraph();
        var run = new Run(text);
        run.SetResourceReference(TextElement.ForegroundProperty, "Success");
        run.FontWeight = FontWeights.SemiBold;
        para.Inlines.Add(run);
        doc.Blocks.Add(para);
        OutputBox.ScrollToEnd();
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject root)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ScrollViewer sv) return sv;
            var found = FindScrollViewer(child);
            if (found != null) return found;
        }
        return null;
    }

    // ================================================================ 进程退出
    private void OnRunnerExited(int exitCode, TimeSpan elapsed)
    {
        Dispatcher.BeginInvoke(() => HandleExited(exitCode, elapsed));
    }

    private void HandleExited(int exitCode, TimeSpan elapsed)
    {
        EndLaunchProgress();
        _currentSerial = null;
        StartBtn.IsEnabled = true;
        StopBtn.IsEnabled = false;
        FlushOutput();

        var elapsedSec = (ulong)elapsed.TotalSeconds;

        if (_userStopped)
        {
            SetStatus($"已停止（运行 {elapsedSec} 秒）");
            _ = ShowToastAsync("模拟器已停止");
            CleanupLogs();
            return;
        }

        if (exitCode == 0)
        {
            SetStatus($"模拟器已正常退出（运行 {elapsedSec} 秒）", StatusKind.Success);
            CleanupLogs();
            return;
        }

        string captured = _runner.GetCapturedOutput();
        bool booted = LogAnalyzer.HasBootMarker(captured) || elapsedSec >= BootedSeconds;

        if (booted)
        {
            SetStatus($"已退出（{elapsedSec} 秒，退出码 {exitCode}）");
            AppendNotice(
                $"[提示] 模拟器已退出，运行 {elapsedSec} 秒，退出码 {exitCode}" +
                $"（{LogAnalyzer.ExitCodeText(exitCode)}）。");
            AppendNotice("       判定为「运行结束」而不是启动失败：启动失败通常在数秒内退出。");
            CleanupLogs();
            return;
        }

        SetStatus($"启动失败（退出码 {exitCode}，运行 {elapsedSec} 秒）", StatusKind.Error);
        _ = ShowToastAsync($"启动失败：退出码 {exitCode}");

        string analysisText = captured;
        if (!string.IsNullOrEmpty(_currentLogPath) && File.Exists(_currentLogPath))
        {
            try { analysisText = File.ReadAllText(_currentLogPath); } catch { }
        }

        ShowDiagnosis(exitCode, elapsedSec, analysisText);
        CleanupLogs();
    }

    private void ShowDiagnosis(int exitCode, ulong elapsedSec, string text)
    {
        var hits = LogAnalyzer.Analyze(text);
        var sb = new StringBuilder();

        sb.AppendLine($"退出码: {exitCode}  ->  {LogAnalyzer.ExitCodeText(exitCode)}");
        sb.AppendLine($"运行时长: {elapsedSec} 秒");
        sb.AppendLine();

        if (hits.Count == 0)
        {
            sb.AppendLine("未匹配到已知错误类型");
            sb.AppendLine("建议：加 -verbose 参数重跑，日志会更详细。");
        }
        else
        {
            int n = 0;
            foreach (var h in hits)
            {
                if (++n > 3) break;
                sb.AppendLine($"【{h.Rule.Name}】（相关度 {h.Score}）");
                sb.AppendLine($"  原因: {h.Rule.Cause}");
                sb.AppendLine($"  处理: {h.Rule.Fix}");
                sb.AppendLine();
            }
            if (hits.Count > 3)
                sb.AppendLine($"（另有 {hits.Count - 3} 类线索未展开）");
        }

        DiagnosisText.Text = sb.ToString();
        DiagnosisPanel.Visibility = Visibility.Visible;
    }

    private void CleanupLogs()
    {
        if (RecordLogCheck.IsChecked == true)
            LogManager.CleanupOldLogs(LogManager.GetLogDir(), LogManager.KeepLogs);
    }

    // ================================================================ 窗口状态记忆
    private void RestoreWindowState()
    {
        if (_settings.Maximized)
        {
            WindowState = WindowState.Maximized;
        }
        else
        {
            Width = Math.Max(MinWidth, _settings.WindowWidth);
            Height = Math.Max(MinHeight, _settings.WindowHeight);

            if (!double.IsNaN(_settings.WindowLeft) && !double.IsNaN(_settings.WindowTop))
            {
                var wa = SystemParameters.WorkArea;
                var left = Math.Clamp(_settings.WindowLeft, wa.Left, wa.Right - Width);
                var top = Math.Clamp(_settings.WindowTop, wa.Top, wa.Bottom - Height);
                Left = left;
                Top = top;
                WindowStartupLocation = WindowStartupLocation.Manual;
            }
        }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        _settings.Maximized = WindowState == WindowState.Maximized;
        if (WindowState == WindowState.Normal)
        {
            _settings.WindowWidth = Width;
            _settings.WindowHeight = Height;
            _settings.WindowLeft = Left;
            _settings.WindowTop = Top;
        }
        _settings.Theme = ThemeService.IsDark ? "Dark" : "Light";
        _settings.ShowOutput = ShowOutputCheck.IsChecked == true;
        _settings.RecordLog = RecordLogCheck.IsChecked == true;
        _settings.LaunchOptions = _launchOptions;

        SettingsService.Save(_settings);

        ThemeService.ThemeChanged -= UpdateThemeIcon;

        EndLaunchProgress();

        if (_runner.IsRunning) _runner.Stop();
    }
}