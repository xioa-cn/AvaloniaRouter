using Avalonia.Controls;
using Avalonia.VisualTree;
using AvaloniaRouter.Demo;
using AvaloniaRouter.Demo.Views;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AvaloniaRouter.Tests;

public sealed partial class ControlTests {
    [Theory]
    [InlineData("/workspace", "/workspace/projects/101/tasks", "/home")]
    [InlineData("/workspace/projects/102/tasks", "/workspace/projects/102", "/guide/nesting")]
    [InlineData("/user/1001/activity/logins", "/user/1001/activity/changes", "/settings")]
    public Task ThirdLevelRemainsVisibleAfterReturning(string first, string target, string other) => Run(async () => {
        await using var provider = DemoServices.BuildProvider();
        await using var scope = provider.CreateAsyncScope();
        var router = scope.ServiceProvider.GetRequiredService<IRouter>();
        var window = scope.ServiceProvider.GetRequiredService<MainWindow>();
        var errors = new List<Exception>();
        router.Error += errors.Add;
        window.Show();
        try {
            await Open(first);
            // 先在内层切换标签，淡出后的呈现器会留下透明度 0。
            await Open(target);
            await CheckVisible();

            // 等待外层退场后后退、退场中重新进入、立即后退，覆盖缓存父页的不同交接时机。
            foreach (var delay in new[] { 300, 20, 0, 200 }) {
                await Open(other);
                await Task.Delay(delay);
                if (delay is 300 or 0) Assert.True((await router.BackAsync()).Succeeded);
                else await Open(target);
                await CheckVisible();
            }

            async Task Open(string path) {
                Assert.True((await router.PushAsync(path)).Succeeded);
                window.UpdateLayout();
            }

            async Task CheckVisible() {
                await LoadedAsync(window);
                // 导航成功时动画刚开始。确认转场收尾后父、子两级仍能实际显示。
                await Task.Delay(300);
                window.UpdateLayout();
                Assert.Empty(errors);
                Assert.Equal(target, router.CurrentRoute.Path);
                var page = Assert.IsAssignableFrom<Control>(router.GetView(2));
                var ancestors = page.GetVisualAncestors().ToArray();
                Assert.Contains(window, ancestors);
                Assert.Contains(router.GetView(), ancestors);
                Assert.Contains(router.GetView(1), ancestors);
                Assert.True(page.IsEffectivelyVisible);
                Assert.True(page.Bounds.Width > 0 && page.Bounds.Height > 0);
                Assert.All(ancestors.Prepend(page), visual =>
                    Assert.True(visual.Opacity > 0, $"{target} 的 {visual.GetType().Name} 完全透明"));
            }
        }
        finally { window.Close(); }
    });
}
