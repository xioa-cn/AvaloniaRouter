using Xunit;
using AvaloniaRouter.Generated;

namespace AvaloniaRouter.Tests;

public class AdvancedNavigationTests {
    [Fact]
    public async Task PartialTargetsKeepNamedMatchAndForceSurvivesRedirect() {
        await using var router = Router.Create(b => {
            b.Map("/users/new").Name("New");
            b.Map("/users/:id").Name("User");
            b.Redirect("/again", new RouteLocation { Name = "User", Params = { ["id"] = "new" } });
        });
        await router.Push(new { Name = "User", Params = new { id = "new" } });
        Assert.Equal("User", (await router.Push(new { Query = new { x = 1 } })).Route.Name);
        Assert.Equal("User", (await router.Replace(new { Hash = "tab" })).Route.Name);
        await router.Push("/again");
        Assert.Equal(NavigationStatus.Duplicate, (await router.Push("/again")).Status);
        Assert.True((await router.Push(new { Path = "/again", Force = true })).Succeeded);
    }

    [Fact]
    public async Task GeneratedRepeatedSegmentsAcceptArraysAndExistingStrings() {
        await using var router = Router.Create(b => b.MapGenerated());
        Assert.Equal("/library/one/two", router.Resolve(Routes.Library("one/two")).Path);
        var repeated = router.Resolve(Routes.Library(["one/two", "three"]));
        Assert.Equal("/library/one%2Ftwo/three", repeated.Path);
        Assert.Equal(["one/two", "three"], repeated.GetParams("parts"));
    }

    [Fact]
    public async Task DynamicBatchReplacesByIdentityAndRollsBackInvalidUpdates() {
        await using var router = Router.Create(routes => routes.Map("/users").Name("Users"));
        var first = router.AddRoute("Users", b => {
            b.Map("edit").Name("Editor").Children(c => c.Map("help").Name("Help"));
            b.Map("list").Name("List");
        });
        var second = router.AddRoute(b => b.Map("/write").Name("Editor"));
        Assert.False(router.HasRoute("Help"));
        Assert.Throws<ArgumentException>(() => router.AddRoute(b => {
            b.Map("/x").Name("List");
            b.Map("/bad").Name("Editor").KeepAlive(CacheMode.Custom);
        }));
        Assert.Equal("List", router.Resolve("/users/list").Name);
        Assert.Equal("Editor", router.Resolve("/write").Name);
        first.Dispose();
        Assert.False(router.HasRoute("List"));
        Assert.True(router.HasRoute("Editor"));
        second.Dispose();
        Assert.False(router.HasRoute("Editor"));
        Assert.True((await router.Push("/users")).Succeeded);
        router.ClearRoutes();
        Assert.Empty(router.GetRoutes());
        Assert.Equal("Users", router.CurrentRoute.Name);
        Assert.Equal(NavigationStatus.NotFound, (await router.Push("/users")).Status);
        using var next = router.AddRoute(b => b.Map("/users").Name("Users"));
        Assert.True((await router.Push("/users")).Succeeded);
    }

    [Fact]
    public async Task ReadinessCanRetryAndErrorSubscriptionIsRemovable() {
        await using var router = Router.Create(b => b.Map("/ready").Preload());
        var errors = new List<Exception>();
        var subscription = router.OnError(errors.Add);
        var first = router.IsReadyAsync();
        await router.PreloadAsync();
        Assert.False(first.IsCompleted);
        Assert.Equal(NavigationStatus.NotFound, (await router.Push("/missing")).Status);
        Assert.Same(Assert.Single(errors), await Assert.ThrowsAsync<KeyNotFoundException>(() => first));
        subscription.Dispose();
        await router.Push("/missing");
        Assert.Single(errors);
        var ready = router.IsReadyAsync();
        using var cancel = new CancellationTokenSource();
        var another = router.IsReadyAsync(cancel.Token);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => another);
        Assert.False(ready.IsCompleted);
        await router.Push("/ready");
        await ready.WaitAsync(TimeSpan.FromSeconds(1));
        Assert.True(router.IsReadyAsync().IsCompletedSuccessfully);
    }

    [Fact]
    public async Task RelativePathsPartialLocationsAndForceShareHistorySemantics() {
        await using var router = Router.Create(b => {
            b.Map("/org/:id/page").Name("Page");
            b.Map("/org/:id/details").Name("Detail");
            b.Map("/org/help");
        });
        await router.Push("/org/7/page?q=abc");
        Assert.Equal("/org/7/details", router.Resolve("./details").Path);
        Assert.Equal("/org/help", router.Resolve("../help").Path);
        Assert.Equal("/org/7/details", router.Resolve(new { Name = "Detail" }).Path);
        Assert.Equal("/org/7/page?q=abc#top", (await router.Push(new { Hash = "top" })).Route.FullPath);
        Assert.Equal("/org/7/page?tag=vue", (await router.Replace(new { query = new { tag = "vue" } })).Route.FullPath);
        Assert.Equal("/org/7/page", (await router.Replace(new { Query = new { } })).Route.FullPath);
        Assert.Equal("/org/8/page", (await router.Push(new { Params = new { id = 8 } })).Route.Path);
        Assert.Equal(NavigationStatus.Duplicate, (await router.Push("/org/8/page")).Status);
        int count = router.History.Count;
        Assert.True((await router.Push(new { Path = "/org/8/page", Force = true })).Succeeded);
        Assert.Equal(count + 1, router.History.Count);
        Assert.True((await router.Replace(new RouteLocation { Name = "Page", Force = true })).Succeeded);
        Assert.Equal(count + 1, router.History.Count);
    }

    [Fact]
    public async Task RepeatedParametersPreserveBoundariesAndRoundTripThroughHistory() {
        await using var router = Router.Create(b => {
            b.Map("/files/:parts+").Name("Files");
            b.Map("/tags/:ids*").Name("Tags");
            b.Map("/one/:id").Name("One");
        });
        var result = await router.Push(new {
            Name = "Files", Params = new { parts = new[] { "a/b", "c" } },
            Query = new { tags = new[] { "a+b", "&", "中文" }, ids = new[] { 1, 2 } }
        });
        Assert.True(result.Succeeded);
        Assert.StartsWith("/files/a%2Fb/c?tags=a%2Bb&tags=%26&", result.Route.FullPath);
        Assert.Equal(["a/b", "c"], result.Route.GetParams("parts"));
        Assert.Equal(["a+b", "&", "中文"], result.Route.GetQuery<string[]>("tags")!);
        Assert.Equal([1, 2], result.Route.GetQuery<int[]>("ids")!);
        Assert.Equal("中文", result.Route.Query["tags"]);
        Assert.Equal("/tags/1/2", (await router.PushNamedAsync("Tags", new { ids = new[] { 1, 2 } })).Route.Path);
        Assert.Equal([1, 2], router.UseRoute().GetParam<int[]>("ids")!);
        await router.Back();
        Assert.Equal(["a/b", "c"], router.UseRoute().GetParams("parts"));
        Assert.Equal(["a+b", "&", "中文"], router.UseRoute().GetQueries("tags"));
        Assert.Throws<ArgumentException>(() => router.Resolve(new { Name = "One", Params = new { id = new[] { 1 } } }));
    }

    [Fact]
    public async Task CustomQueryAndMatchingOptionsSurviveRouteChanges() {
        await using var router = Router.Create(new RouterOptions {
            Strict = true, Sensitive = true,
            ParseQuery = text => RouteQueryCodec.Parse(text.Replace(';', '&')),
            StringifyQuery = query => RouteQueryCodec.Stringify(query).Replace('&', ';')
        });
        using var registration = router.AddRoute(b => {
            b.Map("/Case/").Name("Case");
            b.Map("/free").Strict(false).Sensitive(false);
        });
        Assert.Throws<KeyNotFoundException>(() => router.Resolve("/Case"));
        Assert.Throws<KeyNotFoundException>(() => router.Resolve("/case/"));
        Assert.Equal("/Case/", router.Resolve(new { Name = "Case" }).Path);
        Assert.Equal("/FREE", router.Resolve("/FREE/").Path);
        var route = router.Resolve("/Case/?x=1;x=2");
        Assert.Equal(["1", "2"], route.GetQueries("x"));
        Assert.Equal("/Case/?x=1;x=2", route.FullPath);
    }

    [Fact]
    public async Task RedirectFunctionsAndMultipleGuardsRespectOrder() {
        var calls = new List<string>();
        await using var router = Router.Create(b => {
            b.Redirect("/legacy/:id", route => new RouteLocation { Name = route.GetParam<int>("id") > 0 ? "Page" : "None" });
            b.Redirect("/old/:id", new RouteLocation { Name = "Page" });
            b.Map("/none").Name("None");
            b.Map("/page/:id").Name("Page")
                .BeforeEnter((_, _) => { calls.Add("a"); return NavigationGuard.Allow(); })
                .BeforeEnter((to, _) => {
                    calls.Add("b");
                    return Task.FromResult(to.Params["id"] == "2" ? NavigationGuard.Cancel() : NavigationGuard.Allow());
                })
                .BeforeEnter((_, _) => { calls.Add("c"); return NavigationGuard.Allow(); });
        });
        await router.PreloadAsync("/legacy/1?x=1&x=2#detail");
        Assert.Empty(calls);
        Assert.Equal("/page/1?x=1&x=2#detail", (await router.Push("/legacy/1?x=1&x=2#detail")).Route.FullPath);
        Assert.Equal(["a", "b", "c"], calls);
        Assert.Equal("None", (await router.Push("/legacy/0")).Route.Name);
        calls.Clear();
        Assert.Equal(NavigationStatus.Cancelled, (await router.Push("/old/2")).Status);
        Assert.Equal(["a", "b"], calls);
        Assert.Equal("/none", router.CurrentRoute.Path);
    }

    [Fact]
    public async Task UseLinkReactsToDynamicRecordsAndCanDetach() {
        await using var router = Router.Create(b => b.Map("/home"));
        await router.Push("/home");
        var link = router.UseLink("/p/3", replace: true);
        Assert.Null(link.Route);
        var handle = router.AddRoute(b => b.Map("/p/:id").Name("Parent").Children(c => c.Map("sub")));
        Assert.Equal("Parent", link.Route?.Name);
        Assert.True((await link.NavigateAsync()).Succeeded);
        Assert.Equal(1, router.History.Count);
        Assert.True(link.IsExactActive);
        await router.Push("/p/3/sub?tab=2");
        Assert.True(link.IsActive);
        Assert.False(link.IsExactActive);
        await router.Push("/p/4");
        Assert.False(link.IsActive);
        handle.Dispose();
        Assert.Null(link.Route);
        link.Dispose();
        Assert.False(link.NavigateCommand.CanExecute(null));
    }
}
