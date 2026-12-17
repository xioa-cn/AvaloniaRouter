using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Xunit;

namespace AvaloniaRouter.Tests;

/// <summary>此程序集单独运行，关闭调度器不会中断主测试集的 Headless 会话。</summary>
public sealed class ShutdownTests {
    public sealed class Page : UserControl, IDisposable {
        public int Disposals { get; private set; }
        public void Dispose() => Disposals++;
    }

    [Fact]
    public async Task ShutdownStartedReleasesCachedPageBeforeRouterDisposal() {
        AppBuilder.Configure<Application>().UseHeadless(new AvaloniaHeadlessPlatformOptions()).SetupWithoutStarting();
        await using var router = Router.Create(b => {
            b.Map("/cached").Component<Page>().KeepAlive().Cache(new(TimeSpan.FromHours(1)));
            b.Map("/active").Component<Page>();
        });
        Assert.True((await router.PushAsync("/cached")).Succeeded);
        var cached = Assert.IsType<Page>(router.GetView());
        Assert.True((await router.PushAsync("/active")).Succeeded);
        var active = Assert.IsType<Page>(router.GetView());
        Assert.Equal(1, router.Cache.Count);
        Assert.Equal(0, cached.Disposals);

        // 真实触发 ShutdownStarted。此时尚未释放路由器，只有离屏页应被清理。
        Dispatcher.UIThread.InvokeShutdown();
        Assert.Equal(0, router.Cache.Count);
        Assert.Equal(1, cached.Disposals);
        Assert.Equal(0, active.Disposals);

        await router.DisposeAsync();
        Assert.Equal(1, cached.Disposals);
        Assert.Equal(1, active.Disposals);
    }
}
