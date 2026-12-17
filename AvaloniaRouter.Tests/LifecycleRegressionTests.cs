using AvaloniaRouter.Generated;
using Avalonia.Controls;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AvaloniaRouter.Tests;

public sealed partial class ControlTests {
    [Fact]
    public Task GeneratedRouteSupportsModulesGuardsTransitionsAndOutlets() => Run(async () => {
        await using var router = Router.Create(b => b.MapGenerated());
        var record = router.Resolve("/Alias/").Matched.Single();
        Assert.Equal("Configured", record.Name);
        Assert.Equal(2, record.CacheRule?.Quota);
        Assert.Equal(TimeSpan.FromMinutes(2), record.CacheRule?.TimeToLive);
        Assert.IsType<GeneratedTransition>(record.Transition);
        Assert.IsType<GeneratedTransition>(record.LeaveTransition);
        Assert.Throws<KeyNotFoundException>(() => router.Resolve("/generated/"));
        Assert.Throws<KeyNotFoundException>(() => router.Resolve("/Generated"));
        Assert.Equal("/Generated/", router.Resolve(Routes.Configured()).Path);
        Assert.True((await router.PushAsync(Routes.Configured())).Succeeded);
        var model = Assert.IsType<GeneratedModel>(router.GetView()?.DataContext);
        Assert.True(model.Checked);
        Assert.Null(Assert.IsType<Border>(router.GetView(outlet: "tools")).DataContext);
        Assert.IsType<ExplicitModel>(router.GetView(outlet: "independent")?.DataContext);
    });

    [Fact]
    public Task ExpiredEntryCannotEvictAnOlderLivePageDuringCommit() => Run(async () => {
        var clock = new TestClock();
        var builder = new RouteBuilder();
        builder.Map("/live").Component<DisposableView>().KeepAlive();
        builder.Map("/short").Component<DisposableView>().KeepAlive().Cache(new(TimeSpan.FromSeconds(1)));
        builder.Map("/new").Component<DisposableView>().KeepAlive();
        builder.Map("/end");
        await using var router = Router.Create(new RouterOptions {
            Routes = builder.Build(), CacheCapacity = 2, TimeProvider = clock
        });
        await router.PushAsync("/live");
        await router.PushAsync("/short");
        var expired = Assert.IsType<DisposableView>(router.GetView());
        await router.PushAsync("/new");
        router.BeforeResolve((_, _) => {
            clock.Now = 1500;
            return NavigationGuard.Allow();
        });
        await router.PushAsync("/end");
        Assert.Equal(1, expired.Disposals);
        Assert.True(router.Cache.Contains("/live"));
        Assert.True(router.Cache.Contains("/new"));
    });

    [Fact]
    public Task MessageResourcesCanOverrideOneErrorAndFallBackForOthers() => Run(async () => {
        var previous = RouterMessages.Translate;
        try {
            RouterMessages.Translate = (key, _) => key == RouterMessage.UnknownPath ? "Missing {0}" : null;
            await using var router = Router.Create(b => b.Map("/"));
            Assert.Equal("Missing /absent", (await router.PushAsync("/absent")).Error?.Message);
            Assert.Contains("父路由", RouterMessages.Format(RouterMessage.MissingParent, "Home"));
        }
        finally { RouterMessages.Translate = previous; }
    });

    private sealed record Selection(int Id);

    [Fact]
    public Task PreparedStateUsesValueEqualityAndReleasesIncompatiblePages() => Run(async () => {
        var views = new List<DisposableView>();
        await using var router = Router.Create(b => {
            b.Map("/other");
            b.Map("/a").Component(() => {
                var view = new DisposableView();
                views.Add(view);
                return view;
            });
        });
        await router.PreloadAsync(new RouteLocation { Path = "/a", State = new Selection(2) });
        await router.PushAsync(new RouteLocation { Path = "/a", State = new Selection(2) });
        Assert.Same(Assert.Single(views), router.GetView());
        await router.PushAsync("/other");
        await router.PreloadAsync(new RouteLocation { Path = "/a", State = new Selection(3) });
        await router.PushAsync("/a");
        Assert.Equal(1, views[1].Disposals);
        Assert.Equal(0, router.Cache.Count);
    });

    [Fact]
    public Task FailingPreloadDoesNotConsumeNavigationRetryBudget() => Run(async () => {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        await using var router = Router.Create(b => b.Map("/").ComponentAsync(async _ => {
            await gate.Task;
            if (++calls < 4) throw new IOException();
            return new Border();
        }).RetryLoad(1));
        var warmup = router.PreloadAsync("/");
        var navigation = router.PushAsync("/");
        gate.SetResult();
        await Assert.ThrowsAsync<IOException>(() => warmup);
        Assert.True((await navigation).Succeeded);
        Assert.Equal(4, calls);
    });

    [Fact]
    public Task IdleTimerReleasesAndWarmupSkipsUnselectedRoutes() => Run(async () => {
        var evicted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        DisposableView? view = null;
        var services = new ServiceCollection();
        services.AddAvaloniaRouter(b => {
            b.Map("/warm/:id").Name("Warm").Component(() => view = new DisposableView())
                .Cache(new(TimeSpan.FromMilliseconds(80)));
            b.Map("/cold").Component<Border>();
        }, options => options.WarmupTarget = r => r.Name == "Warm" ? new RouteLocation { Path = "/warm/7" } : null);
        await using var provider = services.BuildServiceProvider();
        await using var window = await provider.CreateRouterScopeAsync(preload: true);
        Assert.Equal(0, window.Router.History.Count);
        Assert.NotNull(view);
        window.Router.Cache.Changed += change => {
            if (change.Kind == RouteCacheEventKind.Expired) evicted.TrySetResult();
        };
        await evicted.Task.WaitAsync(TimeSpan.FromSeconds(4));
        await window.Router.WaitForRouteCleanupAsync();
        Assert.Equal(1, view.Disposals);
    });

    [Fact]
    public Task PageGuardsAppendAndSingleSettingsRejectDuplicates() => Run(async () => {
        var calls = new List<int>();
        Task<NavigationGuardResult> Step(int step) {
            calls.Add(step);
            return Task.FromResult(step == 2 ? NavigationGuard.Cancel() : NavigationGuard.Allow());
        }
        await using var router = Router.Create(b => {
            var route = b.Map("/").Component<Border>().BeforePageEnter(_ => Step(1))
                .BeforePageEnter(_ => Step(2)).BeforePageEnter(_ => Step(3));
            Assert.Throws<InvalidOperationException>(() => route.RetryLoad(0).RetryLoad(1));
            Assert.Throws<InvalidOperationException>(() => route.Pending(_ => new Border()).Pending(_ => new Border()));
            Assert.Throws<InvalidOperationException>(() => route.ErrorView(_ => new Border()).ErrorView(_ => new Border()));
        });
        Assert.Equal(NavigationStatus.Cancelled, (await router.PushAsync("/")).Status);
        Assert.Equal([1, 2], calls);
    });

    public sealed class TestHistory : IRouterHistory, IDisposable {
        private readonly MemoryHistory _history = new();
        public int Count => _history.Count;
        public int Index => _history.Index;
        public int Disposals { get; private set; }
        public void Dispose() => Disposals++;
        public RouteLocation? At(int delta) => _history.At(delta);
        public void Commit(RouteContext route, bool replace, int? delta) => _history.Commit(route, replace, delta);
    }

    public sealed class HistoryPage(IRouterHistory history) : UserControl {
        public IRouterHistory History => history;
    }

    [Fact]
    public Task PageCannotDisposeWindowHistoryOrConstructAnotherRouter() => Run(async () => {
        var history = new TestHistory();
        int configurations = 0;
        var services = new ServiceCollection();
        services.AddTransient<HistoryPage>();
        services.AddScoped<IRouterHistory>(_ => history);
        services.AddAvaloniaRouter(b => {
            configurations++;
            b.Map("/page").Component<HistoryPage>();
            b.Map("/home");
        }, _ => { }, createPageScope: true);
        services.AddKeyedAvaloniaRouter("tools", b => b.Map("/page").Component<HistoryPage>(), createPageScope: true);
        await using var provider = services.BuildServiceProvider();
        await using (var window = await provider.CreateRouterScopeAsync()) {
            await window.Router.PushAsync("/page");
            Assert.Equal(1, Assert.IsType<HistoryPage>(window.Router.GetView()).History.Count);
            await window.Router.PushAsync("/home");
            Assert.Equal(0, history.Disposals);
            var tools = window.Services.GetRequiredKeyedService<IRouter>("tools");
            Assert.Contains("tools", (await tools.PushAsync("/page")).Error?.Message);
            Assert.Equal(1, configurations);
        }
        Assert.Equal(1, history.Disposals);
    });
}
