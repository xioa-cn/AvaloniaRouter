using Avalonia;
using System;

namespace AvaloniaRouter.Demo;

sealed class Program {
    /// <summary>传入 --smoke-test 时只验证路由与 XAML，不打开窗口。</summary>
    /// <param name="args">启动参数。</param>
    [STAThread]
    public static int Main(string[] args)
    {
        if (Array.IndexOf(args, "--smoke-test") < 0)
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        BuildAvaloniaApp().SetupWithoutStarting();
        return SmokeTest.RunAsync().GetAwaiter().GetResult();
    }

    // 设计器和正式程序共用这一套平台配置。
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
#if DEBUG
            // .WithDeveloperTools()
#endif
            .WithInterFont()
            .LogToTrace();
}
