using Xunit;

namespace AvaloniaRouter.Tests;

public class RouterTests
{
    [Fact]
    public async Task DefaultPagesShareParentAddressAtAnyDepth() {
        await using var router = Router.Create(b => {
            b.Map("/").Name("Home");
            b.Map("/Team/:id").Name("Team").Alias("/Org/:id").Strict().Sensitive().Children(two =>
                two.Map("/").Name("Summary").Children(three =>
                    three.Map("").Name("Detail").Children(four => {
                        four.Map("/").Name("Section");
                        four.Map("tasks").Name("Tasks");
                        four.Map("/external").Name("External");
                    })));
        });
        Assert.Equal("Home", router.Resolve("/").Name);
        var route = router.Resolve("/Team/7?mode=edit#start");
        Assert.Equal("Section", route.Name);
        Assert.Equal(["Team", "Summary", "Detail", "Section"], route.Matched.Select(r => r.Name));
        Assert.All(route.MatchedPaths, path => Assert.Equal("/Team/7", path));
        Assert.Equal("/Team/7?mode=edit#start", route.FullPath);
        Assert.Equal("7", router.Resolve("/Org/7").Params["id"]);
        Assert.Throws<KeyNotFoundException>(() => router.Resolve("/Team/7/"));
        Assert.Throws<KeyNotFoundException>(() => router.Resolve("/team/7"));
        Assert.Equal("External", router.Resolve("/external").Name);
        var named = new RouteLocation { Name = "Team", Params = { ["id"] = "42" } };
        Assert.True((await router.PushAsync(named)).Succeeded);
        Assert.Equal("Section", router.CurrentRoute.Name);
        Assert.Equal(1, router.History.Count);
        Assert.Equal("Tasks", (await router.PushAsync("/Team/42/tasks")).Route.Name);
        Assert.Equal("Section", (await router.BackAsync()).Route.Name);
        Assert.Throws<ArgumentException>(() => router.AddRoute("Team", new RouteRecord { Path = "" }));
        Assert.True(router.RemoveRoute("Summary"));
        Assert.Equal("Team", router.Resolve(named).Name);
        using var page = router.AddRoute("Team", new RouteRecord { Path = "/", Name = "Replacement" });
        Assert.Equal("Replacement", router.Resolve(named).Name);
    }

    private static Router Create() => Router.Create(new RouterOptions
    {
        Routes =
        [
            new() { Path = "/", Redirect = "/home" },
            new() { Path = "/home", Alias = ["/alias"], Name = "Home" },
            new() { Path = "/users/:id", Name = "User" },
            new() { Path = @"/users/:id(\d+)", Name = "Numeric" },
            new() { Path = "/users/new", Name = "Create" },
            new() { Path = "/docs/:slug?", Name = "Docs" },
            new() { Path = "/files/:path+", Name = "Files" },
            new() { Path = "/settings", Alias = ["/config"], Name = "Settings", Meta = new() { ["secure"] = true },
                Children = [new() { Path = "profile", Name = "Profile", Meta = new() { Title = "资料" } }] },
            new() { Path = "/:pathMatch(.*)*", Name = "Missing" }
        ]
    });

    [Theory]
    [InlineData("/users/42", "Numeric")]
    [InlineData("/users/new", "Create")]
    [InlineData("/users/abc", "User")]
    [InlineData("/alias", "Home")]
    [InlineData("/docs", "Docs")]
    [InlineData("/docs/start", "Docs")]
    [InlineData("/files", "Missing")]
    [InlineData("/files/a/b", "Files")]
    [InlineData("/config/profile", "Profile")]
    [InlineData("/any/where", "Missing")]
    public async Task MatchesBySpecificity(string path, string name)
    {
        await using var router = Create();
        Assert.Equal(name, router.Resolve(path).Name);
        Assert.Empty(router.CurrentRoute.Matched);
    }

    [Fact]
    public async Task ResolvesAndEncodesNamedLocations()
    {
        await using var router = Create();
        Assert.Throws<ArgumentException>(() => router.Resolve(new RouteLocation { Name = "User" }));
        var result = await router.PushNamedAsync("User", new { id = "张/三" }, new { tab = "a+b c&" });
        Assert.True(result.Succeeded);
        Assert.Equal("张/三", result.Route.GetParam<string>("id"));
        Assert.Contains("%2F", result.Route.Path);
        Assert.Equal("a+b c&", router.Resolve(result.Route.FullPath).GetQuery<string>("tab"));
        Assert.Equal("a/b", router.Resolve("/files/a/b").Params["path"]);
        Assert.Equal("张/三", router.Resolve(new RouteLocation { Name = "User" }).Params["id"]);
        var child = router.Resolve("/settings/profile?x=2#info");
        Assert.Equal(2, child.Matched.Count);
        Assert.True(child.GetMeta<bool>("secure"));
        Assert.Equal("资料", child.Meta.Title);
        Assert.Equal("#info", child.Hash);
        Assert.Equal(2, child.GetQuery<int>("x"));
    }

    [Fact]
    public async Task HistoryMovesOnlyAfterSuccessfulNavigation()
    {
        await using var router = Create();
        var state = new object();
        var home = await router.PushAsync(new RouteLocation { Path = "/?a=1#top", State = state });
        Assert.Equal("/home?a=1#top", home.Route.FullPath);
        Assert.Equal("/", home.Route.RedirectedFrom?.Path);
        await router.PushAsync("/users/1");
        using (router.BeforeEach((_, _) => NavigationGuard.Cancel()))
            Assert.Equal(NavigationStatus.Cancelled, (await router.BackAsync()).Status);
        Assert.Equal(1, router.History.Index);
        Assert.True(router.BackCommand.CanExecute(null));
        Assert.Same(state, (await router.BackAsync()).Route.State);
        Assert.True(router.CanGoForward);
        await router.ReplaceAsync("/docs");
        Assert.Equal("/users/1", (await router.ForwardAsync()).Route.Path);
        await router.BackAsync();
        await router.PushAsync("/users/2");
        Assert.False(router.CanGoForward);
        Assert.Equal(NavigationStatus.OutOfRange, (await router.GoAsync(int.MaxValue)).Status);
        Assert.Equal(NavigationStatus.Duplicate, (await router.PushAsync("/users/2")).Status);
        var restored = MemoryHistory.Restore(router.History.Export());
        Assert.Equal("/users/2", restored.Current?.Path);
        Assert.Null(restored.Current?.State);
    }

    [Fact]
    public async Task RedirectsAndGuardsDoNotPolluteHistory()
    {
        await using var router = Create();
        var calls = new List<string>();
        router.BeforeEach((to, _) =>
        {
            calls.Add(to.Path);
            return to.Path == "/home" ? NavigationGuard.Redirect("/docs") : NavigationGuard.Allow();
        });
        router.BeforeResolve((_, _) => { calls.Add("resolve"); return NavigationGuard.Allow(); });
        router.AfterEach((_, _, _) => calls.Add("after"));
        Assert.True((await router.PushAsync("/")).Succeeded);
        Assert.Equal(["/home", "/docs", "resolve", "after"], calls);
        router.AddRoute(new() { Path = "/loop", Redirect = "/loop" });
        Assert.Equal(NavigationStatus.RedirectLoop, (await router.PushAsync("/loop")).Status);
        Assert.Equal(1, router.History.Count);
        Assert.Equal("/docs", router.CurrentRoute.Path);
    }

    [Fact]
    public async Task NewNavigationSupersedesPendingGuard()
    {
        await using var router = Create();
        var slow = new TaskCompletionSource<NavigationGuardResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        router.BeforeEach((to, _) => to.Path == "/docs" ? slow.Task : Task.FromResult(NavigationGuard.Allow()));
        var pending = router.PushAsync("/docs");
        Assert.True(router.IsNavigating);
        await router.PushAsync("/home");
        Assert.Equal(NavigationStatus.Superseded, (await pending.WaitAsync(TimeSpan.FromSeconds(3))).Status);
        slow.SetResult(NavigationGuard.Allow());
        Assert.Equal("/home", router.CurrentRoute.Path);
        Assert.False(router.IsNavigating);
        Assert.Equal(NavigationStatus.Cancelled, (await router.PushAsync("/docs", new(true))).Status);
    }

    [Fact]
    public async Task StreamsContainAddressesButNoState()
    {
        await using var router = Create();
        await router.PushAsync(new RouteLocation { Path = "/docs?topic=路由", State = new object() });
        await router.PushAsync("/home");
        await router.BackAsync();
        using var stream = new MemoryStream();
        await router.History.SaveAsync(stream);
        stream.Position = 0;
        var restored = await MemoryHistory.LoadAsync(stream);
        Assert.Equal(0, restored.Index);
        Assert.Equal(2, restored.Count);
        Assert.Equal("路由", router.Resolve(restored.Current!).GetQuery<string>("topic"));
        Assert.Null(restored.Current!.State);
    }

    [Fact]
    public async Task MatchedPathsRespectRepeatingSegmentsAliasesAndEmptyChildren()
    {
        await using var router = Router.Create(new RouterOptions
        {
            Routes = [new() { Path = "/org/:names+", Alias = ["/teams/:names+"],
                Children = [new() { Path = "items/:item?", Children = [new() { Path = "" }] }] }]
        });
        var target = router.Resolve("/teams/a/b/items/123");
        Assert.Equal(["/teams/a/b", "/teams/a/b/items/123", "/teams/a/b/items/123"], target.MatchedPaths);
        Assert.Equal("a/b", target.Params["names"]);
        Assert.Equal("123", target.Params["item"]);
    }

    [Fact]
    public async Task DynamicChildrenCanBeRolledBackOrRemoved()
    {
        await using var router = Create();
        router.AddRoute("Settings", new() { Path = "extra", Name = "Extra" });
        Assert.True(router.HasRoute("Extra"));
        Assert.Equal("Extra", router.Resolve("/settings/extra").Name);
        Assert.Throws<ArgumentException>(() => router.AddRoute(new() {
            Path = "/bad", Name = "Extra", CacheMode = CacheMode.Custom
        }));
        Assert.Equal("Extra", router.Resolve("/settings/extra").Name);
        Assert.True(router.RemoveRoute("Settings"));
        Assert.False(router.HasRoute("Extra"));
        Assert.Equal("Missing", router.Resolve("/settings/extra").Name);
    }
}
