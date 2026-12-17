using Avalonia.Controls;

namespace AvaloniaRouter.Tests;

[Route(@"/detail/:id(\d+)", Name = "Detail")]
[KeepAlive(CacheMode.ByPath)]
[RouteMeta("Title", "详情")]
public sealed class DetailViewModel
{
    [RouteParam("id")] public int Id { get; set; }
}

public sealed class DetailView : UserControl
{
    public RouterView Outlet { get; } = new() { PageTransition = null };
    public DetailView() => Content = Outlet;
}

// 子级故意声明在父级前，验证生成器不依赖文件顺序。
[Route(@"events/:eventId(\d+)", Name = "Event", Parent = typeof(ActivityModel), View = typeof(TextBlock))]
public sealed class EventModel
{
    [RouteParam("id")] public int Id { get; set; }
    [RouteParam("eventId")] public int EventId { get; set; }
}

// 第三级首页不增加 URL 段，生成的 Overview 方法仍需继承祖先的 id。
[Route("/", Name = "Overview", Parent = typeof(ActivityModel), View = typeof(Border))]
public sealed class OverviewModel;

[Route("activity", Name = "Activity", Parent = typeof(DetailViewModel), View = typeof(ControlTests.ParentView))]
public sealed class ActivityModel;

[Route("/explicit", Name = "Explicit", View = typeof(Border))]
public sealed class ExplicitModel;

[Route("/standalone", Name = "Standalone", LoadMode = RouteLoadMode.Preload)]
public sealed class StandaloneView : UserControl;

[Route("/library/:parts+", Name = "Library", View = typeof(Border))]
public sealed class LibraryModel {
    [RouteParam("parts")] public string[] Parts { get; set; } = [];
}

// 仅通过静态模块加载页面，生成器不能要求此模型存在同名 View。
[Route("/Generated/", Name = "Configured", Strict = true, Sensitive = true, Alias = ["/Alias/"],
    ComponentModule = typeof(GeneratedModule), Transition = typeof(GeneratedTransition),
    LeaveTransition = typeof(GeneratedTransition), Pending = typeof(TextBlock), ErrorView = typeof(Button),
    RetryLoad = 1, RetryDelayMilliseconds = 1)]
[KeepAlive(CacheMode.ByPath, TtlSeconds = 120, Quota = 2)]
[RouteOutlet("tools", typeof(Border))]
[RouteOutlet("independent", typeof(Button), ViewModel = typeof(ExplicitModel))]
[BeforePageEnter(typeof(GeneratedGuard))]
public sealed class GeneratedModel {
    public bool Checked { get; set; }
}

public sealed class GeneratedModule : IRouteViewModule {
    public static Task<Control> LoadAsync(RouteFactoryContext context) => Task.FromResult<Control>(new Border());
}

public sealed class GeneratedGuard : IRoutePageGuard {
    public static Task<NavigationGuardResult> BeforePageEnterAsync(RouteEnterContext context) {
        context.Controller<GeneratedModel>()!.Checked = true;
        return Task.FromResult(NavigationGuard.Allow());
    }
}

public sealed class GeneratedTransition : Avalonia.Animation.IPageTransition {
    public Task Start(Avalonia.Visual? from, Avalonia.Visual? to, bool forward, CancellationToken cancellationToken) =>
        Task.CompletedTask;
}
