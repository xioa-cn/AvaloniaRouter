using Avalonia.Animation;
using System.Diagnostics.CodeAnalysis;
using Avalonia.Controls;
using System.Linq.Expressions;
using System.Reflection;

namespace AvaloniaRouter;

/// <summary>按注册顺序收集路由，静态路径优先于动态路径。</summary>
public sealed class RouteBuilder {
    internal List<RouteRecord> Records { get; } = [];

    /// <summary>生成可交给 RouterOptions 的独立路由列表。</summary>
    public List<RouteRecord> Build() => [.. Records];

    /// <summary>追加一条声明式记录并返回其配置器。</summary>
    /// <param name="route">待注册的路由记录。</param>
    public RouteRecordBuilder Add(RouteRecord route) {
        Records.Add(route);
        return new(route);
    }

    /// <summary>注册路径。通过 Controller 指定模型，省略时沿用父级数据上下文。</summary>
    /// <param name="path">顶层 / 表示应用首页，子级 / 和空字符串都表示本级首页，其他相对路径追加到父路径。</param>
    public RouteRecordBuilder Map(string path) => Add(new() { Path = path });

    /// <summary>注册重定向，不为中间地址增加历史记录。</summary>
    /// <param name="path">路径模板，子路由可以使用相对路径。</param>
    /// <param name="target">目标路径，可引用源路径中的参数。</param>
    public RouteRecordBuilder Redirect(string path, string target) => Add(new() { Path = path, Redirect = target });

    /// <summary>根据来源参数动态决定目标，支持命名地址。</summary>
    /// <param name="path">来源模板。</param>
    /// <param name="target">根据来源快照计算地址的函数。</param>
    public RouteRecordBuilder Redirect(string path, Func<RouteContext, RouteLocation> target) => Map(path).Redirect(target);

    /// <summary>重定向到指定的命名地址。</summary>
    /// <param name="path">来源模板。</param>
    /// <param name="target">命名地址及参数。</param>
    public RouteRecordBuilder Redirect(string path, RouteLocation target) => Map(path).Redirect(target);

    /// <summary>注册未匹配任何具体路径时的兜底视图。</summary>
    /// <typeparam name="TView">兜底页面类型。</typeparam>
    public RouteRecordBuilder Fallback<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TView>()
        where TView : Control => Map("/:pathMatch(.*)*").Component<TView>();
}

/// <summary>在确定主模型类型后，使用强类型委托将多个子模型装配到同一个页面。</summary>
/// <typeparam name="TModel">页面的主视图模型。</typeparam>
/// <param name="record">正在注册的路由。</param>
public sealed class ModelRouteBuilder<TModel>(RouteRecord record) : RouteBuilderBase<ModelRouteBuilder<TModel>>(record) where TModel : class {
    /// <summary>将路由派生值绑定到主控制器属性，复用页面时重新计算，导航失败时一起回滚。</summary>
    /// <param name="property">直接选择可读写的公开属性，例如 vm => vm.Title。</param>
    /// <param name="value">根据目标路由计算属性值。</param>
    public ModelRouteBuilder<TModel> Props<TValue>(Expression<Func<TModel, TValue>> property, Func<RouteContext, TValue> value) {
        ArgumentNullException.ThrowIfNull(value);
        // 只取表达式携带的属性信息，不调用 Compile，不生成动态代码。
        if (property.Body is not MemberExpression { Member: PropertyInfo info } member ||
            member.Expression != property.Parameters[0] || info.SetMethod?.IsPublic != true || info.GetMethod?.IsPublic != true)
            throw new ArgumentException(RouterMessages.Format(RouterMessage.InvalidProperty), nameof(property));
        if (Record.Props.Any(p => p.Property == info)) throw new ArgumentException(RouterMessages.Format(RouterMessage.DuplicateMapping, info.Name));
        Record.Props.Add(new(info, route => value(route)));
        return this;
    }

    /// <summary>在设置页面 DataContext 前，将子视图模型赋给主视图模型的属性。可多次调用以设置不同属性。</summary>
    /// <typeparam name="TChild">由路由工厂创建的子视图模型类型。</typeparam>
    /// <param name="assign">接收主模型和子模型，通常将子模型赋给主模型的属性。</param>
    public ModelRouteBuilder<TModel> AssignChildController<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors |
                                    DynamicallyAccessedMemberTypes.PublicProperties)] TChild>(
        Action<TModel, TChild> assign) where TChild : class => AssignChildController(assign, key: null);

    /// <summary>从当前组件工厂按键解析子模型，再赋给主模型的属性。</summary>
    /// <typeparam name="TChild">子视图模型的服务类型。</typeparam>
    /// <param name="assign">接收主模型和解析出的子模型的赋值委托。</param>
    /// <param name="key">子模型独立的服务键，null 表示普通注册。</param>
    public ModelRouteBuilder<TModel> AssignChildController<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors |
                                    DynamicallyAccessedMemberTypes.PublicProperties)] TChild>(
        Action<TModel, TChild> assign, object? key) where TChild : class {
        ArgumentNullException.ThrowIfNull(assign);
        Record.ChildModels.Add(new(typeof(TChild), key, (owner, child) => assign((TModel)owner, (TChild)child)));
        return this;
    }
}

/// <summary>不同注册阶段共享同一条记录，配置方法保留当前构建器类型。</summary>
/// <typeparam name="TSelf">当前构建器，保留 Controller 后主模型的类型信息。</typeparam>
/// <param name="record">正在编辑的路由记录。</param>
public abstract partial class RouteBuilderBase<TSelf>(RouteRecord record) where TSelf : RouteBuilderBase<TSelf> {
    protected RouteRecord Record => record;
    private TSelf Self => (TSelf)this;

    /// <summary>访问本层地址时重定向到默认子页，子路由仍正常匹配。</summary>
    /// <param name="target">重定向地址，可引用路径参数。</param>
    public TSelf Redirect(string target) {
        record.Redirect = target;
        record.RedirectTo = null;
        return Self;
    }

    /// <summary>访问本层时计算重定向目标。</summary>
    /// <param name="target">以来源快照为输入的地址工厂。</param>
    public TSelf Redirect(Func<RouteContext, RouteLocation> target) {
        ArgumentNullException.ThrowIfNull(target);
        record.Redirect = null;
        record.RedirectTo = target;
        return Self;
    }

    /// <summary>指定命名地址或路径重定向。</summary>
    /// <param name="target">重定向目标。</param>
    public TSelf Redirect(RouteLocation target) => Redirect(_ => target);

    /// <summary>设置是否严格区分路径末尾的斜杠。</summary>
    /// <param name="enabled">覆盖全局严格匹配设置。</param>
    public TSelf Strict(bool enabled = true) { record.Strict = enabled; return Self; }

    /// <summary>设置路径大小写敏感性。</summary>
    /// <param name="enabled">覆盖全局大小写设置。</param>
    public TSelf Sensitive(bool enabled = true) { record.Sensitive = enabled; return Self; }

    /// <summary>为同级命名出口配置独立页面和控制器，复用主出口的生命周期和缓存键。</summary>
    /// <param name="name">RouterView 的 Outlet 名。</param>
    /// <param name="configure">在该出口配置 Controller、Component、Props 和子控制器。</param>
    public TSelf Outlet(string name, Action<RouteRecordBuilder> configure) {
        EnsureAvailable(name);
        if (name == "default") throw new ArgumentException(RouterMessages.Format(RouterMessage.DefaultOutlet), nameof(name));
        var outlet = new RouteRecord { Path = record.Path };
        configure(new RouteRecordBuilder(outlet));
        RouteViews.ValidateOutlet(outlet);
        record.Outlets.Add(name, outlet);
        return Self;
    }

    /// <summary>首次导航通过前置守卫后才创建页面。这是默认策略。</summary>
    public TSelf Lazy() {
        record.LoadMode = RouteLoadMode.Lazy;
        record.PreloadPath = null;
        return Self;
    }

    /// <summary>在 CreateAsync 或批量 PreloadAsync 期间提前创建页面，首次进入时复用。</summary>
    /// <param name="path">实际完整地址。静态路由可省略，动态路由例如 /user/1001。</param>
    public TSelf Preload(string? path = null) {
        record.LoadMode = RouteLoadMode.Preload;
        record.PreloadPath = path;
        return Self;
    }

    /// <summary>设置用于反向生成地址的唯一路由名。</summary>
    /// <param name="name">区分大小写的路由名。</param>
    public TSelf Name(string name) {
        record.Name = name;
        return Self;
    }

    /// <summary>为相同路由增加入口，保留访问时的地址。</summary>
    /// <param name="paths">与原路径参数一致的别名模板。</param>
    public TSelf Alias(params string[] paths) {
        record.Alias = paths;
        return Self;
    }

    /// <summary>设置页面标题。</summary>
    /// <param name="title">作为 Meta.Title 暴露的标题。</param>
    public TSelf Title(string title) => Meta("Title", title);

    /// <summary>写入元信息。子路由的同名键覆盖父级。</summary>
    /// <param name="key">元信息键。</param>
    /// <param name="value">关联的业务数据。</param>
    public TSelf Meta(string key, object? value) {
        record.Meta[key] = value;
        return Self;
    }

    /// <summary>设置当前页面离场时独立运行的动画。</summary>
    /// <param name="transition">只处理离开元素，进入元素为 null。</param>
    public TSelf LeaveTransition(IPageTransition transition) {
        record.LeaveTransition = transition;
        return Self;
    }

    /// <summary>覆盖出口的默认页面动画。</summary>
    /// <param name="transition">进入本路由时的切换动画。</param>
    public TSelf Transition(IPageTransition transition) {
        record.Transition = transition;
        return Self;
    }

    /// <summary>进入此记录时执行可取消守卫，保持和其他守卫相同的登记顺序。</summary>
    /// <param name="guard">接收目标、来源和导航令牌的守卫。</param>
    public TSelf BeforeEnter(CancellableRouteGuard guard) {
        ArgumentNullException.ThrowIfNull(guard);
        record.BeforeEnterGuards.Add(guard);
        return Self;
    }

    /// <summary>设置仅在进入此路由记录时执行的守卫。</summary>
    /// <param name="guard">依次接收目标和来源快照，返回守卫决定。</param>
    public TSelf BeforeEnter(RouteGuard guard) {
        ArgumentNullException.ThrowIfNull(guard);
        record.BeforeEnterGuards.Add(guard);
        return Self;
    }

    /// <summary>设置仅在进入此路由记录时执行的守卫。</summary>
    /// <param name="guard">依次接收目标和来源快照，返回守卫决定。</param>
    public TSelf BeforeEnter(Func<RouteContext, RouteContext, NavigationGuardResult> guard) =>
        BeforeEnter((to, from) => Task.FromResult(guard(to, from)));

    /// <summary>选择离屏页面的复用方式。</summary>
    /// <param name="mode">默认按路由记录复用，按路径缓存可隔离不同参数的页面。</param>
    public TSelf KeepAlive(CacheMode mode = CacheMode.ByRoute) {
        record.CacheMode = mode;
        record.Meta.KeepAlive = mode != CacheMode.None;
        return Self;
    }

    /// <summary>为本记录设置离屏有效期和配额，优先于全局规则。</summary>
    /// <param name="rule">有效期从离开活动链或预加载完成时开始计算。</param>
    public TSelf Cache(RouteCacheRule rule) {
        ArgumentNullException.ThrowIfNull(rule);
        record.CacheRule = rule;
        return Self;
    }

    /// <summary>按自定义键缓存页面。</summary>
    /// <param name="key">从目标路由计算同一路由记录内的缓存键。</param>
    public TSelf KeepAlive(Func<RouteContext, string> key) {
        record.CacheKey = key;
        return KeepAlive(CacheMode.Custom);
    }

    /// <summary>配置下一级路由。</summary>
    /// <param name="configure">向独立子路由表注册页面的委托。</param>
    public TSelf Children(Action<RouteBuilder> configure) {
        var children = new RouteBuilder();
        configure(children);
        record.Children.AddRange(children.Records);
        return Self;
    }
}
