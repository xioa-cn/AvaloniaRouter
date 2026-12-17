using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using AvaloniaRouter.Demo;
using AvaloniaRouter.Demo.ViewModels;
using AvaloniaRouter.Demo.Views;
using Avalonia.Interactivity;
using Avalonia.Themes.Fluent;
using AvaloniaRouter.Generated;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static AvaloniaRouter.RouterHooks;

namespace AvaloniaRouter.Tests;

public sealed partial class ControlTests
{
    private static readonly Lazy<HeadlessUnitTestSession> Session = new(() =>
        HeadlessUnitTestSession.StartNew(typeof(ControlTests)));

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<Application>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    private static Task Run(Func<Task> test) => Session.Value.Dispatch(async () =>
    {
        Application.Current!.Styles.Add(new FluentTheme());
        await test();
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task OutletsInheritAndDetachFromWindow() => Run(async () =>
    {
        await using var router = Router.Create(routes =>
        {
            routes.Map("/parent").Component<ParentView>().View<TextBlock>("side")
                .Children(child =>
                {
                    child.Map("one").Component<Button>();
                    child.Map("two").Component<TextBox>();
                });
            routes.Map("/other").Component<Border>();
        });
        var root = new RouterView { PageTransition = null };
        var side = new RouterView { Outlet = "side", PageTransition = null };
        var link = new RouterLink { To = "/parent", ActiveClass = "selected" };
        var button = new Button();
        Router.SetTo(button, "/parent/one");
        var window = new Window { Content = new StackPanel { Children = { link, root, side, button } } };
        Router.SetInstance(window, router);
        window.Show();
        try
        {
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
            Assert.Equal("/parent/one", router.CurrentRoute.Path);
            var parent = Assert.IsType<ParentView>(root.Content);
            Assert.IsType<TextBlock>(side.Content);
            Assert.IsType<Button>(parent.Child.Content);
            Assert.True(link.IsActive);
            Assert.False(link.IsExactActive);
            Assert.Contains("selected", link.Classes);
            await router.PushAsync("/parent/two");
            Assert.Same(parent, root.Content);
            Assert.IsType<TextBox>(parent.Child.Content);
            await router.PushAsync("/other");
            Assert.IsType<Border>(root.Content);
            Assert.False(link.IsActive);
            Assert.Null(side.Content);
            Router.SetInstance(window, null);
            Assert.Null(root.Content);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task BindingsAndCacheFollowPath() => Run(async () =>
    {
        var builder = new RouteBuilder();
        builder.Map("/user/:id").Controller<Model>().Component<Border>().KeepAlive(CacheMode.ByPath);
        builder.Map("/home").Component<Button>();
        await using var router = Router.Create(new RouterOptions { Routes = builder.Build(), CacheCapacity = 1 });
        Assert.True((await router.PushAsync("/user/1?tab=记录")).Succeeded);
        var view = router.GetView();
        var model = Assert.IsType<Model>(view!.DataContext);
        Assert.Equal(1, model.Id);
        Assert.Equal("记录", model.Tab);
        await router.PushAsync("/user/1");
        Assert.Equal("默认", model.Tab);
        Assert.Equal(1, model.Updates);
        await router.PushAsync("/user/2");
        Assert.NotSame(view, router.GetView());
        Assert.True(router.Cache.Contains("/user/1"));
        await router.BackAsync();
        Assert.Same(view, router.GetView());
        Assert.Equal(1, model.Activations);
        model.BlockExit = true;
        Assert.Equal(NavigationStatus.Cancelled, (await router.PushAsync("/home")).Status);
        Assert.Same(view, router.GetView());
        model.BlockExit = false;
        await router.PushAsync("/home");
        await router.PushAsync("/user/3");
        await router.PushAsync("/home");
        Assert.Equal(1, model.Disposals);
        Assert.Equal(1, router.Cache.Count);
        await router.Cache.Clear();
        Assert.Equal(0, router.Cache.Count);
    });

    [Fact]
    public Task ScopedRoutersAndDisposalOwnership() => Run(async () =>
    {
        var services = new ServiceCollection();
        services.AddScoped<RegisteredModel>();
        services.AddAvaloniaRouter(routes =>
        {
            routes.Map("/a").Controller<RegisteredModel>().Component<Button>();
            routes.Map("/b").Controller<InjectedModel>().Component<TextBox>();
        });
        await using var provider = services.BuildServiceProvider();
        await using var other = provider.CreateAsyncScope();
        RegisteredModel registered;
        await using (var scope = provider.CreateAsyncScope())
        {
            var router = scope.ServiceProvider.GetRequiredService<IRouter>();
            Assert.NotSame(router, other.ServiceProvider.GetRequiredService<IRouter>());
            Assert.True((await router.PushAsync("/a")).Succeeded);
            registered = scope.ServiceProvider.GetRequiredService<RegisteredModel>();
            Assert.Same(registered, router.GetView()?.DataContext);
            Assert.True((await router.PushAsync("/b")).Succeeded);
            var model = Assert.IsType<InjectedModel>(router.GetView()?.DataContext);
            Assert.Same(router, model.Router);
            Assert.Equal(0, registered.Disposals);
            await router.BackAsync();
            Assert.Equal(1, model.Disposals);
        }
        Assert.Equal(1, registered.Disposals);
    });

    [Fact]
    public Task FailedNavigationReleasesOnlyUncommittedView() => Run(async () =>
    {
        var temporary = new DisposableView();
        await using var router = Router.Create(routes =>
        {
            routes.Map("/a").Component<Button>();
            routes.Map("/b").ComponentAsync(_ => Task.FromResult<Control>(temporary));
            routes.Map("/error").ComponentAsync<Control>(_ => throw new InvalidOperationException("加载失败"));
        });
        await router.PushAsync("/a");
        var before = router.GetView();
        using (router.BeforeResolve((_, _) => NavigationGuard.Cancel()))
            Assert.Equal(NavigationStatus.Cancelled, (await router.PushAsync("/b")).Status);
        Assert.Equal(1, temporary.Disposals);
        Assert.Equal(NavigationStatus.Error, (await router.PushAsync("/error")).Status);
        Assert.Same(before, router.GetView());
        Assert.Equal(1, router.History.Count);
    });

    [Fact]
    public Task RejectedParametersRestoreExistingModel() => Run(async () =>
    {
        await using var router = Router.Create(routes => routes.Map("/item/:id").Controller<ValidatedModel>().Component<Border>());
        await router.PushAsync("/item/1?tab=one");
        var model = Assert.IsType<ValidatedModel>(router.GetView()?.DataContext);
        Assert.Equal(NavigationStatus.Error, (await router.PushAsync("/item/2?tab=invalid")).Status);
        Assert.Equal(1, model.Id);
        Assert.Equal("one", model.Tab);
        Assert.Equal(NavigationStatus.Error, (await router.PushAsync("/item/bad")).Status);
        Assert.Equal("/item/1", router.CurrentRoute.Path);
        Assert.Equal(1, router.History.Count);
    });

    [Fact]
    public Task ClearingCacheDuringGuardCannotReviveDisposedView() => Run(async () =>
    {
        await using var router = Router.Create(routes =>
        {
            routes.Map("/a").Component<DisposableView>().KeepAlive();
            routes.Map("/b").Component<Button>();
        });
        await router.PushAsync("/a");
        var view = Assert.IsType<DisposableView>(router.GetView());
        await router.PushAsync("/b");
        var guard = new TaskCompletionSource<NavigationGuardResult>();
        router.BeforeResolve((_, _) => guard.Task);
        var pending = router.BackAsync();
        await router.Cache.Clear();
        guard.SetResult(NavigationGuard.Allow());
        Assert.Equal(NavigationStatus.Cancelled, (await pending).Status);
        Assert.Equal(1, view.Disposals);
        Assert.IsType<Button>(router.GetView());
    });

    public sealed class ValidatedModel
    {
        [RouteParam("id")] public int Id { get; set; }
        [RouteQuery("tab")] public string Tab
        {
            get;
            set => field = value == "invalid" ? throw new ArgumentException() : value;
        } = "";
    }

    [Fact]
    public Task GeneratedRoutesSupportConventionExplicitAndViewOnly() => Run(async () =>
    {
        await using var router = Router.Create(routes => routes.MapGenerated());
        Assert.True((await router.PushAsync(Routes.Detail(42))).Succeeded);
        Assert.IsType<DetailView>(router.GetView());
        Assert.Equal(42, Assert.IsType<DetailViewModel>(router.GetView()?.DataContext).Id);
        Assert.Equal("详情", router.CurrentRoute.Meta.Title);
        Assert.True((await router.PushAsync(Routes.Explicit())).Succeeded);
        Assert.IsType<Border>(router.GetView());
        Assert.IsType<ExplicitModel>(router.GetView()?.DataContext);
        Assert.True(router.Cache.Contains("/detail/42"));
        Assert.True((await router.PushAsync(Routes.Standalone())).Succeeded);
        Assert.IsType<StandaloneView>(router.GetView());
    });

    [Fact]
    public Task DeepLinksReuseAncestorsAndRestoreHistory() => Run(async () =>
    {
        await using var router = Router.Create(routes => routes.MapGenerated());
        var root = new RouterView { PageTransition = null };
        var window = new Window { Content = root };
        Router.SetInstance(window, router);
        window.Show();
        try
        {
            Assert.True((await router.PushAsync("/detail/42/activity/events/3")).Succeeded);
            // 等待嵌套的 TransitioningContentControl 套用模板并加入逻辑树。
            window.UpdateLayout();
            var detail = Assert.IsType<DetailView>(root.Content);
            var activity = Assert.IsType<ParentView>(detail.Outlet.Content);
            Assert.IsType<TextBlock>(router.GetView(2));
            Assert.Same(router, Router.GetInstance(activity.Child));
            var leaf = Assert.IsType<TextBlock>(activity.Child.Content);
            Assert.True(leaf.DataContext is EventModel { Id: 42, EventId: 3 });
            Assert.Equal(["/detail/42", "/detail/42/activity", "/detail/42/activity/events/3"],
                router.CurrentRoute.MatchedPaths);
            Assert.Equal("详情", router.CurrentRoute.Meta.Title);
            Assert.Equal("Overview", router.Resolve(Routes.Activity(42)).Name);
            Assert.Equal("Overview", router.Resolve("/detail/42/activity").Name);
            Assert.True((await router.PushAsync(Routes.Overview(42))).Succeeded);
            Assert.Equal("/detail/42/activity", router.CurrentRoute.Path);
            Assert.Same(detail, root.Content);
            Assert.Same(activity, detail.Outlet.Content);
            Assert.IsType<Border>(activity.Child.Content);
            Assert.True((await router.BackAsync()).Succeeded);
            Assert.IsType<TextBlock>(activity.Child.Content);
            Assert.True((await router.ForwardAsync()).Succeeded);
            Assert.IsType<Border>(activity.Child.Content);
            Assert.True((await router.PushAsync(Routes.Event(id: 27, eventId: 8))).Succeeded);
            Assert.Equal("/detail/27/activity/events/8", router.CurrentRoute.Path);
            Assert.NotSame(detail, root.Content);
            Assert.True(router.Cache.Contains("/detail/42"));
            Assert.True((await router.BackAsync()).Succeeded);
            Assert.Same(detail, root.Content);
            Assert.True((await router.PushAsync(Routes.Detail(42))).Succeeded);
            Assert.Null(detail.Outlet.Content);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task DemoWorkspaceNavigatesThreeLevelsAndKeepsProjectState() => Run(async () =>
    {
        await using var provider = DemoServices.BuildProvider();
        await using var scope = provider.CreateAsyncScope();
        var model = scope.ServiceProvider.GetRequiredService<MainViewModel>();
        var router = model.Router;
        var window = scope.ServiceProvider.GetRequiredService<MainWindow>();
        window.Show();
        try
        {
            await router.ReplaceAsync("/");
            window.UpdateLayout();
            void Click(string label)
            {
                var button = window.GetVisualDescendants().OfType<RouterLink>().Single(b =>
                    Equals(b.Content, label) || Avalonia.Automation.AutomationProperties.GetName(b) == label);
                Assert.True(button.Focus());
                window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
                window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
                window.UpdateLayout();
            }

            Click("多级路由");
            Assert.Equal("/workspace/projects/101", router.CurrentRoute.Path);
            Assert.Equal(3, router.CurrentRoute.Matched.Count);
            var workspace = Assert.IsType<WorkspaceView>(router.GetView());
            var project = Assert.IsType<ProjectView>(router.GetView(1));
            var state = Assert.IsType<ProjectViewModel>(project.DataContext);
            Assert.Same(state, Assert.IsType<ProjectOverviewView>(router.GetView(2)).DataContext);
            state.Note = "周五验收";
            Click("任务");
            var tasks = Assert.IsType<ProjectTasksView>(router.GetView(2));
            Assert.Same(state, tasks.DataContext);
            tasks.GetVisualDescendants().OfType<CheckBox>().First().IsChecked = true;
            Click("概览");
            Assert.Equal(1, state.CompletedCount);
            Assert.Same(project, router.GetView(1));
            Click("移动端发布");
            Assert.Equal("/workspace/projects/102", router.CurrentRoute.Path);
            Assert.Same(workspace, router.GetView());
            var second = Assert.IsType<ProjectViewModel>(router.GetView(1)!.DataContext);
            Assert.Empty(second.Note);
            Assert.Equal(0, second.CompletedCount);
            await router.BackAsync();
            window.UpdateLayout();
            Assert.Same(project, router.GetView(1));
            // 过渡动画期间旧页面仍可能可见，检查实际激活的第三级页面。
            var overview = Assert.IsType<ProjectOverviewView>(router.GetView(2));
            Assert.Contains(project, overview.GetVisualAncestors());
            Assert.Equal("周五验收", overview.GetVisualDescendants().OfType<TextBox>().Single().Text);
            Click("路由概览");
            Click("直达第三级");
            Assert.Equal("/workspace/projects/102/tasks", router.CurrentRoute.Path);
            Assert.Same(second, router.GetView(2)?.DataContext);
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task CachedProjectCanMoveToNewWorkspace(bool waitForExit) => Run(async () =>
    {
        await using var provider = DemoServices.BuildProvider();
        await using var scope = provider.CreateAsyncScope();
        var model = scope.ServiceProvider.GetRequiredService<MainViewModel>();
        var router = model.Router;
        var window = scope.ServiceProvider.GetRequiredService<MainWindow>();
        window.Show();
        try
        {
            // 使用 Demo 的真实淡入淡出动画，父页重新创建，二级项目页从缓存取回。
            var root = window.GetVisualDescendants().OfType<RouterView>().Single(view => view.Outlet == "default");
            Assert.NotNull(root.PageTransition);
            Assert.True((await router.PushAsync("/workspace")).Succeeded);
            window.UpdateLayout();
            var project = Assert.IsType<ProjectView>(router.GetView(1));
            var state = Assert.IsType<ProjectViewModel>(project.DataContext);
            state.Note = "返回时保留";
            for (int i = 0; i < 3; i++)
            {
                var previous = Assert.IsType<WorkspaceView>(router.GetView());
                var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                void OnExit(object? sender, TransitionCompletedEventArgs e)
                {
                    if (e.From == previous && e.To is HomeView) exited.TrySetResult();
                }
                root.TransitionCompleted += OnExit;
                var leaving = i == 0 ? await router.PushAsync("/home") : await router.ForwardAsync();
                Assert.True(leaving.Succeeded);
                window.UpdateLayout();
                var summary = Assert.IsType<HomeSummaryView>(router.GetView(outlet: "summary"));
                Assert.Contains(summary, window.GetVisualDescendants());
                Assert.IsType<HomeSummaryViewModel>(summary.DataContext);
                // 同时覆盖旧工作台仍在退场和已完全卸载两种状态。
                if (waitForExit) await exited.Task.WaitAsync(TimeSpan.FromSeconds(3));
                root.TransitionCompleted -= OnExit;
                Assert.True((await router.BackAsync()).Succeeded);
                window.UpdateLayout();
                var workspace = Assert.IsType<WorkspaceView>(router.GetView());
                Assert.NotSame(previous, workspace);
                Assert.Same(project, router.GetView(1));
                Assert.Contains(workspace, project.GetVisualAncestors());
                Assert.Contains(project, Assert.IsType<ProjectOverviewView>(router.GetView(2)).GetVisualAncestors());
                Assert.DoesNotContain(project, previous.GetVisualDescendants());
                Assert.Equal("返回时保留", state.Note);
            }
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task RouteHooksExposeTheInitialTargetAndOnlyCommittedUpdates() => Run(async () =>
    {
        await using var router = Router.Create(routes =>
        {
            routes.Map("/item/:id").Controller<HookModel>().Component<Border>();
            routes.Map("/home").Component<Button>();
        });
        Assert.Throws<InvalidOperationException>(() => UseRouter());
        var shared = router.UseRoute();
        Assert.True((await router.PushAsync("/item/1?tab=first")).Succeeded);
        var model = Assert.IsType<HookModel>(router.GetView()?.DataContext);
        Assert.Same(router, model.Router);
        Assert.Equal(1, model.InitialId);
        Assert.Equal("first", model.Route.GetQuery<string>("tab"));
        Assert.Equal("/item/1", shared.Path);
        int notifications = 0;
        model.Route.PropertyChanged += (_, _) => notifications++;
        using (router.BeforeEach((_, _) => NavigationGuard.Cancel()))
            Assert.Equal(NavigationStatus.Cancelled, (await router.PushAsync("/item/2")).Status);
        Assert.Equal(0, notifications);
        Assert.Equal(1, model.Route.GetParam<int>("id"));
        await model.Router.PushAsync("/item/3");
        Assert.Same(model, router.GetView()?.DataContext);
        Assert.Same(shared.Current, model.Route.Current);
        Assert.Equal(3, model.Route.GetParam<int>("id"));
        Assert.Equal(1, notifications);
        await router.PushAsync("/home");
        var afterLeave = notifications;
        await router.BackAsync();
        Assert.Equal(afterLeave, notifications);
        Assert.Throws<InvalidOperationException>(() => UseRoute());
    });

    [Fact]
    public Task AsyncFactoriesAndControlsUseTheirOwnRouter() => Run(async () =>
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Router CreateRouter() => Router.Create(routes => routes.Map("/page/:id").ComponentAsync(async context =>
        {
            var route = UseRoute();
            await ready.Task;
            Assert.Same(context.Router, UseRouter());
            Assert.Same(context.Route, UseRoute().Current);
            Assert.Same(route, UseRoute());
            return new Border();
        }));
        await using var first = CreateRouter();
        await using var second = CreateRouter();
        var one = first.PushAsync("/page/1");
        var two = second.PushAsync("/page/2");
        Assert.Throws<InvalidOperationException>(() => UseRouter());
        ready.SetResult();
        Assert.True((await one).Succeeded);
        Assert.True((await two).Succeeded);
        var control = new Button();
        Router.SetInstance(control, first);
        Assert.Same(first, control.UseRouter());
        Assert.Equal(1, control.UseRoute().GetParam<int>("id"));
        Router.SetInstance(control, second);
        Assert.Same(second, control.UseRouter());
        Assert.Equal(2, control.UseRoute().GetParam<int>("id"));
    });

    [Fact]
    public Task DemoHookBindingUpdatesWhenTheChildRouteChanges() => Run(async () =>
    {
        await using var provider = DemoServices.BuildProvider();
        await using var scope = provider.CreateAsyncScope();
        var model = scope.ServiceProvider.GetRequiredService<MainViewModel>();
        var router = model.Router;
        var window = scope.ServiceProvider.GetRequiredService<MainWindow>();
        window.Show();
        try
        {
            await router.PushAsync("/user/1001");
            window.UpdateLayout();
            var view = Assert.IsType<UserView>(router.GetView());
            Assert.Same(router, view.UseRouter());
            var label = view.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "当前路由 · User");
            await router.PushAsync("/user/1001/activity/logins");
            window.UpdateLayout();
            Assert.Equal("当前路由 · LoginHistory", label.Text);
            Assert.Equal("LoginHistory", view.UseRoute().Name);
            await Assert.IsType<UserViewModel>(view.DataContext).ReplaceHomeCommand.ExecuteAsync(null);
            Assert.Equal("/home", router.CurrentRoute.Path);
        }
        finally { window.Close(); }
    });

    public sealed class HookModel
    {
        public IRouter Router { get; } = UseRouter();
        public RouteRef Route { get; } = UseRoute();
        public int InitialId { get; } = UseRoute().GetParam<int>("id");
    }

    public sealed class ParentView : UserControl
    {
        public RouterView Child { get; } = new() { PageTransition = null };
        public ParentView() => Content = Child;
    }

    public class RegisteredModel : IDisposable
    {
        public int Disposals { get; private set; }
        public void Dispose() => Disposals++;
    }
    public sealed class InjectedModel(IRouter router) : RegisteredModel
    {
        public IRouter Router => router;
    }
    public sealed class DisposableView : UserControl, IDisposable
    {
        public int Disposals { get; private set; }
        public void Dispose() => Disposals++;
    }
    public sealed class Model : RegisteredModel, IRouteActivated, IRouteUpdate, IBeforeRouteLeave
    {
        [RouteParam("id")] public int Id { get; set; }
        [RouteQuery("tab")] public string Tab { get; set; } = "默认";
        public bool BlockExit { get; set; }
        public int Updates { get; private set; }
        public int Activations { get; private set; }
        public void OnRouteUpdate(RouteContext route) => Updates++;
        public void OnRouteActivated(RouteContext route) => Activations++;
        public Task<NavigationGuardResult> BeforeRouteLeaveAsync(RouteContext to, RouteContext from) =>
            Task.FromResult(BlockExit ? NavigationGuard.Cancel() : NavigationGuard.Allow());
    }
}
