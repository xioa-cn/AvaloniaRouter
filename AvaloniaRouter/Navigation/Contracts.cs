using System.ComponentModel;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;

namespace AvaloniaRouter;

/// <summary>一次导航的结束原因。只有成功时才会提交历史和当前页面。</summary>
public enum NavigationStatus {
    Success,
    Duplicate,
    Cancelled,
    Superseded,
    NotFound,
    OutOfRange,
    RedirectLoop,
    Error,
    /// <summary>目标模板的正则匹配超过时间上限，Error 保存原始异常。</summary>
    MatchTimeout
}

/// <summary>导航结果。失败时 Route 指向仍然生效的页面。</summary>
/// <param name="Status">导航结束原因。</param>
/// <param name="Route">已提交的路由快照。</param>
/// <param name="Error">解析或执行时的异常。</param>
public sealed record NavigationResult(NavigationStatus Status, RouteContext Route, Exception? Error = null) {
    public bool Succeeded => Status == NavigationStatus.Success;
}

/// <summary>导航守卫的决定。</summary>
/// <param name="Allowed">是否继续当前导航。</param>
/// <param name="RedirectTo">取消当前目标并转向此地址。</param>
public sealed record NavigationGuardResult(bool Allowed, RouteLocation? RedirectTo = null);

public static class NavigationGuard {
    public static NavigationGuardResult Allow() => new(true);
    public static NavigationGuardResult Cancel() => new(false);
    /// <summary>终止当前匹配流程并重新解析目标。</summary>
    /// <param name="target">重定向后的路径或命名路由。</param>
    public static NavigationGuardResult Redirect(RouteLocation target) => new(false, target);
}

/// <summary>异步守卫返回允许、取消或重定向。</summary>
/// <param name="to">准备进入的路由。</param>
/// <param name="from">当前已提交的路由，首次导航时为空快照。</param>
public delegate Task<NavigationGuardResult> RouteGuard(RouteContext to, RouteContext from);

/// <summary>可协作取消的异步守卫。请将令牌传给弹窗、网络请求等耗时操作。</summary>
/// <param name="to">待进入的目标快照。</param>
/// <param name="from">导航开始时的活动快照。</param>
/// <param name="cancellationToken">主动取消、新导航取代、路由表变化或路由器关闭时取消。</param>
public delegate Task<NavigationGuardResult> CancellableRouteGuard(
    RouteContext to, RouteContext from, CancellationToken cancellationToken);

/// <summary>按登记顺序混合保存普通守卫和可取消守卫。</summary>
public sealed class RouteGuardCollection : System.Collections.ObjectModel.Collection<CancellableRouteGuard> {
    /// <summary>将原有的双参数守卫适配成统一签名。</summary>
    /// <param name="guard">无需取消令牌的守卫。</param>
    public void Add(RouteGuard guard) {
        ArgumentNullException.ThrowIfNull(guard);
        Add((to, from, _) => guard(to, from));
    }
}

/// <remarks>路由器统一调用含取消令牌的三参方法，默认转发至双参实现。
/// 只实现三参方法时，直接调用双参方法会抛出 NotSupportedException。无取消需求时请传 CancellationToken.None。</remarks>
public interface IBeforeRouteLeave {
    /// <summary>检查是否允许离开页面。</summary>
    /// <param name="to">待进入的目标快照。</param>
    /// <param name="from">当前生效的快照。</param>
    Task<NavigationGuardResult> BeforeRouteLeaveAsync(RouteContext to, RouteContext from) =>
        throw new NotSupportedException(RouterMessages.Format(RouterMessage.LeaveGuard));

    /// <summary>导航时优先调用此重载。仅实现原双参数方法也可正常使用。</summary>
    /// <param name="to">待进入的目标快照。</param>
    /// <param name="from">当前已提交的快照。</param>
    /// <param name="cancellationToken">本轮导航的取消令牌。</param>
    Task<NavigationGuardResult> BeforeRouteLeaveAsync(RouteContext to, RouteContext from,
        CancellationToken cancellationToken) => BeforeRouteLeaveAsync(to, from);
}

/// <remarks>路由器统一调用含取消令牌的三参方法，默认转发至双参实现。
/// 只实现三参方法时，直接调用双参方法会抛出 NotSupportedException。无取消需求时请传 CancellationToken.None。</remarks>
public interface IBeforeRouteUpdate {
    /// <summary>检查复用页面时的参数变化。</summary>
    /// <param name="to">待进入的目标快照。</param>
    /// <param name="from">当前生效的快照。</param>
    Task<NavigationGuardResult> BeforeRouteUpdateAsync(RouteContext to, RouteContext from) =>
        throw new NotSupportedException(RouterMessages.Format(RouterMessage.UpdateGuard));

    /// <summary>导航时优先调用此重载。仅实现原双参数方法也可正常使用。</summary>
    /// <param name="to">待进入的目标快照。</param>
    /// <param name="from">当前已提交的快照。</param>
    /// <param name="cancellationToken">本轮导航的取消令牌。</param>
    Task<NavigationGuardResult> BeforeRouteUpdateAsync(RouteContext to, RouteContext from,
        CancellationToken cancellationToken) => BeforeRouteUpdateAsync(to, from);
}

/// <remarks>路由器统一调用含取消令牌的三参方法，默认转发至双参实现。
/// 只实现三参方法时，直接调用双参方法会抛出 NotSupportedException。无取消需求时请传 CancellationToken.None。</remarks>
public interface IBeforeRouteEnter {
    /// <summary>检查是否允许进入刚加载的页面。</summary>
    /// <param name="to">待进入的目标快照。</param>
    /// <param name="from">当前生效的快照。</param>
    Task<NavigationGuardResult> BeforeRouteEnterAsync(RouteContext to, RouteContext from) =>
        throw new NotSupportedException(RouterMessages.Format(RouterMessage.EnterGuard));

    /// <summary>导航时优先调用此重载。仅实现原双参数方法也可正常使用。</summary>
    /// <param name="to">待进入的目标快照。</param>
    /// <param name="from">当前已提交的快照。</param>
    /// <param name="cancellationToken">本轮导航的取消令牌。</param>
    Task<NavigationGuardResult> BeforeRouteEnterAsync(RouteContext to, RouteContext from,
        CancellationToken cancellationToken) => BeforeRouteEnterAsync(to, from);
}

public interface IRouteEnter {
    /// <summary>进入页面后执行。</summary>
    /// <param name="route">当前生效的快照。</param>
    void OnRouteEnter(RouteContext route);
}

public interface IRouteUpdate {
    /// <summary>复用页面的参数已更新。</summary>
    /// <param name="route">当前生效的快照。</param>
    void OnRouteUpdate(RouteContext route);
}

public interface IRouteLeave {
    /// <summary>离开当前页面后执行。</summary>
    /// <param name="route">离开前的快照。</param>
    void OnRouteLeave(RouteContext route);
}

public interface IRouteActivated {
    /// <summary>重新激活离屏缓存页面。</summary>
    /// <param name="route">当前生效的快照。</param>
    void OnRouteActivated(RouteContext route);
}

public interface IRouteDeactivated {
    /// <summary>页面离开并转入缓存。</summary>
    /// <param name="route">离开前的快照。</param>
    void OnRouteDeactivated(RouteContext route);
}

/// <summary>每个窗口或作用域持有自己的路由器。导航及路由表变更应在 UI 线程发起。</summary>
public interface IRouter : IRouteNavigator, IRouteTable, IRouteGuards, IAsyncDisposable {
    RouteCache Cache { get; }
    IRouterHistory History { get; }
    ICommand BackCommand { get; }
    ICommand ForwardCommand { get; }
    ICommand PushCommand { get; }

    /// <summary>将当前路由器安装到窗口或局部控件树，子控件可通过继承属性获取同一个实例。</summary>
    /// <param name="root">逻辑树根节点。安装只建立关联，首次导航由调用方发起。</param>
    void Install(StyledElement root);
    /// <summary>按注册配置依次预加载页面，不切换路由、不执行守卫、不修改历史。</summary>
    /// <param name="cancellationToken">取消未完成的预加载。</param>
    Task PreloadAsync(CancellationToken cancellationToken = default);

    /// <summary>提前创建指定地址的完整页面链，实际导航时仍执行全部守卫。</summary>
    /// <param name="target">具体路径或带参数的命名路由。</param>
    /// <param name="cancellationToken">取消未完成的预加载。</param>
    Task PreloadAsync(RouteLocation target, CancellationToken cancellationToken = default);
    /// <summary>取得正在显示的页面，未命中时返回 null。</summary>
    /// <param name="depth">从零开始的可视深度，不计算无组件父路由。</param>
    /// <param name="outlet">出口名称，缺省为 default。</param>
    Control? GetView(int depth = 0, string outlet = "default");
}

/// <summary>面向页面和命令的导航能力，不包含路由表修改、服务释放或窗口安装。</summary>
public interface IRouteNavigator : INotifyPropertyChanged {
    /// <summary>根出口展示的临时加载或错误内容。</summary>
    Control? NavigationFeedback => null;

    RouteContext CurrentRoute { get; }
    bool CanGoBack { get; }
    bool CanGoForward { get; }
    bool IsNavigating { get; }
    bool IsBackNavigation { get; }
    /// <summary>等待首次导航成功。预加载不算作首次导航。</summary>
    /// <param name="cancellationToken">仅取消本次等待。</param>
    Task IsReadyAsync(CancellationToken cancellationToken = default);
    /// <summary>只匹配地址，不执行守卫、不创建页面。</summary>
    /// <param name="target">路径字符串或命名路由目标。</param>
    RouteContext Resolve(RouteLocation target);
    /// <summary>追加历史并丢弃前进分支。</summary>
    /// <param name="target">路径或包含参数、查询和状态的目标。</param>
    /// <param name="cancellationToken">在提交前取消本次导航。</param>
    Task<NavigationResult> PushAsync(RouteLocation target, CancellationToken cancellationToken = default);

    /// <summary>替换当前历史项。</summary>
    /// <param name="target">替换后的目标。</param>
    /// <param name="cancellationToken">在提交前取消本次导航。</param>
    Task<NavigationResult> ReplaceAsync(RouteLocation target, CancellationToken cancellationToken = default);

    /// <summary>后退一个历史项。</summary>
    /// <param name="cancellationToken">提交前可取消导航。</param>
    Task<NavigationResult> BackAsync(CancellationToken cancellationToken = default);
    /// <summary>前进一个历史项。</summary>
    /// <param name="cancellationToken">提交前可取消导航。</param>
    Task<NavigationResult> ForwardAsync(CancellationToken cancellationToken = default);

    /// <summary>相对当前历史位置移动，越界或守卫取消时不移动游标。</summary>
    /// <param name="delta">负数后退，正数前进。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    Task<NavigationResult> GoAsync(int delta, CancellationToken cancellationToken = default);
}

/// <summary>面向插件模块的路由注册、查询和卸载能力。</summary>
public interface IRouteTable {
    /// <summary>路由表变更序号，供链接重新解析动态路由。</summary>
    int RoutesVersion { get; }
    /// <summary>追加顶层路由。</summary>
    /// <param name="record">新路由配置。</param>
    IDisposable AddRoute(RouteRecord record);
    /// <summary>动态注册子路由。</summary>
    /// <param name="parentName">父路由名称。</param>
    /// <param name="record">子路由记录。</param>
    IDisposable AddRoute(string parentName, RouteRecord record);
    /// <summary>批量注册并返回卸载句柄。校验失败时整个批次回滚。</summary>
    /// <param name="records">同一批新增的记录。</param>
    /// <param name="parentName">可选的挂载父节点。</param>
    IDisposable AddRoutes(IEnumerable<RouteRecord> records, string? parentName = null);
    /// <summary>移除全部注册记录，当前视图保留到下一次成功导航。</summary>
    void ClearRoutes();
    /// <summary>等待路由表变更和注册句柄注销触发的离屏页清理。清理异常由 OnError 或 Trace 报告。</summary>
    Task WaitForRouteCleanupAsync();
    /// <summary>移除指定路由及其子树。</summary>
    /// <param name="name">待删除的路由名。</param>
    bool RemoveRoute(string name);
    /// <summary>判断是否已经注册指定路由。</summary>
    /// <param name="name">要查找的路由名。</param>
    bool HasRoute(string name);
    /// <summary>按匹配优先级返回去除别名重复项的只读快照。路由表变更后需重新获取。</summary>
    IReadOnlyList<RouteRecordSnapshot> GetRoutes();
}

/// <summary>面向权限、日志和错误处理的导航订阅能力。</summary>
public interface IRouteGuards {
    /// <summary>注册全局前置守卫，释放返回值即可注销。</summary>
    /// <param name="guard">依次接收目标与来源，返回允许、取消或重定向。</param>
    IDisposable BeforeEach(RouteGuard guard);
    /// <summary>注册支持协作取消的全局前置守卫。</summary>
    /// <param name="guard">按顺序接收目标、来源和本轮导航令牌的守卫。</param>
    IDisposable BeforeEach(CancellableRouteGuard guard);
    /// <summary>页面加载后、历史提交前执行，释放返回值即可注销。</summary>
    /// <param name="guard">依次接收目标与来源，返回允许、取消或重定向。</param>
    IDisposable BeforeResolve(RouteGuard guard);
    /// <summary>注册支持协作取消的全局解析守卫。</summary>
    /// <param name="guard">按顺序接收目标、来源和本轮导航令牌的守卫。</param>
    IDisposable BeforeResolve(CancellableRouteGuard guard);
    /// <summary>导航结束后通知观察者，释放返回值即可注销。</summary>
    /// <param name="hook">依次接收目标、来源和失败结果，成功时第三个参数为 null。</param>
    IDisposable AfterEach(Action<RouteContext, RouteContext, NavigationResult?> hook);
    event Action<Exception>? Error;
    /// <summary>订阅错误，释放返回的订阅即可注销。</summary>
    /// <param name="handler">处理导航或生命周期异常的回调。</param>
    IDisposable OnError(Action<Exception> handler);
}
