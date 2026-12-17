using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using static AvaloniaRouter.RouterHooks;

namespace AvaloniaRouter.Demo.ViewModels;

/// <summary>首页用户入口。通过 /home?user=1002 改变目标用户。</summary>
public partial class UserShortcutViewModel : ViewModelBase {
    private readonly IRouter _router = UseRouter();

    [RouteQuery("user"), ObservableProperty]
    public partial int UserId { get; set; } = 1001;

    /// <summary>通过命名路由和匿名参数对象进入用户详情。</summary>
    [RelayCommand]
    private async Task OpenUserAsync() => await _router.PushAsync(new { Name = "User", Params = new { id = UserId } });
}