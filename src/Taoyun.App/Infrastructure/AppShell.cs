using System.Collections.ObjectModel;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Taoyun.App.Infrastructure;

/// <summary>页面导航请求（页面 ViewModel 通过它跳转到其它页面）。</summary>
public sealed class AppNavigation
{
    public event Action<string, object?>? NavigateRequested;

    public void Navigate(string page, object? arg = null) => NavigateRequested?.Invoke(page, arg);
}

/// <summary>跨页面轻量事件：统计刷新、设置变更。</summary>
public sealed class AppEvents
{
    public event Action? StatsChanged;
    public event Action? SettingsChanged;
    public event Action<bool>? PerformanceModeChanged;

    public void RaiseStatsChanged() => StatsChanged?.Invoke();
    public void RaiseSettingsChanged() => SettingsChanged?.Invoke();
    public void RaisePerformanceModeChanged(bool on) => PerformanceModeChanged?.Invoke(on);
}

/// <summary>页面 ViewModel 生命周期。</summary>
public interface IPageViewModel
{
    Task InitializeAsync(object? arg);
    Task OnNavigatedFromAsync();
}

/// <summary>键盘演奏支持：由 MainWindow 把全局按键转发给当前页面。</summary>
public interface IKeyboardPlayable
{
    bool HandleKeyDown(Key key);
    bool HandleKeyUp(Key key);
    void Deactivate();
}

public sealed partial class NavItem : ObservableObject
{
    public string Key { get; init; } = "";
    public string Label { get; init; } = "";
    public string Icon { get; init; } = "";

    [ObservableProperty] private bool isActive;
}

/// <summary>可选择的选项（音色、每日目标、主题等）。</summary>
public sealed partial class OptionItem : ObservableObject
{
    public string Key { get; init; } = "";
    public string Title { get; init; } = "";
    public string Hint { get; init; } = "";

    [ObservableProperty] private bool isSelected;
}

/// <summary>屏幕琴键（音符按键）。</summary>
public sealed partial class NotePadVm : ObservableObject
{
    public int NoteIndex { get; init; }
    public string KeyLabel { get; init; } = "";
    public string JianpuText { get; init; } = "";
    public string NoteName { get; init; } = "";
    public string DisplayName { get; init; } = "";

    [ObservableProperty] private bool isActive;
}

/// <summary>13 个音符键盘映射：低音6~7 → Z X ｜ 中音1~7 → A S D F G H J ｜ 高音1~4 → Q W E R。</summary>
public static class NoteKeyboard
{
    private static readonly Key[] Keys =
    {
        Key.Z, Key.X,                                              // 低音6 低音7
        Key.A, Key.S, Key.D, Key.F, Key.G, Key.H, Key.J,           // 中音1 2 3 4 5 6 7
        Key.Q, Key.W, Key.E, Key.R,                                // 高音1 高音2 高音3 高音4
    };

    public static string Label(int noteIndex) => noteIndex >= 0 && noteIndex < Keys.Length
        ? Keys[noteIndex] switch
        {
            Key.Z => "Z", Key.X => "X",
            Key.A => "A", Key.S => "S", Key.D => "D", Key.F => "F", Key.G => "G", Key.H => "H", Key.J => "J",
            Key.Q => "Q", Key.W => "W", Key.E => "E", Key.R => "R",
            _ => Keys[noteIndex].ToString(),
        }
        : "";

    public static int FindNote(Key key) => Array.IndexOf(Keys, key);

    public static Key KeyOf(int noteIndex) => Keys[Math.Clamp(noteIndex, 0, Keys.Length - 1)];

    public static ObservableCollection<NotePadVm> BuildPads(IEnumerable<int> indexes) => new(
        indexes.Select(i =>
        {
            var note = Taoyun.Domain.FingeringChart.Get(i);
            return new NotePadVm
            {
                NoteIndex = i,
                KeyLabel = Label(i),
                JianpuText = note.JianpuLabel,
                NoteName = note.PitchName,
                DisplayName = note.DisplayName,
            };
        }));
}
