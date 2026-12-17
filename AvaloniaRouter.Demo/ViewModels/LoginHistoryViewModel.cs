using AvaloniaRouter.Demo.Views;

namespace AvaloniaRouter.Demo.ViewModels;

/// <summary>登录记录继承用户详情路径中的 id 参数。</summary>
[Route("logins", Name = "LoginHistory", Parent = typeof(UserActivityViewModel), View = typeof(ActivityHistoryView),
    ControllerKey = "login-history", ComponentKey = "login-list")]
[RouteMeta("Title", "登录记录")]
public partial class LoginHistoryViewModel : ActivityHistoryViewModel {
    public override string EmptyMessage => $"用户 {UserId} 暂无登录记录。";
}
