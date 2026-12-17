using Avalonia.Controls;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AvaloniaRouter.Tests;

public sealed class DependencyInjectionTests {
    [Fact]
    public async Task ConfigureOptionsPerWindowAndValidateBeforeNavigation() {
        var services = new ServiceCollection();
        var histories = new List<MemoryHistory>();
        services.AddAvaloniaRouter(b => b.Map("/Case/"), options => {
            options.Strict = options.Sensitive = true;
            options.ParseQuery = raw => new() { ["q"] = [raw] };
            options.StringifyQuery = values => "out=" + values["q"][0];
            options.History = new MemoryHistory();
            histories.Add((MemoryHistory)options.History);
        });
        services.AddKeyedAvaloniaRouter("invalid", b => b.Map("/"), o => o.CacheCapacity = -1);
        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var first = await provider.CreateRouterScopeAsync();
        await using var second = await provider.CreateRouterScopeAsync();
        Assert.Same(histories[0], first.Router.History);
        Assert.Same(histories[1], second.Router.History);
        Assert.NotSame(first.Router.History, second.Router.History);
        Assert.Throws<KeyNotFoundException>(() => first.Router.Resolve("/case/"));
        Assert.Throws<KeyNotFoundException>(() => first.Router.Resolve("/Case"));
        Assert.Equal("/Case/?out=test", first.Router.Resolve("/Case/?test").FullPath);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => provider.CreateRouterScopeAsync("invalid").AsTask());
    }

    [Fact]
    public async Task KeyedRoutersIsolateHistoryTablesAndHooksInOneWindow() {
        var services = new ServiceCollection();
        services.AddKeyedAvaloniaRouter("left", b => b.Map("/left").Name("Home"));
        services.AddKeyedAvaloniaRouter(2, b => b.Map("/right").Name("Home"));
        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var window = await provider.CreateRouterScopeAsync("left");
        var left = window.Router;
        var right = window.Services.GetRequiredKeyedService<IRouter>(2);
        Assert.NotSame(left, right);
        Assert.Same(left, window.Services.GetRequiredKeyedService<IRouteTable>("left"));
        Assert.Same(right, window.Services.GetRequiredKeyedService<IRouteNavigator>(2));
        window.Services.GetRequiredKeyedService<IRouteGuards>("left").BeforeEach((_, _) => NavigationGuard.Cancel());
        Assert.Equal(NavigationStatus.Cancelled, (await left.Push(new { Name = "Home" })).Status);
        Assert.Equal("/right", (await right.Push(new { Name = "Home" })).Route.Path);
        Assert.Equal(0, left.History.Count);
        Assert.Equal(1, right.History.Count);
        left.ClearRoutes();
        Assert.True(right.HasRoute("Home"));
        Assert.Null(window.Services.GetService<IRouter>());
    }

    [Fact]
    public async Task StandaloneFactoryNeedsNoBooleanRegistration() {
        var services = new ServiceCollection();
        services.AddScoped<ServiceComponentFactory>();
        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();
        var factory = scope.ServiceProvider.GetRequiredService<ServiceComponentFactory>();
        Assert.True(factory.Create(typeof(object)).OwnedByRouter);
        Assert.Throws<InvalidOperationException>(() => factory.CreateKeyed(typeof(object), "missing"));
    }
}

public sealed partial class ControlTests {
    public sealed class PageDependency : IAsyncDisposable {
        public int Disposals { get; private set; }
        public async ValueTask DisposeAsync() {
            await Task.Yield();
            Disposals++;
        }
    }

    public sealed class ScopedPageModel(IRouter router, IRouterHistory history, PageDependency dependency) : IDisposable {
        public IRouterHistory History => history;
        public IRouter Router => router;
        public PageDependency Dependency => dependency;
        public int Disposals { get; private set; }
        public void Dispose() => Disposals++;
    }

    public sealed class ScopedView(PageDependency dependency) : UserControl {
        public PageDependency Dependency => dependency;
    }

    [Fact]
    public Task PageScopeSurvivesReuseAndEndsOnEvictionOrWindowClose() => Run(async () => {
        var services = new ServiceCollection();
        services.AddScoped<PageDependency>();
        services.AddTransient<ScopedPageModel>();
        services.AddTransient<ScopedView>();
        services.AddKeyedTransient<ScopedView>("side-view");
        services.AddAvaloniaRouter(b => {
            b.Map("/a/:id").Controller<ScopedPageModel>().Component<ScopedView>()
                .KeyedComponent<ScopedView>("side-view", "side").KeepAlive(CacheMode.ByPath);
            b.Map("/home");
        }, o => o.CacheCapacity = 1, createPageScope: true);
        await using var provider = services.BuildServiceProvider(validateScopes: true);
        var window = await provider.CreateRouterScopeAsync();
        var router = window.Router;
        await router.PreloadAsync("/a/1");
        Assert.True((await router.Push("/a/1")).Succeeded);
        var view = Assert.IsType<ScopedView>(router.GetView());
        var first = Assert.IsType<ScopedPageModel>(view.DataContext);
        Assert.Same(view.Dependency, first.Dependency);
        Assert.Same(view.Dependency, Assert.IsType<ScopedView>(router.GetView(outlet: "side")).Dependency);
        Assert.NotSame(view.Dependency, window.Services.GetRequiredService<PageDependency>());
        Assert.Same(router.History, first.Router.History);
        Assert.Same(router.History, first.History);
        Assert.True((await first.Router.Push("/home")).Succeeded);
        Assert.Equal("/home", router.CurrentRoute.Path);
        Assert.Equal(0, first.Disposals);
        Assert.True((await router.Back()).Succeeded);
        Assert.Same(view, router.GetView());
        Assert.True((await router.Push("/a/2")).Succeeded);
        var second = Assert.IsType<ScopedPageModel>(router.GetView()?.DataContext);
        Assert.NotSame(first.Dependency, second.Dependency);
        Assert.True((await router.Push("/a/3")).Succeeded);
        Assert.Equal(1, first.Disposals);
        Assert.Equal(1, first.Dependency.Disposals);
        Assert.Equal(0, second.Disposals);
        Assert.True((await router.Push("/home")).Succeeded);
        Assert.Equal(1, second.Disposals);
        await window.DisposeAsync();
        Assert.Equal(1, second.Dependency.Disposals);
        Assert.Equal(1, first.Disposals);
    });

    public sealed class KeyedPageModel([FromKeyedServices("app")] IRouter router, [FromKeyedServices("app")] IRouterHistory history, PageDependency dependency) {
        public IRouterHistory History => history;
        public IRouter Router => router;
        public PageDependency Dependency => dependency;
    }

    [Fact]
    public Task KeyedPageScopeDisposesFailedPreloadAndRejectedPage() => Run(async () => {
        var dependencies = new List<PageDependency>();
        var services = new ServiceCollection();
        services.AddScoped(_ => {
            var resource = new PageDependency();
            dependencies.Add(resource);
            return resource;
        });
        services.AddTransient<ScopedView>();
        services.AddTransient<KeyedPageModel>();
        services.AddKeyedAvaloniaRouter("app", b => {
            b.Map("/bad").Controller<ScopedPageModel>().Component<ScopedView>();
            b.Map("/ok").Controller<KeyedPageModel>().Component<ScopedView>();
        }, createPageScope: true);
        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var window = await provider.CreateRouterScopeAsync("app");
        var router = window.Router;
        await Assert.ThrowsAsync<InvalidOperationException>(() => router.PreloadAsync("/bad"));
        Assert.Equal(1, Assert.Single(dependencies).Disposals);
        using (router.BeforeResolve((_, _) => NavigationGuard.Cancel()))
            Assert.Equal(NavigationStatus.Cancelled, (await router.Push("/ok")).Status);
        Assert.Equal(1, dependencies[1].Disposals);
        Assert.True((await router.Push("/ok")).Succeeded);
        var model = Assert.IsType<KeyedPageModel>(router.GetView()?.DataContext);
        Assert.Same(router.History, model.Router.History);
        Assert.Same(router.History, model.History);
        Assert.Same(dependencies[2], model.Dependency);
        Assert.Equal(0, model.Dependency.Disposals);
    });

    [Fact]
    public Task PageScopeIsCleanedUpWhenPreloadingIsCancelled() => Run(async () => {
        var services = new ServiceCollection();
        PageDependency? created = null;
        services.AddScoped(_ => created = new PageDependency());
        services.AddTransient<ScopedView>();
        services.AddAvaloniaRouter(b => b.Map("/wait").ControllerAsync(async ctx => {
            await Task.Delay(Timeout.Infinite, ctx.CancellationToken);
            return new object();
        }).Component<ScopedView>(), _ => { }, createPageScope: true);
        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var window = await provider.CreateRouterScopeAsync();
        using var cts = new CancellationTokenSource();
        var task = window.Router.PreloadAsync("/wait", cts.Token);
        Assert.NotNull(created);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        Assert.Equal(1, created.Disposals);
    });
}
