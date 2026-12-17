using CommunityToolkit.Mvvm.ComponentModel;
using static AvaloniaRouter.RouterHooks;

namespace AvaloniaRouter.Demo.ViewModels;

/// <summary>首页下方独立出口的控制器。摘要由 Props 映射，链接订阅跟随页面释放。</summary>
public partial class HomeSummaryViewModel : ViewModelBase {
    [ObservableProperty] public partial string Summary { get; set; } = "";

    public RouteLinkState Search { get; } = UseLink(new RouteLocation {
        Name = "Search",
        Query = { ["keyword"] = "vue" },
        QueryArrays = { ["tag"] = ["路由", "Avalonia"] }
    });
}
