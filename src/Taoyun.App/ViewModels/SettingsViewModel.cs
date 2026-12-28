using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Taoyun.App.Infrastructure;
using Taoyun.Application;
using Taoyun.Domain;
using Taoyun.Infrastructure.System;

namespace Taoyun.App.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject, IPageViewModel
{
    private readonly SettingsService _settings;
    private readonly PracticeService _practice;
    private readonly PlaybackService _playback;
    private readonly AppEvents _events;
    private readonly IAppLogger _log;

    [ObservableProperty] private double volume = 80;
    [ObservableProperty] private string volumeText = "80%";
    [ObservableProperty] private string statusText = "";
    [ObservableProperty] private string dataPath = "";
    [ObservableProperty] private string audioNotice = "";

    public ObservableCollection<OptionItem> TimbreOptions { get; } = new();
    public ObservableCollection<OptionItem> GoalOptions { get; } = new();
    public ObservableCollection<OptionItem> ThemeOptions { get; } = new();

    private AppSettings _model = AppSettings.Default;
    private bool _suppressVolume;
    private bool _dirty;
    private CancellationTokenSource? _saveCts;
    private CancellationTokenSource? _previewCts;

    public SettingsViewModel(
        SettingsService settings,
        PracticeService practice,
        PlaybackService playback,
        AppEvents events,
        IAppLogger log)
    {
        _settings = settings;
        _practice = practice;
        _playback = playback;
        _events = events;
        _log = log;

        TimbreOptions.Add(new OptionItem { Key = "0", Title = "经典陶笛", Hint = "温润饱满，接近真实陶笛" });
        TimbreOptions.Add(new OptionItem { Key = "1", Title = "空灵", Hint = "柔和悠长，适合慢曲" });
        TimbreOptions.Add(new OptionItem { Key = "2", Title = "明亮", Hint = "谐波丰富，高音更清脆" });

        foreach (var minutes in new[] { 5, 10, 15, 20, 30 })
            GoalOptions.Add(new OptionItem { Key = minutes.ToString(), Title = $"{minutes} 分钟", Hint = minutes <= 10 ? "轻松保底" : minutes <= 20 ? "稳定练习" : "沉浸练习" });

        ThemeOptions.Add(new OptionItem { Key = "Light", Title = "浅色 · 暖纸", Hint = "默认主题" });
        ThemeOptions.Add(new OptionItem { Key = "Dark", Title = "深色 · 夜色", Hint = "夜间护眼" });
    }

    public async Task InitializeAsync(object? arg)
    {
        StatusText = "";
        AudioNotice = _playback.IsAudioAvailable ? "" : "未检测到可用的音频输出设备，试听功能当前静音。";
        DataPath = AppPaths.DataDirectory;
        try
        {
            _model = await _settings.LoadAsync();
            _suppressVolume = true;
            Volume = _model.Volume;
            _suppressVolume = false;
            VolumeText = $"{_model.Volume}%";
            UpdateOptions();
        }
        catch (Exception ex)
        {
            _log.Error("加载设置失败", ex);
        }
    }

    public async Task OnNavigatedFromAsync()
    {
        _previewCts?.Cancel();
        _playback.StopAll();
        if (_dirty) await SaveCurrentAsync(silent: true);
    }

    private void UpdateOptions()
    {
        foreach (var o in TimbreOptions) o.IsSelected = o.Key == ((int)_model.Timbre).ToString();
        foreach (var o in GoalOptions) o.IsSelected = o.Key == _model.DailyGoalMinutes.ToString();
        foreach (var o in ThemeOptions) o.IsSelected = string.Equals(o.Key, _model.Theme, StringComparison.OrdinalIgnoreCase);
    }

    partial void OnVolumeChanged(double value)
    {
        VolumeText = $"{Math.Round(value):0}%";
        _playback.SetVolume(value / 100.0);
        if (_suppressVolume) return;
        _model = _model with { Volume = (int)Math.Round(value) };
        _dirty = true;
        _ = SaveDebouncedAsync();
    }

    [RelayCommand]
    private void SelectTimbre(object? parameter)
    {
        if (parameter is not OptionItem option) return;
        if (!int.TryParse(option.Key, out var value) || !Enum.IsDefined(typeof(SoundTimbre), value)) return;
        _model = _model with { Timbre = (SoundTimbre)value };
        UpdateOptions();
        _playback.SetTimbre(_model.Timbre);
        _ = SaveCurrentAsync();
        Preview();
    }

    [RelayCommand]
    private void SelectGoal(object? parameter)
    {
        if (parameter is not OptionItem option || !int.TryParse(option.Key, out var minutes)) return;
        _model = _model with { DailyGoalMinutes = minutes };
        UpdateOptions();
        _ = SaveCurrentAsync();
        StatusText = $"每日目标已设为 {minutes} 分钟 ✓";
    }

    [RelayCommand]
    private void SelectTheme(object? parameter)
    {
        if (parameter is not OptionItem option) return;
        _model = _model with { Theme = option.Key };
        UpdateOptions();
        ThemeManager.Apply(string.Equals(option.Key, "Dark", StringComparison.OrdinalIgnoreCase));
        _ = SaveCurrentAsync();
    }

    [RelayCommand]
    private void Preview()
    {
        _previewCts?.Cancel();
        _previewCts?.Dispose();
        var cts = new CancellationTokenSource();
        _previewCts = cts;
        _ = PlayPreviewAsync(cts.Token);
    }

    private async Task PlayPreviewAsync(CancellationToken ct)
    {
        try
        {
            await _playback.PlaySequenceAsync(new[] { 2, 3, 4, 5, 6 }, 230, 30, ct);
        }
        catch (OperationCanceledException)
        {
            // 停止试听
        }
    }

    [RelayCommand]
    private void OpenDataFolder()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataDirectory);
            Process.Start(new ProcessStartInfo("explorer.exe", AppPaths.DataDirectory) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _log.Error("打开数据目录失败", ex);
            StatusText = "打开数据目录失败：" + ex.Message;
        }
    }

    [RelayCommand]
    private async Task ResetData()
    {
        var confirm = MessageBox.Show(
            "确定要清空全部学习数据吗？\n\n将清除：练习时长、曲目成绩、指法统计与已解锁成就。\n设置（音量、音色、每日目标）会保留。",
            "陶韵 · 重置学习数据",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);
        if (confirm != MessageBoxResult.Yes) return;

        try
        {
            await _practice.ResetAsync();
            _events.RaiseStatsChanged();
            StatusText = "学习数据已重置，可以重新开始了 ✓";
        }
        catch (Exception ex)
        {
            _log.Error("重置学习数据失败", ex);
            StatusText = "重置失败：" + ex.Message;
        }
    }

    private async Task SaveDebouncedAsync()
    {
        _saveCts?.Cancel();
        var cts = new CancellationTokenSource();
        _saveCts = cts;
        try
        {
            await Task.Delay(400, cts.Token);
            await SaveCurrentAsync(silent: true);
        }
        catch (OperationCanceledException)
        {
            // 被更新的修改取消
        }
    }

    private async Task SaveCurrentAsync(bool silent = false)
    {
        try
        {
            await _settings.SaveAsync(_model);
            _dirty = false;
            _events.RaiseSettingsChanged();
            if (!silent) StatusText = "设置已保存 ✓";
        }
        catch (Exception ex)
        {
            _log.Error("保存设置失败", ex);
            if (!silent) StatusText = "保存失败：" + ex.Message;
        }
    }
}
