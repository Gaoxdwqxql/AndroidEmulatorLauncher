using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using AndroidEmulatorLauncher.Models;

namespace AndroidEmulatorLauncher;

public partial class LaunchOptionsDialog : Window
{
    private readonly string _avd;
    private readonly List<string> _gpuModes = new()
    {
        "auto", "host", "swiftshader_indirect", "angle_indirect", "guest"
    };

    private bool _suppress;
    public LaunchOptions Result { get; private set; }

    public LaunchOptionsDialog(LaunchOptions initial, string avd)
    {
        InitializeComponent();

        _avd = string.IsNullOrEmpty(avd) ? "<AVD>" : avd;
        Result = (initial ?? new LaunchOptions()).Clone();

        PresetCombo.ItemsSource = LaunchPresets.All;
        GpuCombo.ItemsSource = _gpuModes;
        SnapshotCombo.ItemsSource = new[]
        {
            "默认快照",
            "冷启动 (-no-snapshot-load)",
            "不保存快照 (-no-snapshot-save)"
        };

        PresetCombo.SelectionChanged += PresetCombo_SelectionChanged;
        GpuCombo.SelectionChanged += (_, _) => OnFormChanged();
        MemoryBox.TextChanged += (_, _) => OnFormChanged();
        CoresBox.TextChanged += (_, _) => OnFormChanged();
        SnapshotCombo.SelectionChanged += (_, _) => OnFormChanged();
        VulkanCheck.Click += (_, _) => OnFormChanged();
        WritableCheck.Click += (_, _) => OnFormChanged();
        BootAnimCheck.Click += (_, _) => OnFormChanged();
        VerboseCheck.Click += (_, _) => OnFormChanged();
        AudioCheck.Click += (_, _) => OnFormChanged();
        ProxyBox.TextChanged += (_, _) => OnFormChanged();
        DnsBox.TextChanged += (_, _) => OnFormChanged();
        ExtraBox.TextChanged += (_, _) => OnFormChanged();

        OkBtn.Click += OkBtn_Click;
        CancelBtn.Click += (_, _) =>
        {
            DialogResult = false;
            Close();
        };

        LoadFromOptions(Result);
        UpdatePreview();
    }

    private void LoadFromOptions(LaunchOptions o)
    {
        _suppress = true;
        try
        {
            if (!_gpuModes.Contains(o.GpuMode))
                _gpuModes.Add(o.GpuMode);

            GpuCombo.SelectedItem = o.GpuMode;
            MemoryBox.Text = o.MemoryMb?.ToString() ?? "";
            CoresBox.Text = o.Cores?.ToString() ?? "";
            SnapshotCombo.SelectedIndex = o.SnapshotMode switch
            {
                "cold" => 1,
                "nosave" => 2,
                _ => 0
            };

            VulkanCheck.IsChecked = o.DisableVulkan;
            WritableCheck.IsChecked = o.WritableSystem;
            BootAnimCheck.IsChecked = o.NoBootAnim;
            VerboseCheck.IsChecked = o.Verbose;
            AudioCheck.IsChecked = o.NoAudio;

            ProxyBox.Text = o.HttpProxy ?? "";
            DnsBox.Text = o.DnsServer ?? "";
            ExtraBox.Text = o.ExtraArgs ?? "";

            var preset = LaunchPresets.All.Contains(o.PresetName)
                ? o.PresetName
                : LaunchPresets.Custom;
            PresetCombo.SelectedItem = preset;
        }
        finally
        {
            _suppress = false;
        }
    }

    private void PresetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppress) return;

        var name = PresetCombo.SelectedItem as string;
        if (string.IsNullOrEmpty(name)) return;

        if (name == LaunchPresets.Custom)
        {
            // 选“自定义”不覆盖当前表单
            UpdatePreview();
            return;
        }

        ApplyPresetToForm(name);
        UpdatePreview();
    }

    private void ApplyPresetToForm(string name)
    {
        var p = LaunchPresets.Create(name);

        _suppress = true;
        try
        {
            if (!_gpuModes.Contains(p.GpuMode)) _gpuModes.Add(p.GpuMode);
            GpuCombo.SelectedItem = p.GpuMode;
            MemoryBox.Text = p.MemoryMb?.ToString() ?? "";
            CoresBox.Text = p.Cores?.ToString() ?? "";
            SnapshotCombo.SelectedIndex = p.SnapshotMode switch
            {
                "cold" => 1,
                "nosave" => 2,
                _ => 0
            };

            VulkanCheck.IsChecked = p.DisableVulkan;
            WritableCheck.IsChecked = p.WritableSystem;
            BootAnimCheck.IsChecked = p.NoBootAnim;
            VerboseCheck.IsChecked = p.Verbose;
            AudioCheck.IsChecked = p.NoAudio;

            ProxyBox.Text = "";
            DnsBox.Text = "";
            ExtraBox.Text = "";
        }
        finally
        {
            _suppress = false;
        }
    }

    private void OnFormChanged()
    {
        if (_suppress) return;

        // 表单任何改动都切到“自定义”
        if ((PresetCombo.SelectedItem as string) != LaunchPresets.Custom)
        {
            _suppress = true;
            PresetCombo.SelectedItem = LaunchPresets.Custom;
            _suppress = false;
        }

        UpdatePreview();
    }

    private LaunchOptions ReadFromControls()
    {
        return new LaunchOptions
        {
            PresetName = PresetCombo.SelectedItem as string ?? LaunchPresets.Custom,
            GpuMode = GpuCombo.SelectedItem as string ?? "auto",
            DisableVulkan = VulkanCheck.IsChecked == true,
            MemoryMb = int.TryParse(MemoryBox.Text.Trim(), out var mem) && mem > 0 ? mem : null,
            Cores = int.TryParse(CoresBox.Text.Trim(), out var cores) && cores > 0 ? cores : null,
            SnapshotMode = SnapshotCombo.SelectedIndex switch
            {
                1 => "cold",
                2 => "nosave",
                _ => "default"
            },
            WritableSystem = WritableCheck.IsChecked == true,
            NoBootAnim = BootAnimCheck.IsChecked == true,
            Verbose = VerboseCheck.IsChecked == true,
            NoAudio = AudioCheck.IsChecked == true,
            HttpProxy = ProxyBox.Text.Trim(),
            DnsServer = DnsBox.Text.Trim(),
            ExtraArgs = ExtraBox.Text
                .Replace("\r", " ")
                .Replace("\n", " ")
                .Trim(),
        };
    }

    private void UpdatePreview()
    {
        var o = ReadFromControls();
        PreviewBox.Text = o.BuildArguments(_avd);
    }

    private void OkBtn_Click(object sender, RoutedEventArgs e)
    {
        Result = ReadFromControls();
        DialogResult = true;
        Close();
    }
}