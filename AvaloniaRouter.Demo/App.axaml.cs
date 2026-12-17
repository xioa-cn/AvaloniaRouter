using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using AvaloniaRouter.Demo.ViewModels;
using AvaloniaRouter.Demo.Views;
using Microsoft.Extensions.DependencyInjection;

namespace AvaloniaRouter.Demo;

public partial class App : Application {
    public override void Initialize() {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted() {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) {
            var provider = DemoServices.BuildProvider();
            var scope = provider.CreateAsyncScope();
            var window = scope.ServiceProvider.GetRequiredService<MainWindow>();
            desktop.MainWindow = window;
            window.Opened += async (_, _) => await scope.ServiceProvider.GetRequiredService<MainViewModel>().InitializeAsync();
            // 单窗口示例在最后一个窗口关闭时释放根容器，路由器由窗口作用域统一释放。
            window.Closed += async (_, _) => {
                try { await scope.DisposeAsync(); }
                finally { await provider.DisposeAsync(); }
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
