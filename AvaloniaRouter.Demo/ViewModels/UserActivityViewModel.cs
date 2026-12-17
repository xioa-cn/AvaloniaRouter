using AvaloniaRouter.Generated;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AvaloniaRouter.Demo.ViewModels;

/// <summary>用户活动继承用户详情路径中的 id 参数。</summary>
[Route("activity", Name = "UserActivity", Parent = typeof(UserViewModel))]
[RouteMeta("Title", "用户活动")]
public partial class UserActivityViewModel : ViewModelBase {
    [RouteParam("id"), ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Logins), nameof(Changes), nameof(Profile))]
    public partial int UserId { get; set; }

    public RouteLocation Logins => Routes.LoginHistory(UserId);
    public RouteLocation Changes => Routes.ChangeHistory(UserId);
    public RouteLocation Profile => Routes.User(UserId);
}
