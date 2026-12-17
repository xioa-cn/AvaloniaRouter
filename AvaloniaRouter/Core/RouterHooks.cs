using System.Runtime.CompilerServices;
using Avalonia;

namespace AvaloniaRouter;

/// <summary>在页面或模型的构造阶段通过 using static AvaloniaRouter.RouterHooks 获取路由上下文。</summary>
public static class RouterHooks {
    // 按异步调用链隔离工厂上下文。不同窗口同时加载时不会相互覆盖。
    private static readonly AsyncLocal<Scope?> Active = new();
    private static readonly ConditionalWeakTable<IRouter, RouteRef> Routes = new();

    /// <summary>获取正在创建当前页面的路由器。请在构造时保存结果供命令使用。</summary>
    public static IRouter UseRouter() => Current.Router;

    /// <summary>构造阶段创建可绑定的链接，页面释放时自动注销。</summary>
    /// <param name="target">路径或命名地址。</param>
    /// <param name="replace">是否替换当前历史项。</param>
    public static RouteLinkState UseLink(RouteLocation target, bool replace = false) {
        var scope = Current;
        var link = scope.Router.UseLink(target, replace);
        scope.Page.TrackLink(link);
        return link;
    }

    /// <summary>创建独立链接，调用方负责 Dispose。</summary>
    /// <param name="router">当前窗口的路由器。</param>
    /// <param name="target">路径或命名地址。</param>
    /// <param name="replace">是否替换当前历史项。</param>
    public static RouteLinkState UseLink(this IRouter router, RouteLocation target, bool replace = false) =>
        new(router, target, replace);

    /// <summary>使用自定义激活规则创建链接，精确激活与完整地址判断仍独立计算。</summary>
    /// <param name="router">链接所属区域。</param>
    /// <param name="target">相对地址、绝对地址或命名路由。</param>
    /// <param name="activeRule">依次接收当前地址和目标地址。</param>
    /// <param name="replace">是否覆盖当前历史。</param>
    public static RouteLinkState UseLink(this IRouter router, RouteLocation target,
        Func<RouteContext, RouteContext, bool> activeRule, bool replace = false) => new(router, target, replace, activeRule);

    /// <summary>在页面或控制器构造时注册离开守卫。先检查子页，再检查父页，释放返回值可提前注销。</summary>
    /// <param name="guard">接收目标和来源，在离开当前实例前异步决定是否允许导航。</param>
    public static IDisposable OnBeforeRouteLeave(RouteGuard guard) {
        ArgumentNullException.ThrowIfNull(guard);
        return OnBeforeRouteLeave((to, from, _) => guard(to, from));
    }

    /// <summary>在页面创建时登记可取消的离开守卫。</summary>
    /// <param name="guard">接收目标、来源和本轮导航取消令牌的委托。</param>
    public static IDisposable OnBeforeRouteLeave(CancellableRouteGuard guard) =>
        Router.Subscribe(Current.Page.LeaveGuards, guard);

    /// <summary>为当前页面注册同步离开守卫。</summary>
    /// <param name="guard">接收目标和来源，返回允许、取消或重定向。</param>
    public static IDisposable OnBeforeRouteLeave(Func<RouteContext, RouteContext, NavigationGuardResult> guard) {
        ArgumentNullException.ThrowIfNull(guard);
        return OnBeforeRouteLeave((to, from) => Task.FromResult(guard(to, from)));
    }

    /// <summary>在页面或控制器构造时注册复用守卫。在参数写入前执行，释放返回值可提前注销。</summary>
    /// <param name="guard">接收目标和来源，异步检查新参数或下一级路由。</param>
    public static IDisposable OnBeforeRouteUpdate(RouteGuard guard) {
        ArgumentNullException.ThrowIfNull(guard);
        return OnBeforeRouteUpdate((to, from, _) => guard(to, from));
    }

    /// <summary>在页面创建时登记可取消的更新守卫。</summary>
    /// <param name="guard">接收目标、来源和本轮导航取消令牌的委托。</param>
    public static IDisposable OnBeforeRouteUpdate(CancellableRouteGuard guard) =>
        Router.Subscribe(Current.Page.UpdateGuards, guard);

    /// <summary>为当前页面注册同步复用守卫。</summary>
    /// <param name="guard">接收目标和来源，返回允许、取消或重定向。</param>
    public static IDisposable OnBeforeRouteUpdate(Func<RouteContext, RouteContext, NavigationGuardResult> guard) {
        ArgumentNullException.ThrowIfNull(guard);
        return OnBeforeRouteUpdate((to, from) => Task.FromResult(guard(to, from)));
    }

    /// <summary>构造时提供本次目标，创建后的同一引用会随成功的导航更新。</summary>
    public static RouteRef UseRoute() {
        var scope = Current;
        return scope.Page.GetRouteRef(scope.Router, scope.Route);
    }

    /// <summary>从控件所在的逻辑树获取路由器。未挂载的页面在构造时使用工厂上下文。</summary>
    /// <param name="element">当前页面或其子控件。</param>
    public static IRouter UseRouter(this StyledElement element) => Router.GetInstance(element) ?? UseRouter();

    /// <summary>获取控件所在路由作用域的动态路由信息。</summary>
    /// <param name="element">当前页面或其子控件。</param>
    public static RouteRef UseRoute(this StyledElement element) =>
        Router.GetInstance(element) is { } router ? router.UseRoute() : UseRoute();

    /// <summary>为已有的路由器获取稳定的可绑定引用，适合根视图模型或通过 DI 获取路由器的场景。</summary>
    /// <param name="router">所属窗口的路由器。</param>
    public static RouteRef UseRoute(this IRouter router) => Routes.GetValue(router, static key => new RouteRef(key));

    private static Creation Current => Active.Value?.Creation ??
        throw new InvalidOperationException("请在路由创建页面或视图模型时调用 UseRouter()/UseRoute() 并保存返回值，或从已挂载的控件获取路由。");

    internal static IDisposable Enter(RoutePage page, RouteFactoryContext context) =>
        new Scope(new Creation(page, context.Router, context.Route));

    private sealed record Creation(RoutePage Page, IRouter Router, RouteContext Route);

    private sealed class Scope : IDisposable {
        private readonly Scope? _parent;
        public Creation? Creation { get; private set; }

        public Scope(Creation creation) {
            Creation = creation;
            _parent = Active.Value;
            Active.Value = this;
        }

        public void Dispose() {
            // 构造函数启动的后台任务可能继承执行上下文，退出时同时撤销它们的临时访问权。
            Creation = null;
            Active.Value = _parent;
        }
    }
}
