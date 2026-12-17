using Avalonia.Controls;
using Avalonia.Threading;
using Xunit;

namespace AvaloniaRouter.Tests;

public sealed class HistoryIdentityTests {
    [Fact]
    public async Task SameAddressKeepsTheSelectedRecordThroughBackForwardAndRestore() {
        var builder = new RouteBuilder();
        builder.Map("/same").Name("first");
        builder.Map("/same").Name("second");
        builder.Map("/home");
        var options = new RouterOptions { Routes = builder.Build() };
        await using var router = Router.Create(options);
        await router.PushAsync("/same");
        await router.PushAsync(new RouteLocation { Name = "second", State = "draft" });
        await router.PushAsync("/home");
        var second = await router.BackAsync();
        Assert.Equal("second", second.Route.Name);
        Assert.Equal("draft", second.Route.State);
        Assert.Equal("first", (await router.BackAsync()).Route.Name);
        Assert.Equal("second", (await router.ForwardAsync()).Route.Name);
        Assert.Equal("second", router.History.Current?.Name);
        var snapshot = router.History.Export();
        Assert.Equal<string?[]>(["first", "second", null], snapshot.Names);
        Assert.Throws<InvalidDataException>(() => (snapshot with { Names = [] }).Entries());
        using var data = new MemoryStream();
        await router.History.SaveAsync(data);
        data.Position = 0;
        options.History = await MemoryHistory.LoadAsync(data);
        await using var next = Router.Create(options);
        Assert.Equal("second", (await next.ResumeAsync("/home")).Route.Name);
        await next.ForwardAsync();
        Assert.Equal("first", (await next.GoAsync(-2)).Route.Name);
        Assert.Equal("second", (await next.GoAsync(1)).Route.Name);
        options.History = MemoryHistory.Restore(new HistorySnapshot(0, ["/same"]));
        await using var legacy = Router.Create(options);
        Assert.Equal("first", (await legacy.ResumeAsync("/home")).Route.Name);
    }

    [Fact]
    public async Task HistoryDoesNotRebuildAliasesOrSilentlySelectAnotherRoute() {
        await using var router = Router.Create(b => {
            b.Map("/users/new").Name("create");
            b.Map("/users/:id").Name("user").Alias("/profile/:id");
            b.Map("/home");
        });
        await router.PushAsync("/profile/22?tab=a&tab=b#notes");
        await router.PushAsync(new RouteLocation { Name = "user", Params = { ["id"] = "new" } });
        await router.PushAsync("/home");
        Assert.Equal("user", (await router.BackAsync()).Route.Name);
        Assert.Equal("/profile/22?tab=a&tab=b#notes", (await router.BackAsync()).Route.FullPath);
        await router.GoAsync(2);
        router.RemoveRoute("user");
        Assert.Equal(NavigationStatus.NotFound, (await router.BackAsync()).Status);
        router.AddRoute(new RouteRecord { Name = "user", Path = "/other/:id" });
        Assert.Equal(NavigationStatus.NotFound, (await router.BackAsync()).Status);
        Assert.Equal(2, router.History.Index);
        Assert.Equal("/home", router.CurrentRoute.Path);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnonymousDefaultPageRetainsNamedAncestorAcrossHistory(bool nested) {
        var builder = new RouteBuilder();
        builder.Map("/same").Name("first").Children(c => c.Map(""));
        builder.Map("/same").Name("second").Children(c => {
            var page = c.Map("/");
            if (nested) page.Children(next => next.Map(""));
        });
        builder.Map("/home");
        var options = new RouterOptions { Routes = builder.Build() };
        await using var router = Router.Create(options);
        var initial = await router.PushAsync(new RouteLocation { Name = "second", Query = { ["q"] = "1" }, Hash = "info" });
        Assert.True(initial.Succeeded);
        Assert.Null(initial.Route.Name);
        Assert.Equal("second", initial.Route.Matched[0].Name);
        Assert.Equal("second", router.History.Current?.Name);
        var exported = router.History.Export();
        Assert.Equal<string[]>(nested ? ["", ""] : [""], exported.DescendantPaths![0]);
        exported.DescendantPaths[0]![0] = "changed";
        Assert.Throws<InvalidDataException>(() => router.History.RestorePositions(exported));
        await router.PushAsync("/home");
        var result = await router.BackAsync();
        Assert.True(result.Succeeded);
        Assert.Equal("second", result.Route.Matched[0].Name);
        Assert.Equal(nested ? 3 : 2, result.Route.Matched.Count);
        Assert.Null(result.Route.Name);
        Assert.Equal("/same?q=1#info", result.Route.FullPath);
        using var stream = new MemoryStream();
        await router.History.SaveAsync(stream);
        stream.Position = 0;
        options.History = await MemoryHistory.LoadAsync(stream);
        await using var restored = Router.Create(options);
        Assert.Equal("second", (await restored.ResumeAsync("/home")).Route.Matched[0].Name);
        await restored.ForwardAsync();
        restored.AddRoute(new RouteRecord { Name = "second", Path = "/same" });
        Assert.Equal(NavigationStatus.NotFound, (await restored.BackAsync()).Status);
        Assert.Equal(1, restored.History.Index);
    }

    [Fact]
    public async Task HistoryChecksAnonymousTemplatesBelowTheNearestNamedAncestor() {
        await using var router = Router.Create(b => b.Map("/root").Name("root")
            .Children(c => c.Map("items").Name("items").Children(p => p.Map(":id"))));
        await router.PushAsync("/root/items/7");
        var snapshot = router.History.Export();
        Assert.Equal("items", snapshot.Names![0]);
        Assert.Equal<string[]>([":id"], snapshot.DescendantPaths![0]);
        Assert.Throws<InvalidDataException>(() => (snapshot with { Names = null }).Entries());
        Assert.Throws<InvalidDataException>(() => (snapshot with { DescendantPaths = [[]] }).Entries());
        Assert.Throws<InvalidDataException>(() => (snapshot with { DescendantPaths = [] }).Entries());
        // 深度和具体地址都相同，模板不同时仍不能把旧页面恢复到新记录上。
        var builder = new RouteBuilder();
        builder.Map("/root/items").Name("items").Children(p => p.Map(":code"));
        await using var changed = Router.Create(new RouterOptions {
            Routes = builder.Build(), History = MemoryHistory.Restore(snapshot)
        });
        Assert.Equal(NavigationStatus.NotFound, (await changed.ResumeAsync("/")).Status);
    }

    [Fact]
    public async Task SameAddressRedirectWorksForOneHopAndForGuards() {
        await using var router = Router.Create(b => {
            b.Redirect("/same", new RouteLocation { Name = "second" });
            b.Map("/same").Name("second");
            b.Map("/guard").Name("source");
            b.Map("/guard").Name("destination");
        });
        Assert.Equal("second", (await router.PushAsync("/same")).Route.Name);
        using var guard = router.BeforeEach((to, _) => to.Name == "source"
            ? NavigationGuard.Redirect(new RouteLocation { Name = "destination" })
            : NavigationGuard.Allow());
        Assert.Equal("destination", (await router.PushAsync("/guard")).Route.Name);
        using var cycle = router.BeforeEach((to, _) => to.Name == "destination"
            ? NavigationGuard.Redirect(new RouteLocation { Name = "source" })
            : NavigationGuard.Allow());
        await router.PushAsync("/same");
        Assert.Equal(NavigationStatus.RedirectLoop, (await router.PushAsync("/guard")).Status);
    }

    [Fact]
    public async Task SameAddressRedirectsDistinguishRecordsInNavigationAndPreloading() {
        int redirects = 0;
        await using var router = Router.Create(b => {
            b.Redirect("/same", new RouteLocation { Name = "second" });
            b.Redirect("/same", new RouteLocation { Name = "third" }).Name("second");
            b.Map("/same").Name("third");
            b.Redirect("/cycle", new RouteLocation { Name = "b" }).Name("a");
            b.Redirect("/cycle", new RouteLocation { Name = "a" }).Name("b");
            b.Redirect("/next/:id", ctx => {
                redirects++;
                return "/next/" + (ctx.GetParam<int>("id") + 1);
            });
        });
        var result = await router.PushAsync("/same");
        Assert.True(result.Succeeded, result.Status.ToString());
        Assert.Equal("third", result.Route.Name);
        Assert.Equal("/same", result.Route.RedirectedFrom?.FullPath);
        await router.PreloadAsync("/same");
        foreach (string path in new[] { "/cycle", "/next/1" }) {
            Assert.Equal(NavigationStatus.RedirectLoop, (await router.PushAsync(path)).Status);
            Assert.Equal(path == "/cycle" ? 0 : 32, redirects);
            redirects = 0;
            await Assert.ThrowsAsync<InvalidOperationException>(() => router.PreloadAsync(path));
            Assert.Equal(path == "/cycle" ? 0 : 32, redirects);
        }
        Assert.Equal(1, router.History.Count);
    }

    [Fact]
    public void RestorePositionsRejectsIncorrectPathsAndNamesBeforeChangingAnySlot() {
        var snapshot = new HistorySnapshot(1, ["/a", "/b"]) {
            Names = ["a", "b"],
            Positions = [new("a-field", []), new("b-field", [])]
        };
        var history = MemoryHistory.Restore(snapshot);
        var invalid = snapshot with { Positions = [new("wrong", []), null] };
        Assert.Throws<InvalidDataException>(() => history.RestorePositions(invalid with { Paths = ["/b", "/a"] }));
        Assert.Throws<InvalidDataException>(() => history.RestorePositions(invalid with { Names = ["a", "other"] }));
        Assert.Throws<InvalidDataException>(() => history.RestorePositions(invalid with { DescendantPaths = [null, [""]] }));
        Assert.Equal("a-field", history.Export().Positions![0]!.Focus);
        Assert.Equal("b-field", history.Export().Positions![1]!.Focus);
    }

    private sealed class CustomHistory : IRouterHistory {
        public int Count => 2;
        public int Index => 1;
        public RouteLocation? At(int delta) => delta switch {
            -1 => new RouteLocation { Path = "/a" }, 0 => new RouteLocation { Path = "/b" }, _ => null
        };
        public void Commit(RouteContext route, bool replace, int? delta) => throw new NotSupportedException();
        public HistorySnapshot Cached { get; } = new(1, ["/a", "/b"]) {
            Positions = [new("old-a", new() { ["left"] = new(1, 2) }), new("stale-b", [])]
        };
        public HistorySnapshot Export() => Cached;
    }

    [Fact]
    public void CurrentDesktopPositionsOverrideStaleCustomExportWithoutLosingOtherEntries() {
        var history = new CustomHistory();
        history.RestorePositions(history.Cached with {
            Positions = [null, new("new-b", new() { ["items"] = new(0, 350) })]
        });
        var slots = history.Capture().Positions!;
        Assert.Equal("new-b", slots[1]!.Focus);
        Assert.Equal(350, slots[1]!.Offsets["items"].Y);
        Assert.Equal("old-a", slots[0]!.Focus);
        Assert.Equal("stale-b", history.Cached.Positions![1]!.Focus);
        slots[0]!.Offsets.Clear();
        slots[1]!.Offsets.Clear();
        Assert.Single(history.Cached.Positions[0]!.Offsets);
        Assert.Single(history.Capture().Positions![1]!.Offsets);
    }
}

public sealed partial class ControlTests {
    // 保留已释放计时器的回调，模拟关闭之前已被线程池取走的通知。
    private sealed class ManualClock : TimeProvider {
        public ManualTimer? Timer { get; private set; }
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            Timer = new ManualTimer(callback, state);
        public sealed class ManualTimer(TimerCallback callback, object? state) : ITimer {
            public int Disposals { get; private set; }
            public void Fire() => callback(state);
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;
            public void Dispose() => Disposals++;
            public ValueTask DisposeAsync() { Dispose(); return default; }
        }
    }

    [Fact]
    public Task LateExpirationAfterShutdownCannotPruneOrReleaseTwice() => Run(async () => {
        var clock = new ManualClock();
        var builder = new RouteBuilder();
        builder.Map("/a").Component<DisposableView>().KeepAlive().Cache(new(TimeSpan.FromSeconds(1)));
        builder.Map("/b").Component<Button>();
        await using var router = Router.Create(new RouterOptions { Routes = builder.Build(), TimeProvider = clock });
        await router.PushAsync("/a");
        var page = Assert.IsType<DisposableView>(router.GetView());
        await router.PushAsync("/b");
        var timer = Assert.IsType<ManualClock.ManualTimer>(clock.Timer);
        timer.Fire();
        await router.DisposeAsync();
        Assert.Equal(1, timer.Disposals);
        await Task.Run(timer.Fire);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        Assert.Equal(1, timer.Disposals);
        Assert.Equal(1, page.Disposals);
    });
}
