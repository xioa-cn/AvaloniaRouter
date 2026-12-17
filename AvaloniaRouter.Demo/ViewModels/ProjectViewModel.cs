using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AvaloniaRouter.Demo.ViewModels;

/// <summary>二级路由持有项目数据，概览与任务两个三级页面共享这一份状态。</summary>
public partial class ProjectViewModel : ViewModelBase {
    /// <summary>由父路径的 projectId 参数赋值。每个项目各自缓存一份模型。</summary>
    [RouteParam("projectId"), ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProjectName), nameof(Overview), nameof(Tasks))]
    public partial int ProjectId { get; set; }

    public string ProjectName => ProjectId switch {
        101 => "网站改版",
        102 => "移动端发布",
        _ => $"项目 {ProjectId}"
    };

    public RouteLocation Overview => Page("ProjectOverview");
    public RouteLocation Tasks => Page("ProjectTasks");

    [ObservableProperty] public partial string Note { get; set; } = "";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(CompletedCount))]
    public partial bool DesignReviewed { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(CompletedCount))]
    public partial bool TestsPassed { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(CompletedCount))]
    public partial bool ReleaseChecked { get; set; }

    public int CompletedCount => (DesignReviewed ? 1 : 0) + (TestsPassed ? 1 : 0) + (ReleaseChecked ? 1 : 0);

    /// <summary>通过命名路由进入同一项目的子页，显式传递父级参数。</summary>
    /// <param name="name">在 DemoServices 中注册的第三级路由名。</param>
    private RouteLocation Page(string name) => new() {
        Name = name,
        Params = { ["projectId"] = ProjectId.ToString(CultureInfo.InvariantCulture) }
    };
}
