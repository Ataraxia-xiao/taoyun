using System.Globalization;
using Taoyun.Domain;

namespace Taoyun.Application;

public sealed record AppSettings(
    int Volume = 80,
    SoundTimbre Timbre = SoundTimbre.Ocarina,
    int DailyGoalMinutes = 10,
    string Theme = "Light")
{
    public static AppSettings Default { get; } = new();

    public AppSettings Normalize() => new(
        Math.Clamp(Volume, 0, 100),
        Enum.IsDefined(Timbre) ? Timbre : SoundTimbre.Ocarina,
        Math.Clamp(DailyGoalMinutes, 5, 120),
        string.Equals(Theme, "Dark", StringComparison.OrdinalIgnoreCase) ? "Dark" : "Light");
}

/// <summary>应用设置的读写（键值形存储，带默认值）。</summary>
public sealed class SettingsService
{
    private const string KeyVolume = "volume";
    private const string KeyTimbre = "timbre";
    private const string KeyDailyGoal = "daily_goal_minutes";
    private const string KeyTheme = "theme";

    private readonly ISettingsStore _store;

    public SettingsService(ISettingsStore store) => _store = store;

    public async Task<AppSettings> LoadAsync(CancellationToken ct = default)
    {
        var defaults = AppSettings.Default;
        var volume = await ReadIntAsync(KeyVolume, defaults.Volume, ct);
        var timbreValue = await _store.GetAsync(KeyTimbre, ct);
        var timbre = int.TryParse(timbreValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var t) && Enum.IsDefined(typeof(SoundTimbre), t)
            ? (SoundTimbre)t
            : defaults.Timbre;
        var goal = await ReadIntAsync(KeyDailyGoal, defaults.DailyGoalMinutes, ct);
        var theme = await _store.GetAsync(KeyTheme, ct);
        return new AppSettings(volume, timbre, goal, string.Equals(theme, "Dark", StringComparison.OrdinalIgnoreCase) ? "Dark" : "Light").Normalize();
    }

    public async Task SaveAsync(AppSettings settings, CancellationToken ct = default)
    {
        var s = settings.Normalize();
        await _store.SetAsync(KeyVolume, s.Volume.ToString(CultureInfo.InvariantCulture), ct);
        await _store.SetAsync(KeyTimbre, ((int)s.Timbre).ToString(CultureInfo.InvariantCulture), ct);
        await _store.SetAsync(KeyDailyGoal, s.DailyGoalMinutes.ToString(CultureInfo.InvariantCulture), ct);
        await _store.SetAsync(KeyTheme, s.Theme, ct);
    }

    private async Task<int> ReadIntAsync(string key, int fallback, CancellationToken ct)
    {
        var raw = await _store.GetAsync(key, ct);
        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : fallback;
    }
}
