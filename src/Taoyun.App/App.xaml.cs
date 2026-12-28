using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Taoyun.App.Infrastructure;
using Taoyun.App.ViewModels;
using Taoyun.Application;
using Taoyun.Domain;
using Taoyun.Infrastructure.Data;
using Taoyun.Infrastructure.Seed;
using Taoyun.Infrastructure.Sound;
using Taoyun.Infrastructure.System;

namespace Taoyun.App;

public partial class App : System.Windows.Application
{
    private Mutex? _instanceMutex;

    public static IServiceProvider Services { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;

        _instanceMutex = new Mutex(true, "Local\\Taoyun.Ocarina.SingleInstance", out var createdNew);
        if (!createdNew)
        {
            MessageBox.Show("陶韵已经在运行啦，请切换到已打开的窗口。", "陶韵", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown(0);
            return;
        }

        try
        {
            Services = BuildServices();
            Task.Run(async () => await Services.GetRequiredService<DatabaseInitializer>().InitializeAsync()).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            MessageBox.Show("陶韵启动失败：" + ex.Message, "陶韵", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        var window = new MainWindow { DataContext = Services.GetRequiredService<MainViewModel>() };
        MainWindow = window;
        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { Services?.GetService<PlaybackService>()?.StopAll(); } catch { /* 忽略退出异常 */ }
        try { Services?.GetService<MicrophoneService>()?.Dispose(); } catch { /* 忽略退出异常 */ }
        try { Services?.GetService<IOcarinaAudioEngine>()?.Dispose(); } catch { /* 忽略退出异常 */ }
        _instanceMutex?.Dispose();
        base.OnExit(e);
    }

    private static IServiceProvider BuildServices()
    {
        var services = new ServiceCollection();

        // 基础设施
        services.AddSingleton(new SqliteDb(AppPaths.DbPath));
        services.AddSingleton<DatabaseInitializer>();
        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<IAppLogger>(_ => new FileAppLogger(AppPaths.LogDirectory));
        services.AddSingleton<IOcarinaAudioEngine, WinmmAudioEngine>();
        services.AddSingleton<MicrophoneService>();
        services.AddSingleton<ISongLibrary, BuiltinSongLibrary>();
        services.AddSingleton<IPracticeRepository, SqlitePracticeRepository>();
        services.AddSingleton<ISettingsStore, SqliteSettingsStore>();

        // 应用服务
        services.AddSingleton<SettingsService>();
        services.AddSingleton<PlaybackService>();
        services.AddSingleton<PracticeService>();

        // 界面基础设施
        services.AddSingleton<AppNavigation>();
        services.AddSingleton<AppEvents>();

        // 视图模型
        services.AddSingleton<MainViewModel>();
        services.AddSingleton<HomeViewModel>();
        services.AddSingleton<FingeringViewModel>();
        services.AddSingleton<LearnViewModel>();
        services.AddSingleton<PlayViewModel>();
        services.AddSingleton<SongsViewModel>();
        services.AddSingleton<StatsViewModel>();
        services.AddSingleton<SettingsViewModel>();

        return services.BuildServiceProvider();
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try { Services?.GetService<IAppLogger>()?.Error("界面未处理异常", e.Exception); } catch { /* 忽略日志异常 */ }
        MessageBox.Show("遇到了一点小问题：" + e.Exception.Message + "\n\n已记录到日志，可继续使用。", "陶韵", MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }
}
