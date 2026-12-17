using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AvaloniaRouter.Tests;

public sealed partial class ControlTests {
    [Fact]
    public Task ReplacingPreloadedChildReleasesEntireUnusedChain() => Run(async () => {
        await using var router = Router.Create(routes => routes.Map("/group").Children(groups =>
            groups.Map("parent").Name("Parent").Component<DisposableView>().Children(children =>
                children.Map("old").Name("Child").Component<DisposableView>())));
        await router.PreloadAsync("/group/parent/old");
        Assert.Equal(2, router.Cache.Count);
        using var child = router.AddRoute("Parent", b => b.Map("new").Name("Child").Component<Border>());
        Assert.Equal(0, router.Cache.Count);
        Assert.True((await router.Push("/group/parent/new")).Succeeded);
        Assert.IsType<Border>(router.GetView(1));
    });

    [Fact]
    public Task ComponentlessParentsDoNotConsumeOutletsAndTemplatesFollowReuse() => Run(async () => {
        var calls = 0;
        await using var router = Router.Create(b => {
            b.Map("/group").Meta("secure", true)
                .BeforeEnter((_, _) => { calls++; return NavigationGuard.Allow(); })
                .Children(c => c.Map(":id").Component<ParentView>().Name("Parent").Children(child =>
                    child.Map("sub").Component<TextBox>()));
            b.Map("/other").Component<Button>();
        });
        var outlet = new RouterView {
            PageTransition = null,
            ContentTemplate = new FuncDataTemplate<RouteViewContext>((ctx, _) =>
                ctx == null ? null : new Border { Child = ctx.Component })
        };
        var window = new Window { Content = outlet };
        router.Install(window);
        window.Show();
        try {
            Assert.True((await router.Push("/group/1/sub")).Succeeded);
            window.UpdateLayout();
            var parent = Assert.IsType<ParentView>(router.GetView());
            var context = Assert.IsType<RouteViewContext>(outlet.Content);
            Assert.Same(parent, context.Component);
            Assert.Equal("Parent", context.Record.Name);
            Assert.True(context.Route.GetMeta<bool>("secure"));
            Assert.Equal(3, context.Route.Matched.Count);
            Assert.Same(router.GetView(1), parent.Child.Content);
            Assert.IsType<TextBox>(parent.Child.Content);
            Assert.Contains(parent, window.GetVisualDescendants());
            Assert.True((await router.Push("/group/2/sub")).Succeeded);
            Assert.Same(context, outlet.Content);
            Assert.Equal("2", context.Route.Params["id"]);
            Assert.Equal(1, calls);
            Assert.True((await router.Push("/other")).Succeeded);
            Assert.Null(context.Component);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task NamedOutletsOwnControllersPropsAndChildControllers() => Run(async () => {
        var services = new ServiceCollection();
        services.AddTransient<Button>();
        services.AddTransient<Border>();
        services.AddTransient<Model>();
        services.AddTransient<PanelModel>();
        services.AddTransient<InjectedModel>();
        services.AddAvaloniaRouter(b => b.Map("/view/:id").Controller<Model>().Component<Border>()
            .Outlet("tools", side => side.Controller<PanelModel>().Component<Button>()
                .AssignChildController<InjectedModel>((panel, child) => panel.Child = child)
                .Props(vm => vm.Label, route => "编号" + route.Params["id"])), requireRegistration: true);
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var router = scope.ServiceProvider.GetRequiredService<IRouter>();
        Assert.True((await router.Push("/view/1?tags=one&tags=two")).Succeeded);
        var main = Assert.IsType<Model>(router.GetView()?.DataContext);
        var side = Assert.IsType<PanelModel>(router.GetView(outlet: "tools")?.DataContext);
        Assert.Same(router, side.Child.Router);
        Assert.Equal("编号1", side.Label);
        Assert.Equal(["one", "two"], side.Tags);
        Assert.True((await router.Push("/view/2")).Succeeded);
        Assert.Equal(2, main.Id);
        Assert.Same(side, router.GetView(outlet: "tools")?.DataContext);
        Assert.Equal("编号2", side.Label);
        Assert.Empty(side.Tags);
        side.Block = true;
        Assert.Equal(NavigationStatus.Cancelled, (await router.Push("/view/3")).Status);
        Assert.Equal("编号2", side.Label);
    });

    [Fact]
    public Task CustomHistoryFailureRollsBackPropsAndKeepsCurrentPage() => Run(async () => {
        var history = new RejectingHistory();
        var routes = new RouteBuilder();
        routes.Map("/user/:id").Controller<Model>().Component<Button>()
            .Props(vm => vm.Tab, r => r.Params["id"] + "号");
        await using var router = Router.Create(new RouterOptions { History = history, Routes = routes.Build() });
        Assert.True((await router.Push("/user/1")).Succeeded);
        var model = Assert.IsType<Model>(router.GetView()?.DataContext);
        history.Reject = true;
        Assert.Equal(NavigationStatus.Error, (await router.Push("/user/2")).Status);
        Assert.Equal(1, model.Id);
        Assert.Equal("1号", model.Tab);
        Assert.Equal("/user/1", router.CurrentRoute.Path);
        Assert.Equal(1, router.History.Count);
        history.Reject = false;
        Assert.True((await router.Push("/user/3")).Succeeded);
        Assert.True((await router.Back()).Succeeded);
        Assert.Equal("1号", model.Tab);
        Assert.Equal(["/user/1", "/user/3"], router.History.Export().Paths);
    });

    public sealed class PanelModel : IBeforeRouteUpdate {
        public string Label { get; set; } = "";
        public bool Block { get; set; }
        public InjectedModel Child { get; set; } = null!;
        [RouteQuery("tags")] public string[] Tags { get; set; } = [];
        public Task<NavigationGuardResult> BeforeRouteUpdateAsync(RouteContext to, RouteContext from) =>
            Task.FromResult(Block ? NavigationGuard.Cancel() : NavigationGuard.Allow());
    }

    private sealed class RejectingHistory : IRouterHistory {
        private readonly MemoryHistory _inner = new();
        public bool Reject { get; set; }
        public int Index => _inner.Index;
        public int Count => _inner.Count;
        public RouteLocation? At(int delta) => _inner.At(delta);
        public void Commit(RouteContext route, bool replace, int? delta) {
            if (Reject) throw new InvalidOperationException("历史写入失败");
            _inner.Commit(route, replace, delta);
        }
    }
}
