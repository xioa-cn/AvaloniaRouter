using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AvaloniaRouter.Generated;
using static AvaloniaRouter.RouterHooks;

namespace AvaloniaRouter.Demo.ViewModels;

/// <summary>生成器自动匹配 Views.UserView，并生成 Routes.User(int id)。</summary>
[Route(@"/user/:id(\d+)", Name = "User", PreloadPath = "/user/1001")]
[KeepAlive(CacheMode.ByPath)]
[RouteMeta("Title", "用户详情")]
public partial class UserViewModel : ViewModelBase, IBeforeRouteLeave, IBeforeRouteUpdate
{
    // 构造时取得窗口自己的路由器，后续命令直接使用保存的实例。
    private readonly IRouter _router = UseRouter();

    [ObservableProperty] public partial bool BlockLeave { get; set; }
    [ObservableProperty] public partial bool BlockUpdate { get; set; }

    /// <summary>按路径缓存时，切换用户或离开详情页都会检查当前实例能否离开。</summary>
    /// <param name="to">准备进入的路由。</param>
    /// <param name="from">当前用户所在的路由。</param>
    public Task<NavigationGuardResult> BeforeRouteLeaveAsync(RouteContext to, RouteContext from) =>
        Task.FromResult(BlockLeave ? NavigationGuard.Cancel() : NavigationGuard.Allow());

    /// <summary>同一用户切换子页面或查询参数时，在写入新参数前检查能否复用当前实例。</summary>
    /// <param name="to">包含新参数和子页面的目标路由。</param>
    /// <param name="from">更新前的路由。</param>
    public Task<NavigationGuardResult> BeforeRouteUpdateAsync(RouteContext to, RouteContext from) =>
        Task.FromResult(BlockUpdate ? NavigationGuard.Cancel() : NavigationGuard.Allow());

    /// <summary>即使用户详情页被复用，子页面变化时 Route.Name 也会更新。</summary>
    public RouteRef Route { get; } = UseRoute();

    /// <summary>用首页替换当前历史项。</summary>
    [RelayCommand]
    private async Task ReplaceHomeAsync() => await _router.ReplaceAsync("/home");

    /// <summary>由路径中的 id 填充。</summary>
    [RouteParam("id"), ObservableProperty, NotifyPropertyChangedFor(nameof(ActivityRoute))]
    public partial int UserId { get; set; }

    /// <summary>传入当前用户编号，直接进入第三级登录记录。</summary>
    public RouteLocation ActivityRoute => Routes.LoginHistory(UserId);

    /// <summary>缺少 tab 时恢复初始选项卡。</summary>
    [RouteQuery("tab"), ObservableProperty] public partial string Tab { get; set; } = "基本资料";

    /// <summary>不同用户的草稿随各自页面缓存。</summary>
    [ObservableProperty] public partial string Draft { get; set; } = "";
}
