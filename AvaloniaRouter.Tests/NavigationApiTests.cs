using Avalonia.Controls;
using AvaloniaRouter.Demo;
using AvaloniaRouter.Demo.ViewModels;
using AvaloniaRouter.Demo.Views;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static AvaloniaRouter.RouterHooks;

namespace AvaloniaRouter.Tests;

public sealed partial class ControlTests {
    [Fact]
    public async Task ObjectTargetsShareResolutionGuardsAndHistory() {
        await using IRouter router = Router.Create(routes => {
            routes.Map("/home");
            routes.Map("/user/:id").Name("user");
            routes.Map("/search");
            routes.Map("/end");
        });
        var calls = new List<string>();
        using var before = router.BeforeEach((_, _) => { calls.Add("before"); return NavigationGuard.Allow(); });
        using var resolve = router.BeforeResolve((_, _) => { calls.Add("resolve"); return NavigationGuard.Allow(); });
        using var after = router.AfterEach((_, _, failure) => calls.Add(failure?.Status.ToString() ?? "after"));

        var target = new { name = "user", @params = new { id = 100 } };
        Assert.Equal("/user/100", router.Resolve(target).FullPath);
        Assert.Empty(calls);
        Assert.Equal(0, router.History.Count);
        Assert.True((await router.Push("/home")).Succeeded);
        Assert.Equal(["before", "resolve", "after"], calls);
        Assert.Equal("/user/100", (await router.Push(target)).Route.Path);
        var state = new object();
        var result = await router.PushAsync(new {
            path = "/search", query = new { keyword = "vue", page = 2 }, hash = "top", state
        });
        Assert.Equal("/search?keyword=vue&page=2#top", result.Route.FullPath);
        Assert.Same(state, result.Route.State);
        Assert.Equal(3, router.History.Count);
        Assert.True((await router.Replace(new { Name = "user", Params = new { id = 101 } })).Succeeded);
        Assert.Equal(3, router.History.Count);
        Assert.Equal("/user/100", (await router.Back()).Route.Path);
        Assert.Equal("/user/101", (await router.Forward()).Route.Path);
        Assert.Equal("/home", (await router.Go(-2)).Route.Path);
        Assert.Equal(NavigationStatus.OutOfRange, (await router.Go(-1)).Status);
        Assert.True((await router.ReplaceAsync(new { Path = "/search", Query = new { keyword = "中文 + /" } })).Succeeded);
        Assert.Equal("中文 + /", router.CurrentRoute.Query["keyword"]);
        Assert.Equal("/user/100", (await router.Forward()).Route.Path);
        Assert.DoesNotContain("/search?keyword=vue&page=2#top", router.History.Export().Paths);
        calls.Clear();
        using (router.BeforeResolve((_, _) => NavigationGuard.Cancel()))
            Assert.Equal(NavigationStatus.Cancelled, (await router.Replace("/end")).Status);
        Assert.Equal(["before", "resolve", "Cancelled"], calls);
        Assert.Equal("/user/100", router.History.Current?.Path);
    }

    [Fact]
    public Task InstalledDemoIsolatesWindowsAndDynamicRoutes() => Run(async () => {
        await using var provider = DemoServices.BuildProvider();
        await using var first = provider.CreateAsyncScope();
        await using var second = provider.CreateAsyncScope();
        var window = first.ServiceProvider.GetRequiredService<MainWindow>();
        var model = Assert.IsType<MainViewModel>(window.DataContext);
        var router = window.UseRouter();
        var other = second.ServiceProvider.GetRequiredService<IRouter>();
        Assert.Same(model.Router, router);
        Assert.NotSame(other, router);
        var original = router.GetRoutes();
        Assert.Single(original, r => r.Name == "Home");
        model.ToggleShortcutCommand.Execute(null);
        Assert.True(router.HasRoute("UserShortcut"));
        Assert.False(other.HasRoute("UserShortcut"));
        Assert.Equal(original.Count + 1, router.GetRoutes().Count);
        Assert.Equal("/quick-user", router.Resolve(new { Name = "UserShortcut" }).Path);
        Assert.Equal(0, router.History.Count);
        Assert.True((await router.Push("/quick-user")).Succeeded);
        Assert.Equal("/user/1001", router.CurrentRoute.Path);
        Assert.Equal("BeforeEach → BeforeResolve → AfterEach", model.GuardTrace);
        model.ToggleShortcutCommand.Execute(null);
        Assert.False(router.RemoveRoute("UserShortcut"));
        Assert.Equal(original.Count, router.GetRoutes().Count);
        Assert.Equal(NavigationStatus.Cancelled, (await router.Push("/settings/admin")).Status);
        Assert.Equal("BeforeEach → AfterEach", model.GuardTrace);
        model.AllowAdmin = true;
        Assert.True((await router.Push("/settings/admin")).Succeeded);
        Assert.IsType<AdminView>(router.GetView(1));
        window.Close();
    });

    [Fact]
    public Task UserGuardInterfacesDistinguishReuseFromLeavingACachedPage() => Run(async () => {
        await using var provider = DemoServices.BuildProvider();
        await using var scope = provider.CreateAsyncScope();
        var router = scope.ServiceProvider.GetRequiredService<IRouter>();
        Assert.True((await router.Push("/user/1001")).Succeeded);
        var user = Assert.IsType<UserViewModel>(router.GetView()?.DataContext);
        Assert.IsAssignableFrom<IBeforeRouteLeave>(user);
        Assert.IsAssignableFrom<IBeforeRouteUpdate>(user);

        user.BlockUpdate = true;
        Assert.Equal(NavigationStatus.Cancelled, (await router.Push("/user/1001?tab=活动")).Status);
        Assert.Equal(NavigationStatus.Cancelled, (await router.Push(user.ActivityRoute)).Status);
        Assert.Equal("基本资料", user.Tab);
        Assert.Equal(1, router.History.Count);

        // 换用户只检查离开守卫。后退取回原实例，更新守卫仍然有效。
        Assert.True((await router.Push("/user/1002")).Succeeded);
        Assert.True((await router.Back()).Succeeded);
        Assert.Same(user, router.GetView()?.DataContext);
        Assert.Equal(NavigationStatus.Cancelled, (await router.Push(user.ActivityRoute)).Status);

        user.BlockUpdate = false;
        user.BlockLeave = true;
        Assert.True((await router.Push(user.ActivityRoute)).Succeeded);
        Assert.Equal(NavigationStatus.Cancelled, (await router.Push("/user/1002")).Status);
        Assert.Equal(NavigationStatus.Cancelled, (await router.Push("/home")).Status);
        Assert.Equal("LoginHistory", router.CurrentRoute.Name);
        user.BlockLeave = false;
        Assert.True((await router.Push("/home")).Succeeded);
    });

    [Fact]
    public Task LocalHooksFollowOnlyTheActiveInstanceAndCanUnsubscribe() => Run(async () => {
        var calls = new List<string>();
        IDisposable? update = null;
        IDisposable? leave = null;
        await using var router = Router.Create(routes => {
            routes.Map("/parent/:id").Component(() => {
                update = OnBeforeRouteUpdate((to, from) => {
                    calls.Add($"update:{from.Params["id"]}-{to.Params["id"]}");
                    return Task.FromResult(NavigationGuard.Cancel());
                });
                leave = OnBeforeRouteLeave((_, _) => { calls.Add("parent"); return NavigationGuard.Cancel(); });
                return new Border();
            }).KeepAlive().Children(children => children.Map("child").Component(() => {
                OnBeforeRouteLeave((_, _) => {
                    calls.Add("child");
                    return Task.FromResult(NavigationGuard.Allow());
                });
                return new Border();
            }));
            routes.Map("/other").Component<Button>();
        });
        router.BeforeEach((_, _) => { calls.Add("global"); return NavigationGuard.Allow(); });
        await router.PreloadAsync("/parent/1/child");
        await router.Push("/other");
        await router.Push("/parent/1/child");
        Assert.Equal(["global", "global"], calls);
        calls.Clear();
        Assert.Equal(NavigationStatus.Cancelled, (await router.Push("/parent/2/child")).Status);
        Assert.Equal(["global", "update:1-2"], calls);
        Assert.Equal("/parent/1/child", router.CurrentRoute.Path);
        update!.Dispose();
        Assert.True((await router.Push("/parent/2/child")).Succeeded);
        calls.Clear();
        Assert.Equal(NavigationStatus.Cancelled, (await router.Push("/other")).Status);
        Assert.Equal(["child", "parent"], calls);
        leave!.Dispose();
        Assert.True((await router.Push("/other")).Succeeded);
        Assert.True((await router.Back()).Succeeded);
        Assert.True((await router.Push("/other")).Succeeded);
        Assert.Throws<InvalidOperationException>(() => OnBeforeRouteLeave((_, _) => NavigationGuard.Allow()));
    });

    [Fact]
    public Task StrictServicesResolveAllOutletsAndModelsAndOwnTheirLifetime() => Run(async () => {
        var services = new ServiceCollection();
        services.AddScoped<InjectedView>();
        services.AddScoped<DisposableView>();
        services.AddScoped<Profile>();
        services.AddScoped<InjectedChild>();
        services.AddAvaloniaRouter(routes => {
            routes.Map("/profile/:id").Controller<Profile>().Component<InjectedView>()
                .Component<DisposableView>("side")
                .AssignChildController<InjectedChild>((vm, child) => vm.Child = child);
            routes.Map("/other").Component(() => new Border());
        }, requireRegistration: true);
        await using var provider = services.BuildServiceProvider(validateScopes: true);
        var scope = provider.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var router = sp.GetRequiredService<IRouter>();
        await router.PreloadAsync("/profile/7");
        var view = sp.GetRequiredService<InjectedView>();
        var side = sp.GetRequiredService<DisposableView>();
        var profile = sp.GetRequiredService<Profile>();
        var child = sp.GetRequiredService<InjectedChild>();
        Assert.Same(router, view.Router);
        Assert.True((await router.Push("/profile/7")).Succeeded);
        Assert.Same(view, router.GetView());
        Assert.Same(side, router.GetView(outlet: "side"));
        Assert.Same(profile, view.DataContext);
        Assert.Same(child, profile.Child);
        Assert.Equal(7, child.Id);
        Assert.True((await router.Push("/other")).Succeeded);
        Assert.Equal(0, child.Disposals);
        Assert.Equal(0, side.Disposals);
        await scope.DisposeAsync();
        Assert.Equal(1, profile.Disposals);
        Assert.Equal(1, side.Disposals);
        Assert.Equal(1, child.Disposals);
    });

    [Fact]
    public Task StrictModeDoesNotSilentlyConstructMissingServices() => Run(async () => {
        var services = new ServiceCollection();
        var supplied = new Border();
        services.AddAvaloniaRouter(routes => {
            routes.Map("/ok").Component(supplied);
            routes.Map("/view").Component<Border>();
            routes.Map("/model").Controller<Profile>().Component(() => new Border());
            routes.Map("/child").Controller(() => new Profile()).Component(() => new Border())
                .AssignChildController<InjectedChild>((vm, child) => vm.Child = child);
        }, requireRegistration: true);
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var router = scope.ServiceProvider.GetRequiredService<IRouter>();
        Assert.True((await router.Push("/ok")).Succeeded);
        foreach (var (path, type) in new[] {
            ("/view", typeof(Border)), ("/model", typeof(Profile)), ("/child", typeof(InjectedChild))
        }) {
            var result = await router.Push(path);
            Assert.Equal(NavigationStatus.Error, result.Status);
            Assert.Contains(type.Name, Assert.IsType<InvalidOperationException>(result.Error).Message);
            Assert.Same(supplied, router.GetView());
            Assert.Equal(1, router.History.Count);
        }
        await Assert.ThrowsAsync<InvalidOperationException>(() => router.PreloadAsync("/view"));
    });

    [Fact]
    public Task ServicesCanSupplyTheirOwnComponentFactory() => Run(async () => {
        var services = new ServiceCollection();
        var view = new Border();
        services.AddScoped<IRouteComponentFactory>(_ => new CustomFactory(view));
        services.AddAvaloniaRouter(routes => routes.Map("/test").Component<Border>());
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var router = scope.ServiceProvider.GetRequiredService<IRouter>();
        Assert.True((await router.Push("/test")).Succeeded);
        Assert.Same(view, router.GetView());
    });

    public sealed class InjectedView(IRouter router) : UserControl {
        public IRouter Router => router;
    }

    private sealed class CustomFactory(Border view) : IRouteComponentFactory {
        public RouteInstance Create([System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(
            System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicConstructors)] Type type)
            => new(view, OwnedByRouter: false);
    }
}
