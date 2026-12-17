using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AvaloniaRouter.Demo.ViewModels;

/// <summary>首页工作台入口。通过 /home?project=101 改变直达的项目。</summary>
public partial class WorkspaceShortcutViewModel : ViewModelBase {
    [RouteQuery("project"), ObservableProperty, NotifyPropertyChangedFor(nameof(Tasks))]
    public partial int ProjectId { get; set; } = 102;

    public RouteLocation Tasks => new() {
        Name = "ProjectTasks",
        Params = { ["projectId"] = ProjectId.ToString(CultureInfo.InvariantCulture) }
    };
}
