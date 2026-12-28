using System.Diagnostics;
using System.IO;
using System.Text;

namespace AndroidEmulatorLauncher.Services;

public class EmulatorRunner
{
    public event Action<string>? OutputReceived;
    public event Action<int, TimeSpan>? Exited;

    private Process? _process;
    private DateTime _startTime;
    private StreamWriter? _logWriter;
    private readonly object _logLock = new();
    private readonly StringBuilder _captured = new();
    private readonly object _capturedLock = new();

    public bool IsRunning
    {
        get
        {
            try { return _process is { HasExited: false }; }
            catch { return false; }
        }
    }

    /// <summary>启动 emulator。arguments 为完整命令行参数（含 -avd）。</summary>
    public bool Start(string emulatorPath, string arguments, string? logPath, bool showOutput)
    {
        Stop();

        var psi = new ProcessStartInfo
        {
            FileName = emulatorPath,
            Arguments = arguments,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        _captured.Clear();
        _startTime = DateTime.UtcNow;

        if (!string.IsNullOrEmpty(logPath))
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(logPath)!);
                _logWriter = new StreamWriter(logPath, append: false, new UTF8Encoding(false))
                {
                    AutoFlush = true
                };
            }
            catch { _logWriter = null; }
        }

        _process = new Process { StartInfo = psi, EnableRaisingEvents = false };

        void HandleLine(string line)
        {
            lock (_capturedLock) _captured.Append(line).Append('\n');
            lock (_logLock) _logWriter?.WriteLine(line);
            if (showOutput) OutputReceived?.Invoke(line);
        }

        _process.OutputDataReceived += (_, e) => { if (e.Data != null) HandleLine(e.Data); };
        _process.ErrorDataReceived += (_, e) => { if (e.Data != null) HandleLine(e.Data); };

        try
        {
            if (!_process.Start()) return false;
        }
        catch { return false; }

        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();

        var proc = _process;
        _ = Task.Run(async () =>
        {
            try
            {
                while (!proc.HasExited)
                    await Task.Delay(100);
            }
            catch { }

            await Task.Delay(300);

            int exitCode = -1;
            try { exitCode = proc.ExitCode; } catch { }

            lock (_logLock)
            {
                try { _logWriter?.Dispose(); } catch { }
                _logWriter = null;
            }

            var elapsed = DateTime.UtcNow - _startTime;
            Exited?.Invoke(exitCode, elapsed);
        });

        return true;
    }

    public void Stop()
    {
        try
        {
            if (_process is { HasExited: false })
                _process.Kill(entireProcessTree: true);
        }
        catch { }
    }

    public string GetCapturedOutput()
    {
        lock (_capturedLock) return _captured.ToString();
    }
}