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

[Route("", Name = "Overview", Parent = typeof(ActivityModel), View = typeof(Border))]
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
