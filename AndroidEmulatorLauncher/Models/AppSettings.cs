namespace AndroidEmulatorLauncher.Models;

public class AppSettings
{
    public string Theme { get; set; } = "Dark";
    public string? LastAvd { get; set; }
    public bool ShowOutput { get; set; } = true;
    public bool RecordLog { get; set; } = true;
    public double WindowWidth { get; set; } = 960;
    public double WindowHeight { get; set; } = 700;
    public double WindowLeft { get; set; } = double.NaN;
    public double WindowTop { get; set; } = double.NaN;
    public bool Maximized { get; set; } = false;

    // ★ 新增
    public LaunchOptions LaunchOptions { get; set; } = new();
}