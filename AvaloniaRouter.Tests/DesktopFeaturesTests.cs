using System.Diagnostics;
using System.Diagnostics.Metrics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Xunit;

namespace AvaloniaRouter.Tests;

public sealed class NavigationFeatureTests {
    [Fact]
    public async Task HistoryAutoSavePreservesStateWithExplicitCodecAndCanResume() {
        var snapshots = new List<HistorySnapshot>();
        var codec = new HistoryStateCodec(value => (string)value, text => text);
        var options = new RouterOptions { Routes = [new() { Path = "/:id" }] };
        await using var router = Router.Create(options);
        await using (router.AutoSaveHistory(async snapshot => { await Task.Yield(); snapshots.Add(snapshot); }, codec)) {
            await router.Push(new RouteLocation { Path = "/a", State = "草稿" });
            await router.Push("/b");
            await router.Back();
        }
        Assert.Equal([0, 1, 0], snapshots.Select(x => x.Index));
        using var stream = new MemoryStream();
        await snapshots[^1].SaveAsync(stream);
        stream.Position = 0;
        var loaded = await HistoryPersistence.LoadAsync(stream);
        Assert.Null(loaded.Entries()[0].State);
        Assert.Equal("草稿", loaded.Entries(codec)[0].State);
        options.History = MemoryHistory.Restore(loaded, codec);
        await using var next = Router.Create(options);
        Assert.Equal("草稿", (await next.ResumeAsync("/home")).Route.State);
        Assert.True(next.CanGoForward);
        Assert.Equal("/b", (await next.Forward()).Route.Path);
        Assert.Throws<InvalidDataException>(() => (loaded with { States = [] }).Entries(codec));
    }

    [Fact]
    public async Task DiagnosticsAndCustomLinkActivationObserveRealNavigation() {
        var spans = new System.Collections.Concurrent.ConcurrentBag<string>();
        using var listener = new ActivityListener {
            ShouldListenTo = source => source.Name == RouterDiagnostics.Name,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activity => spans.Add(activity.OperationName)
        };
        ActivitySource.AddActivityListener(listener);
        var metrics = new System.Collections.Concurrent.ConcurrentBag<string>();
        using var meter = new MeterListener();
        meter.InstrumentPublished = (instrument, subscriber) => {
            if (instrument.Meter.Name == RouterDiagnostics.Name) subscriber.EnableMeasurementEvents(instrument);
        };
        meter.SetMeasurementEventCallback<double>((instrument, _, _, _) => metrics.Add(instrument.Name));
        meter.Start();
        await using var router = Router.Create(b => b.Map("/area/:page"));
        router.BeforeEach((_, _) => NavigationGuard.Allow());
        await router.Push("/area/first?tab=x");
        using var link = router.UseLink("second?tab=x", (current, target) => current.Query["tab"] == target.Query["tab"]);
        Assert.True(link.IsActive);
        Assert.False(link.IsExactActive);
        Assert.Equal("/area/second?tab=x", (await link.NavigateAsync()).Route.FullPath);
        Assert.Contains("router.navigate", spans);
        Assert.Contains("router.guard", spans);
        Assert.Contains("router.navigation.duration", metrics);
        Assert.Contains("router.guard.duration", metrics);
    }
}

public sealed partial class ControlTests {
    [Fact]
    public Task IndependentDesktopRegionsReleaseTheirOwnBindings() => Run(async () => {
        await using var main = Router.Create(b => {
            b.Map("/home").Component<Button>();
            b.Map("/next").Component<Button>();
        });
        await using var side = Router.Create(b => {
            b.Map("/a").Component<Button>();
            b.Map("/b").Component<Button>();
        });
        var root = new RouterView { PageTransition = null };
        var tools = new RouterView { PageTransition = null };
        var window = new Window { Content = new StackPanel { Children = { root, tools } } };
        using var shell = main.InstallDesktop(window);
        using var region = side.InstallDesktop(tools);
        window.Show();
        try {
            await main.Push("/home");
            await main.Push("/next");
            await side.Push("/a");
            await side.Push("/b");
            window.UpdateLayout();
            Assert.Same(side.GetView(), tools.Content);
            Assert.True(side.GetView()!.Focus());
            window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.Alt);
            window.KeyReleaseQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.Alt);
            Assert.Equal("/a", side.CurrentRoute.Path);
            Assert.Equal("/next", main.CurrentRoute.Path);
            Assert.Same(main.GetView(), root.Content);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task SharedElementTransitionRunsBetweenMountedPages() => Run(async () => {
        var from = new Border { Child = new Border { Name = "Cover", Width = 20, Height = 20 } };
        var to = new Border { Child = new Border { Name = "Cover", Width = 30, Height = 30 } };
        var window = new Window { Content = new StackPanel { Children = { from, to } } };
        window.Show();
        try {
            window.UpdateLayout();
            var transition = new SharedElementTransition { ElementName = "Cover", Duration = TimeSpan.FromMilliseconds(50) };
            await transition.Start(from, to, true, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(3));
            Assert.True(to.IsVisible);
        }
        finally { window.Close(); }
    });

    private sealed class TestClock : TimeProvider {
        public long Now { get; set; }
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => Now;
    }

    [Fact]
    public Task CacheLimitsIncludePreloadsAndExpirationUsesAnInjectableClock() => Run(async () => {
        var clock = new TestClock();
        var builder = new RouteBuilder();
        builder.Map("/p/:id").Name("P").Component<DisposableView>();
        builder.Map("/home");
        await using var router = Router.Create(new RouterOptions {
            Routes = builder.Build(), TimeProvider = clock,
            CachePolicy = r => r.Name == "P" ? new(TimeSpan.FromSeconds(1), 1, CacheMode.ByPath) : null
        });
        var events = new List<RouteCacheEventKind>();
        router.Cache.Changed += e => events.Add(e.Kind);
        await router.Push("/p/1");
        var first = Assert.IsType<DisposableView>(router.GetView());
        await router.Push("/p/2");
        await router.Push("/home");
        Assert.Equal(1, first.Disposals);
        Assert.Contains(RouteCacheEventKind.Quota, events);
        await router.Push("/p/2");
        Assert.Equal(1, router.Cache.Hits);
        Assert.Equal(2, router.Cache.Misses);
        await router.Push("/home");
        clock.Now = 1000;
        Assert.False(router.Cache.Contains("/p/2"));
        await router.Cache.PruneExpiredAsync();
        Assert.Contains(RouteCacheEventKind.Expired, events);
        await router.PreloadAsync("/p/3");
        clock.Now = 2100;
        await router.Push("/p/3");
        Assert.Equal(3, router.Cache.Misses);
    });

    private sealed class TestModule : IRouteViewModule {
        public static Task<Control> LoadAsync(RouteFactoryContext context) => Task.FromResult<Control>(new Border());
    }

    [Fact]
    public Task PendingErrorRetryAndEnterUseActualPageWithoutCommittingFailures() => Run(async () => {
        var attempts = 0;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        RouteLoadError? failure = null;
        RegisteredModel? model = null;
        await using var router = Router.Create(b => {
            b.Map("/home").ComponentModule<TestModule>();
            b.Map("/slow").Controller<RegisteredModel>().ComponentAsync(async _ => {
                await gate.Task;
                if (++attempts < 3) throw new IOException("加载失败");
                return new Button();
            }).Pending(_ => new TextBlock { Text = "等待" })
              .ErrorView(error => { failure = error; return new TextBlock { Text = "重试" }; })
              .RetryLoad(1, shouldRetry: error => error is IOException)
              .BeforePageEnter(ctx => {
                  model = ctx.Controller<RegisteredModel>();
                  return Task.FromResult(NavigationGuard.Allow());
              });
        });
        var outlet = new RouterView { PageTransition = null };
        var window = new Window { Content = outlet };
        router.Install(window);
        window.Show();
        try {
            await router.Push("/home");
            var pending = router.Push("/slow");
            window.UpdateLayout();
            Assert.Equal("等待", Assert.IsType<TextBlock>(outlet.Content).Text);
            Assert.IsType<Border>(router.GetView());
            gate.SetResult();
            Assert.Equal(NavigationStatus.Error, (await pending).Status);
            Assert.Equal(2, attempts);
            Assert.Equal("重试", Assert.IsType<TextBlock>(outlet.Content).Text);
            Assert.Equal("/home", router.CurrentRoute.Path);
            Assert.Equal(1, router.History.Count);
            Assert.NotNull(failure);
            Assert.True((await failure.RetryAsync()).Succeeded);
            Assert.NotNull(model);
            Assert.Same(model, Assert.IsType<Button>(outlet.Content).DataContext);
            Assert.Null(router.NavigationFeedback);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task DesktopSessionRestoresScrollFocusAndTitleAndSupportsNamedButtonTargets() => Run(async () => {
        var outlet = new RouterView { PageTransition = null };
        var window = new Window { Title = "初始", Width = 320, Height = 200, Content = outlet };
        await using var router = Router.Create(b => {
            b.Map("/items").Title("列表").Component(() => new ScrollViewer {
                Content = new StackPanel { Children = {
                    new Button { Name = "First", Content = "一" },
                    new Button { Name = "Second", Content = "二" },
                    new Border { Height = 1400 },
                    new Button { Name = "Bottom", Content = "尾" }
                } }
            });
            b.Map("/other/:id").Name("Other").Title("其他").Component<Button>();
        });
        RouteTransitionContext? change = null;
        outlet.SelectTransition = context => { change = context; return null; };
        using var desktop = router.InstallDesktop(window, new DesktopNavigationOptions {
            DefaultFocus = page => page is ScrollViewer { Content: StackPanel panel } ? panel.Children[0] : page
        });
        window.Show();
        async Task Layout() {
            window.UpdateLayout();
            await Dispatcher.UIThread.InvokeAsync(() => window.UpdateLayout(), DispatcherPriority.Background);
        }
        try {
            await router.Push("/items");
            await Layout();
            Assert.Equal("列表", window.Title);
            var page = Assert.IsType<ScrollViewer>(router.GetView());
            var buttons = Assert.IsType<StackPanel>(page.Content);
            Assert.True(buttons.Children[0].IsFocused);
            var second = Assert.IsType<Button>(buttons.Children[1]);
            second.Focus();
            page.Offset = new Vector(0, 350);
            Router.SetTo(second, new RouteLocation { Name = "Other", Params = { ["id"] = "17" } });
            second.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, second));
            await Layout();
            Assert.Equal("/other/17", router.CurrentRoute.Path);
            Assert.Equal("其他", window.Title);
            window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.Alt);
            window.KeyReleaseQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.Alt);
            await Layout();
            Assert.Equal("/items", router.CurrentRoute.Path);
            Assert.Equal(-1, change?.To.HistoryDelta);
            var restored = Assert.IsType<ScrollViewer>(router.GetView());
            Assert.True(Assert.IsType<StackPanel>(restored.Content).Children[1].IsFocused);
            Assert.Equal(350, restored.Offset.Y);
            await router.Push("/items#Bottom");
            await Layout();
            Assert.True(restored.Offset.Y > 350);
            desktop.Dispose();
            Assert.Equal("初始", window.Title);
        }
        finally { window.Close(); }
    });
}
