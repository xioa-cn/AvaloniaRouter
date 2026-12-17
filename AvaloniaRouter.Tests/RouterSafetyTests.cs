using System.Diagnostics;
using Avalonia.Controls;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AvaloniaRouter.Tests;

public sealed class RouterSafetyTests {
    private sealed record InvalidAddress(string Path, string Querry);

    [Fact]
    public async Task ObjectAddressUsesTheSameFieldRulesAsTheGenerator() {
        await using var router = Router.Create(b => b.Map("/items/:id").Name("Item"));
        IRouteNavigator navigator = router;
        var target = new { NaMe = "Item", PaRaMs = new { id = 42 }, QUERY = new { tag = "a" } };
        Assert.Equal("/items/42?tag=a", navigator.Resolve(target).FullPath);
        Assert.True((await navigator.Push(target)).Succeeded);
        Assert.Contains("Querry", Assert.Throws<ArgumentException>(() =>
            navigator.Resolve(new InvalidAddress("/items/2", "x"))).Message);
    }

    [Fact]
    public async Task StaticBucketsPreservePriorityThroughRemovalAndAliases() {
        await using var router = Router.Create(b => {
            b.Map("/:group/:id").Name("Dynamic");
            b.Map("/Team").Alias("/部门").Children(c => c.Map(":id").Name("Member"));
            b.Map("/Team/new").Sensitive().Name("New");
            b.Map("/:rest(.*)*").Name("Fallback");
        });
        IRouteTable table = router;
        Assert.Equal("New", router.Resolve("/Team/new").Name);
        Assert.Equal("Member", router.Resolve("/TEAM/new").Name);
        Assert.Equal("Member", router.Resolve("/部门/new").Name);
        Assert.Equal("Dynamic", router.Resolve(new RouteLocation {
            Name = "Dynamic", Params = { ["group"] = "Team", ["id"] = "new" }
        }).Name);
        await table.RemoveRouteAsync("New");
        Assert.Equal("Member", router.Resolve("/Team/new").Name);
        Assert.Equal("Dynamic", router.Resolve("/other/new").Name);
        Assert.Equal("Fallback", router.Resolve("/a/b/c").Name);
    }

    [Fact]
    public async Task RegexTimeoutKeepsThePreviousPageAndReportsTheCause() {
        await using var router = Router.Create(b => {
            b.Map("/ok");
            b.Map("/test/:key((a+)+)");
        });
        await router.Push("/ok");
        Exception? failure = null;
        router.OnError(error => failure = error);
        var result = await router.Push("/test/" + new string('a', 100) + "!");
        Assert.Equal(NavigationStatus.MatchTimeout, result.Status);
        Assert.IsType<System.Text.RegularExpressions.RegexMatchTimeoutException>(result.Error);
        Assert.Same(failure, result.Error);
        Assert.Equal("/ok", router.CurrentRoute.Path);
        Assert.Equal(1, router.History.Count);
    }

    [Fact]
    public async Task ExactRecordAndFullAddressCanBeCheckedSeparately() {
        await using var router = Router.Create(b =>
            b.Map("/p/:id").Alias("/alias/:id").Children(c => c.Map("details")));
        using var link = router.UseLink("/p/1?tab=a#top");
        await router.Push("/p/1?tab=a#top");
        Assert.True(link.IsExactLocation);
        foreach (var path in new[] { "/p/1?tab=b#top", "/p/1?tab=a", "/alias/1?tab=a#top" }) {
            await router.Push(path);
            Assert.True(link.IsExactActive);
            Assert.False(link.IsExactLocation);
        }
        await router.Push("/p/1/details");
        Assert.True(link.IsActive);
        Assert.False(link.IsExactActive);
        Assert.False(link.IsExactLocation);
    }

    [Fact]
    public async Task InvalidConfigurationCannotReplaceThePublishedTable() {
        await using var router = Router.Create(b => b.Map("/ok").Name("Home"));
        var invalid = new RouteRecord {
            Path = "/bad", Name = "Home", Component = typeof(Border),
            Components = { ["default"] = typeof(Button) }
        };
        Assert.Throws<ArgumentException>(() => Router.Create(new RouterOptions { Routes = [invalid] }));
        Assert.Throws<ArgumentException>(() => router.AddRoute(invalid));
        Assert.Throws<ArgumentException>(() => router.AddRoute(b => b.Map("/bad").Controller<object>()));
        Assert.Equal("/ok", router.Resolve(new RouteLocation { Name = "Home" }).Path);
        Assert.Equal(0, router.RoutesVersion);
    }

    [Fact]
    public async Task CommitRejectsReentrySynchronouslyAndIsolatesObservers() {
        await using var router = Router.Create(routes => {
            routes.Map("/one");
            routes.Map("/two");
        });
        var errors = new List<Exception>();
        router.OnError(errors.Add);
        var observed = false;
        router.PropertyChanged += (_, args) => {
            if (args.PropertyName == nameof(IRouter.CurrentRoute) && router.CurrentRoute.Path == "/one")
                _ = router.PushAsync("/two");
        };
        router.PropertyChanged += (_, args) => {
            if (args.PropertyName == nameof(IRouter.CurrentRoute)) observed = true;
        };
        Assert.True((await router.Push("/one")).Succeeded);
        Assert.True(observed);
        Assert.Contains("重入", Assert.IsType<InvalidOperationException>(Assert.Single(errors)).Message);
        Assert.Equal("/one", router.CurrentRoute.Path);
        Assert.Equal(1, router.History.Count);
        Assert.True((await router.Push("/two")).Succeeded);
    }

    [Fact]
    public async Task SupersedingNavigationCancelsGuardWorkAndKeepsOrder() {
        var order = new List<string>();
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken first = default;
        await using var router = Router.Create(routes => {
            routes.Map("/edit")
                .BeforeEnter((_, _) => { order.Add("普通"); return NavigationGuard.Allow(); })
                .BeforeEnter((_, _, token) => {
                    Assert.Equal(first, token);
                    order.Add("可取消");
                    return Task.FromResult(NavigationGuard.Allow());
                });
            routes.Map("/home");
        });
        router.BeforeEach((to, _, token) => {
            if (to.Path == "/edit") first = token;
            return Task.FromResult(NavigationGuard.Allow());
        });
        router.BeforeResolve(async (to, _, token) => {
            if (to.Path != "/edit") return NavigationGuard.Allow();
            Assert.Equal(first, token);
            try { await Task.Delay(Timeout.Infinite, token); }
            finally { closed.TrySetResult(); }
            return NavigationGuard.Allow();
        });
        var pending = router.Push("/edit");
        Assert.True(first.CanBeCanceled);
        Assert.True((await router.Push("/home")).Succeeded);
        Assert.Equal(NavigationStatus.Superseded, (await pending).Status);
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.True(first.IsCancellationRequested);
        Assert.Equal(["普通", "可取消"], order);
    }

    [Fact]
    public async Task RoutesAreIsolatedAndOldSnapshotsStayReadOnly() {
        var builder = new RouteBuilder();
        var registration = builder.Map("/p").Name("P").Alias("/old").Title("原始")
            .Children(c => c.Map("item").Name("Item"));
        var options = new RouterOptions { Routes = builder.Build() };
        await using var a = Router.Create(options);
        await using var b = Router.Create(options);
        registration.Title("改写").BeforeEnter((_, _) => NavigationGuard.Cancel());
        options.Routes[0].Alias[0] = "/changed";
        options.Routes[0].Children.Clear();
        var old = a.GetRoutes().Single(r => r.Name == "P");
        Assert.Equal("原始", old.Meta.Title);
        Assert.Empty(old.BeforeEnterGuards);
        Assert.Equal("Item", Assert.Single(old.Children).Name);
        Assert.Throws<NotSupportedException>(() => ((IDictionary<string, object?>)old.Meta)["Title"] = "改写");
        Assert.Throws<NotSupportedException>(() => ((IList<RouteRecordSnapshot>)old.Children).Clear());
        Assert.Throws<NotSupportedException>(() => ((IList<string>)old.Alias)[0] = "/change");
        Assert.Same(old, a.Resolve("/old").Matched[0]);
        Assert.True((await a.Push("/old/item")).Succeeded);
        Assert.Equal(0, b.History.Count);
        await a.RemoveRouteAsync("Item");
        Assert.Empty(Assert.Single(a.GetRoutes()).Children);
        Assert.Single(old.Children);
        Assert.True((await b.Push("/old/item")).Succeeded);
        Assert.Equal("原始", b.CurrentRoute.Meta.Title);
        Assert.NotSame(a.GetRoutes()[0], b.GetRoutes().Single(r => r.Name == "P"));
    }

    [Fact]
    public async Task CommandExceptionsReachTraceWhenNoSubscriberExists() {
        var router = Router.Create(b => b.Map("/"));
        await router.DisposeAsync();
        using var output = new StringWriter();
        using var listener = new TextWriterTraceListener(output);
        Trace.Listeners.Add(listener);
        try {
            router.PushCommand.Execute("/");
            listener.Flush();
            Assert.Contains(nameof(ObjectDisposedException), output.ToString());
        }
        finally { Trace.Listeners.Remove(listener); }
    }

    [Fact]
    public async Task MatcherReportsChineseErrors() {
        await using var router = Router.Create(b => b.Map("/valid"));
        Assert.Contains("路径", Assert.Throws<KeyNotFoundException>(() => router.Resolve("/bad")).Message);
        Assert.Contains("找不到", Assert.Throws<KeyNotFoundException>(() => router.Resolve(new RouteLocation { Name = "Missing" })).Message);
        Assert.Contains("重复", Assert.Throws<ArgumentException>(() => Router.Create(b => {
            b.Map("/a").Name("A");
            b.Map("/b").Name("A");
        })).Message);
    }
}

public sealed partial class ControlTests {
    private sealed class ReentrantModel(IRouter router) : IRouteEnter, IRouteUpdate {
        private int _id;
        [RouteParam("id")]
        public int Id {
            get => _id;
            set {
                _id = value;
                if (value == 3) _ = router.PushAsync("/other");
            }
        }
        public void OnRouteEnter(RouteContext route) => _ = router.PushAsync("/other");
        public void OnRouteUpdate(RouteContext route) => _ = router.BackAsync();
    }

    [Fact]
    public Task ReentryInLifecycleIsReportedWhileSetterReentryRollsBack() => Run(async () => {
        await using var router = Router.Create(routes => {
            routes.Map("/test/:id").Controller(() => new ReentrantModel(RouterHooks.UseRouter())).Component<Border>();
            routes.Map("/other");
        });
        var errors = new List<Exception>();
        router.OnError(errors.Add);
        Assert.True((await router.Push("/test/1")).Succeeded);
        var vm = Assert.IsType<ReentrantModel>(router.GetView()?.DataContext);
        Assert.True((await router.Push("/test/2")).Succeeded);
        Assert.Equal(2, errors.Count);
        Assert.All(errors, error => Assert.IsType<InvalidOperationException>(error));
        var result = await router.Push("/test/3");
        Assert.Equal(NavigationStatus.Error, result.Status);
        Assert.IsType<InvalidOperationException>(result.Error!.GetBaseException());
        Assert.Same(result.Error, errors.Last());
        Assert.Equal(2, vm.Id);
        Assert.Equal("/test/2", router.CurrentRoute.Path);
        Assert.Equal(2, router.History.Count);
    });

    private sealed class ThrowingModel : IDisposable {
        public void Dispose() => throw new InvalidOperationException("模拟模型释放失败");
    }

    [Fact]
    public Task CleanupContinuesAcrossObjectsAndPagesAfterFailure() => Run(async () => {
        var view = new DisposableView();
        var other = new RegisteredModel();
        await using var router = Router.Create(routes => {
            routes.Map("/fault").Controller(() => new ThrowingModel()).Component(() => view);
            routes.Map("/next").Controller(() => other).Component<Border>();
        });
        var errors = new List<Exception>();
        router.OnError(errors.Add);
        await router.PreloadAsync("/fault");
        await router.PreloadAsync("/next");
        await router.ClearRoutesAsync();
        var failure = Assert.IsType<AggregateException>(Assert.Single(errors));
        Assert.Equal("模拟模型释放失败", Assert.Single(failure.Flatten().InnerExceptions).Message);
        Assert.Equal(1, view.Disposals);
        Assert.Equal(1, other.Disposals);
        Assert.Equal(0, router.Cache.Count);
    });

    [Fact]
    public Task VersionObserverCanWaitForTheCleanupThatTriggeredIt() => Run(async () => {
        var delayed = new DelayedModel();
        await using var router = Router.Create(routes =>
            routes.Map("/temp").Controller(() => delayed).Component<Border>());
        await router.PreloadAsync("/temp");
        Task? cleanup = null;
        router.PropertyChanged += (_, e) => {
            if (e.PropertyName == nameof(IRouter.RoutesVersion)) cleanup = router.WaitForRouteCleanupAsync();
        };
        router.ClearRoutes();
        var waiting = cleanup is { IsCompleted: false };
        delayed.Gate.TrySetResult();
        Assert.True(waiting);
        await cleanup!.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(1, delayed.Disposals);
    });

    private sealed record ProductCode(string Value);

    [Fact]
    public Task ContainerAppliesBindingOptionsToModelAndManualReads() => Run(async () => {
        var services = new ServiceCollection();
        services.AddSingleton(new RouteBindingOptions { UseInitialValueOnConversionError = true }
            .AddConverter(text => new ProductCode("P-" + text)));
        services.AddAvaloniaRouter(b => b.Map("/item").Controller(() => new ConvertedModel()).Component<Border>());
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var router = scope.ServiceProvider.GetRequiredService<IRouter>();
        Assert.True((await router.Push("/item?code=42&count=bad")).Succeeded);
        var vm = Assert.IsType<ConvertedModel>(router.GetView()?.DataContext);
        Assert.Equal(5, vm.Count);
        Assert.Equal(new ProductCode("P-42"), Assert.Single(vm.Codes));
        Assert.Equal(vm.Codes[0], router.CurrentRoute.GetQuery<ProductCode>("code"));
    });

    private sealed class ConvertedModel {
        [RouteParam("day")] public DateOnly Day { get; set; }
        [RouteQuery("duration")] public TimeSpan Duration { get; set; }
        [RouteQuery("start")] public TimeOnly? Start { get; set; }
        [RouteQuery("price")] public decimal[] Prices { get; set; } = [];
        [RouteQuery("url")] public Uri? Url { get; set; }
        [RouteQuery("code")] public ProductCode[] Codes { get; set; } = [];
        [RouteQuery("count")] public int Count { get; set; } = 5;
    }

    [Fact]
    public Task ParameterConvertersArePerRouterAndSupportStrictOrTolerantBinding() => Run(async () => {
        var builder = new RouteBuilder();
        builder.Map("/items/:day").Controller(() => new ConvertedModel()).Component<Border>();
        var binding = new RouteBindingOptions { UseInitialValueOnConversionError = true }
            .AddConverter(text => new ProductCode(text.ToUpperInvariant()));
        await using var router = Router.Create(new RouterOptions { Routes = builder.Build(), Binding = binding });
        binding.AddConverter(text => new ProductCode("changed"));
        const string path = "/items/2026-12-17?duration=01:02:03&start=12:15&price=2.3&price=4.5&url=https%3A%2F%2Fexample.org&code=ab&code=cd&count=7";
        Assert.True((await router.Push(path)).Succeeded);
        var vm = Assert.IsType<ConvertedModel>(router.GetView()?.DataContext);
        Assert.Equal(new DateOnly(2026, 12, 17), vm.Day);
        Assert.Equal(vm.Day, router.CurrentRoute.GetParam<DateOnly>("day"));
        Assert.Equal(new TimeOnly(12, 15), vm.Start);
        Assert.Equal(new TimeSpan(1, 2, 3), vm.Duration);
        Assert.Equal([2.3m, 4.5m], vm.Prices);
        Assert.Equal(4.5m, router.CurrentRoute.GetQuery<decimal>("price"));
        Assert.Equal("example.org", vm.Url?.Host);
        Assert.Equal([new ProductCode("AB"), new ProductCode("CD")], vm.Codes);
        Assert.Equal(vm.Codes[1], router.CurrentRoute.GetQuery<ProductCode>("code"));
        Assert.True((await router.Push("/items/bad?count=NaN")).Succeeded);
        Assert.Equal(5, vm.Count);
        Assert.Equal(default, vm.Day);
        Assert.Equal(-1, router.CurrentRoute.GetQuery("count", -1));

        await using var strict = Router.Create(new RouterOptions { Routes = builder.Build() });
        Assert.Equal(NavigationStatus.Error, (await strict.Push("/items/bad")).Status);
        Assert.Empty(strict.CurrentRoute.Matched);
        Assert.Null(strict.Resolve(path).GetQuery<ProductCode>("code"));
    });

    private sealed class TokenGuardModel : IBeforeRouteEnter, IBeforeRouteLeave, IBeforeRouteUpdate {
        public List<string> Calls { get; } = [];
        public TokenGuardModel() {
            RouterHooks.OnBeforeRouteLeave((_, _, token) => Record("局部离开", token));
            RouterHooks.OnBeforeRouteUpdate((_, _, token) => Record("局部更新", token));
        }
        private Task<NavigationGuardResult> Record(string phase, CancellationToken token) {
            Assert.True(token.CanBeCanceled);
            Calls.Add(phase);
            return Task.FromResult(NavigationGuard.Allow());
        }
        public Task<NavigationGuardResult> BeforeRouteEnterAsync(RouteContext to, RouteContext from,
            CancellationToken cancellationToken) => Record("进入", cancellationToken);
        public Task<NavigationGuardResult> BeforeRouteLeaveAsync(RouteContext to, RouteContext from,
            CancellationToken cancellationToken) => Record("离开", cancellationToken);
        public Task<NavigationGuardResult> BeforeRouteUpdateAsync(RouteContext to, RouteContext from,
            CancellationToken cancellationToken) => Record("更新", cancellationToken);
    }

    [Fact]
    public Task InterfacesAndLocalGuardsReceiveTokens() => Run(async () => {
        await using var router = Router.Create(routes => {
            routes.Map("/a").Controller(() => new TokenGuardModel()).Component<Border>();
            routes.Map("/b").Component<Border>();
        });
        Assert.True((await router.Push("/a")).Succeeded);
        var vm = Assert.IsType<TokenGuardModel>(router.GetView()?.DataContext);
        Assert.True((await router.Push("/a?x=1")).Succeeded);
        Assert.True((await router.Push("/b")).Succeeded);
        Assert.Equal(["进入", "更新", "局部更新", "离开", "局部离开"], vm.Calls);
    });

    private sealed class DelayedModel : IAsyncDisposable {
        public TaskCompletionSource Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Disposals { get; private set; }
        public async ValueTask DisposeAsync() {
            await Gate.Task;
            Disposals++;
        }
    }

    [Fact]
    public Task RouteChangesCanWaitForAllEvictions() => Run(async () => {
        await using var router = Router.Create(_ => { });
        foreach (var action in new[] { "remove", "clear", "replace", "handle" }) {
            var vm = new DelayedModel();
            var handle = router.AddRoute(b => b.Map("/temp").Name("Temp").Controller(() => vm).Component<Border>());
            await router.PreloadAsync("/temp");
            if (action == "handle") handle.Dispose();
            Task cleanup = action switch {
                "remove" => router.RemoveRouteAsync("Temp"),
                "clear" => router.ClearRoutesAsync(),
                "replace" => router.AddRouteAsync(b => b.Map("/new").Name("Temp")),
                _ => router.WaitForRouteCleanupAsync()
            };
            var wasPending = !cleanup.IsCompleted;
            vm.Gate.TrySetResult();
            await cleanup.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.True(wasPending);
            Assert.Equal(1, vm.Disposals);
            Assert.Equal(0, router.Cache.Count);
        }
    });

    [Fact]
    public Task DisposalJoinsNavigationPreloadAndRemovedPageCleanup() => Run(async () => {
        var navigation = new DelayedModel();
        var preload = new DelayedModel();
        var removed = new DelayedModel();
        var router = Router.Create(routes => {
            routes.Map("/active").Component<Border>();
            routes.Map("/removed").Name("Removed").Controller(() => removed).Component<Border>();
            routes.Map("/preload").ControllerAsync(async context => {
                try { await Task.Delay(Timeout.Infinite, context.CancellationToken); }
                catch (OperationCanceledException) { }
                return preload;
            }).Component<Border>();
            routes.Map("/navigation").Controller(() => navigation).Component<Border>();
        });
        await router.Push("/active");
        await router.PreloadAsync("/removed");
        router.RemoveRoute("Removed");
        router.BeforeResolve(async (_, _, token) => {
            await Task.Delay(Timeout.Infinite, token);
            return NavigationGuard.Allow();
        });
        var preparing = router.PreloadAsync("/preload");
        var navigating = router.Push("/navigation");
        var shutdown = router.DisposeAsync().AsTask();
        var repeated = router.DisposeAsync().AsTask();
        Assert.False(shutdown.IsCompleted);
        Assert.False(repeated.IsCompleted);
        removed.Gate.TrySetResult();
        await router.WaitForRouteCleanupAsync();
        Assert.False(shutdown.IsCompleted);
        navigation.Gate.TrySetResult();
        Assert.False((await navigating).Succeeded);
        Assert.False(shutdown.IsCompleted);
        preload.Gate.TrySetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => preparing);
        await Task.WhenAll(shutdown, repeated).WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(1, navigation.Disposals);
        Assert.Equal(1, removed.Disposals);
        Assert.Equal(1, preload.Disposals);
        Assert.Null(router.GetView());
        Assert.Empty(router.CurrentRoute.Matched);
        Assert.Equal("", router.CurrentRoute.Path);
        Assert.False(router.IsNavigating);
    });
}
