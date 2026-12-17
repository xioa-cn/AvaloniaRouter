using Microsoft.Extensions.DependencyInjection;
using Avalonia.Controls;
using AvaloniaRouter.Demo;
using AvaloniaRouter.Demo.ViewModels;
using AvaloniaRouter.Demo.Views;
using AvaloniaRouter.Generated;
using Xunit;

namespace AvaloniaRouter.Tests;

public sealed partial class ControlTests {
    [Fact]
    public Task RegistrationPreparesOnceWithoutNavigating() => Run(async () => {
        var lazy = 0;
        var warm = 0;
        var guards = 0;
        var view = new DisposableView();
        await using var router = await Router.CreateAsync(routes => {
            routes.Map("/lazy").Component(_ => { lazy++; return new Border(); }).Lazy();
            routes.Map("/warm").Component(_ => ++warm == 1 ? view : new DisposableView())
                .BeforeEnter((_, _) => { guards++; return NavigationGuard.Allow(); }).Preload();
        });

        await router.PreloadAsync();
        Assert.Equal(1, warm);
        Assert.Equal(0, lazy);
        Assert.Equal(0, guards);
        Assert.Empty(router.CurrentRoute.Matched);
        Assert.Null(router.GetView());
        Assert.Equal(0, router.History.Count);
        Assert.True(router.Cache.Contains("/warm"));

        using (router.BeforeEach((_, _) => NavigationGuard.Cancel()))
            Assert.Equal(NavigationStatus.Cancelled, (await router.PushAsync("/warm")).Status);
        Assert.True(router.Cache.Contains("/warm"));
        Assert.True((await router.PushAsync("/warm")).Succeeded);
        Assert.Same(view, router.GetView());
        Assert.Equal(1, guards);
        Assert.Equal(1, warm);
        Assert.Equal(0, router.Cache.Count);
        await router.PushAsync("/lazy");
        Assert.Equal(1, lazy);
        Assert.Equal(1, view.Disposals);
        await router.PushAsync("/warm");
        Assert.Equal(2, warm);
    });

    [Fact]
    public Task NavigationJoinsRunningAsyncPreload() => Run(async () => {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var count = 0;
        var view = new Border();
        await using var router = Router.Create(routes => {
            routes.Map("/items/:id").ComponentAsync(async context => {
                count++;
                await ready.Task.WaitAsync(context.CancellationToken);
                return view;
            }).Name("Item");
        });
        var first = router.PreloadAsync("/items/7");
        var second = router.PreloadAsync(new RouteLocation { Name = "Item", Params = { ["id"] = "7" } });
        var navigation = router.PushAsync("/items/7");
        Assert.Equal(1, count);
        Assert.Null(router.GetView());
        ready.SetResult();
        await Task.WhenAll(first, second, navigation);
        Assert.True((await navigation).Succeeded);
        Assert.Same(view, router.GetView());
        Assert.Equal(1, count);
        Assert.Equal(1, router.History.Count);
    });

    [Fact]
    public Task CancelledOrFailedPreloadIsReleasedAndCanBeRetried() => Run(async () => {
        var attempts = 0;
        var parents = new List<DisposableView>();
        await using var router = Router.Create(routes => {
            routes.Map("/p").Component(_ => {
                var view = new DisposableView();
                parents.Add(view);
                return view;
            }).Children(children => children.Map("child").ComponentAsync(async context => {
                if (++attempts == 1) throw new InvalidOperationException("加载失败");
                if (attempts == 2) await Task.Delay(Timeout.Infinite, context.CancellationToken);
                return new Border();
            }));
        });
        await Assert.ThrowsAsync<InvalidOperationException>(() => router.PreloadAsync("/p/child"));
        Assert.Equal(1, parents[0].Disposals);
        using var cancellation = new CancellationTokenSource();
        var pending = router.PreloadAsync("/p/child", cancellation.Token);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Equal(1, parents[1].Disposals);
        Assert.Equal(0, router.Cache.Count);
        await router.PreloadAsync("/p/child");
        Assert.Equal(2, router.Cache.Count);
        await router.Cache.Clear();
        Assert.Equal(1, parents[2].Disposals);
        Assert.True((await router.PushAsync("/p/child")).Succeeded);
        Assert.Same(parents[3], router.GetView());
    });

    [Fact]
    public Task GeneratedAndNestedPreloadsRespectParametersAndGuards() => Run(async () => {
        await using var generated = await Router.CreateAsync(routes => routes.MapGenerated());
        Assert.True(generated.Cache.Contains("/standalone"));
        Assert.Equal(1, generated.Cache.Count);

        await using var provider = DemoServices.BuildProvider();
        await using var scope = provider.CreateAsyncScope();
        var model = scope.ServiceProvider.GetRequiredService<MainViewModel>();
        var router = model.Router;
        await model.InitializeAsync();
        Assert.True(router.Cache.Contains("/user/1001"));
        Assert.True(router.Cache.Contains("/settings/general"));
        Assert.False(router.Cache.Contains("/settings/admin"));
        Assert.Equal(1, router.History.Count);
        Assert.IsType<HomeView>(router.GetView());
        Assert.Equal(NavigationStatus.Cancelled, (await router.PushAsync("/settings/admin")).Status);
        await router.PushAsync("/settings");
        Assert.IsType<SettingsView>(router.GetView());
        Assert.IsType<GeneralView>(router.GetView(1));
        await router.PushAsync("/user/1002");
        Assert.True(router.Cache.Contains("/user/1001"));
        await router.PushAsync("/user/1001");
        var user = Assert.IsType<UserViewModel>(router.GetView()?.DataContext);
        Assert.Equal(1001, user.UserId);
        Assert.Equal("User", user.Route.Name);
        Assert.False(router.Cache.Contains("/user/1001"));
    });

    [Fact]
    public Task PreloadedDynamicTargetsAndActivePagesRemainIndependent() => Run(async () => {
        await using var router = Router.Create(routes => {
            routes.Map("/items/:id").Component(context => new TextBlock { Text = context.Route.FullPath })
                .Preload("/items/3?tab=one");
            routes.Redirect("/start", "/items/3?tab=one");
        });
        await router.PreloadAsync();
        await router.PreloadAsync("/start");
        Assert.Equal(1, router.Cache.Count);
        await router.PushAsync("/items/3?tab=two");
        Assert.Equal("/items/3?tab=two", Assert.IsType<TextBlock>(router.GetView()).Text);
        Assert.Equal(1, router.Cache.Count);
        Assert.Equal("/items/3?tab=two", router.CurrentRoute.FullPath);
    });
}
