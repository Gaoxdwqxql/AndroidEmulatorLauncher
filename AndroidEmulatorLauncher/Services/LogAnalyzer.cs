using AndroidEmulatorLauncher.Models;

namespace AndroidEmulatorLauncher.Services;

public static class LogAnalyzer
{
    public static List<DiagnosisHit> Analyze(string text)
    {
        var low = text.ToLowerInvariant();
        var hits = new List<DiagnosisHit>();
        foreach (var rule in DiagnosisRules.All)
        {
            int s = CountHits(low, rule.Strong);
            int w = CountHits(low, rule.Weak);
            int score = s * 3 + w;
            if ((s > 0 || w >= 2) && score > 0)
                hits.Add(new DiagnosisHit { Rule = rule, Score = score });
        }
        hits.Sort((a, b) => b.Score.CompareTo(a.Score));
        return hits;
    }

    public static bool HasBootMarker(string text)
    {
        var low = text.ToLowerInvariant();
        return low.Contains("boot completed") || low.Contains("boot_completed");
    }

    public static string ExitCodeText(int code) => (uint)code switch
    {
        0u => "成功",
        1u => "通用失败或异常退出",
        2u => "参数错误（命令行参数不被接受）",
        3u => "无法启动 AVD",
        0xC000013Au => "被 Ctrl+C / 任务管理器强制结束",
        _ => "未知，请结合日志判断",
    };

    private static int CountHits(string low, string[] keys)
    {
        int cnt = 0;
        foreach (var key in keys)
        {
            int pos = 0;
            while ((pos = low.IndexOf(key, pos, StringComparison.Ordinal)) >= 0)
            {
                ++cnt;
                pos += key.Length;
                if (cnt > 200) return cnt;
            }
        }
        return cnt;
    }
}