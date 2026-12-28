using System.Globalization;
using Taoyun.Domain;

namespace Taoyun.Infrastructure.System;

/// <summary>应用数据路径：默认 %LOCALAPPDATA%\Taoyun，可用 TAOYUN_DATA_DIR 覆盖（便于测试/便携）。</summary>
public static class AppPaths
{
    public static string DataDirectory
    {
        get
        {
            var custom = Environment.GetEnvironmentVariable("TAOYUN_DATA_DIR");
            if (!string.IsNullOrWhiteSpace(custom)) return custom;
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Taoyun");
        }
    }

    public static string DbPath => Path.Combine(DataDirectory, "taoyun.db");

    public static string LogDirectory => Path.Combine(DataDirectory, "logs");
}

public sealed class SystemClock : IClock
{
    public DateTimeOffset Now => DateTimeOffset.Now;

    public DateOnly Today => DateOnly.FromDateTime(DateTime.Now);
}

/// <summary>轻量文件日志：按天滚动，保留 14 天。</summary>
public sealed class FileAppLogger : IAppLogger
{
    private readonly string _dir;
    private readonly object _gate = new();

    public FileAppLogger(string directory)
    {
        _dir = directory;
        try { Directory.CreateDirectory(_dir); } catch { /* 忽略目录创建失败 */ }
    }

    public void Info(string message) => Write("INFO", message, null);

    public void Warn(string message) => Write("WARN", message, null);

    public void Error(string message, Exception? exception = null) => Write("ERROR", message, exception);

    private void Write(string level, string message, Exception? exception)
    {
        try
        {
            var now = DateTimeOffset.Now;
            var path = Path.Combine(_dir, $"taoyun-{now:yyyyMMdd}.log");
            var line = $"[{now:HH:mm:ss}] [{level}] {message}" + (exception is null ? "" : Environment.NewLine + exception);
            lock (_gate)
            {
                File.AppendAllText(path, line + Environment.NewLine);
            }
            Cleanup(now);
        }
        catch
        {
            // 日志失败不能影响主流程
        }
    }

    private void Cleanup(DateTimeOffset now)
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(_dir, "taoyun-*.log"))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                if (name.Length != "taoyun-YYYYMMDD".Length) continue;
                var dateText = name["taoyun-".Length..];
                if (!DateTime.TryParseExact(dateText, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) continue;
                if (date < now.Date.AddDays(-14)) File.Delete(file);
            }
        }
        catch
        {
            // 忽略清理失败
        }
    }
}
