using System.Diagnostics.CodeAnalysis;
using Avalonia.Controls;

namespace AvaloniaRouter;

/// <summary>同一层的默认视图与命名视图作为整体创建、缓存和释放。</summary>
internal sealed class RoutePage(RouteDefinition record, string key) : IAsyncDisposable {
    public RouteDefinition Record => record;
    public string Key => key;
    public string Path { get; set; } = "";
    internal long CachedAt { get; set; }
    /// <summary>未使用的预加载页只允许由相同目标首次领取，避免不同参数的工厂结果串用。</summary>
    public RouteContext? PreloadedFor { get; set; }
    public Dictionary<string, Control> Views { get; } = [];
    private readonly List<object> _owned = [];
    internal RouteBindings Bindings { get; } = new();
    private RouteRef? _routeRef;

    // 守卫跟随页面实例。预加载、离屏缓存中的页面不会进入活动守卫链。
    internal List<CancellableRouteGuard> LeaveGuards { get; } = [];
    internal List<CancellableRouteGuard> UpdateGuards { get; } = [];

    internal IEnumerable<CancellableRouteGuard> BeforeLeave() => Targets.OfType<IBeforeRouteLeave>()
        .Select(g => new CancellableRouteGuard(g.BeforeRouteLeaveAsync)).Concat(LeaveGuards);

    internal IEnumerable<CancellableRouteGuard> BeforeUpdate() => Targets.OfType<IBeforeRouteUpdate>()
        .Select(g => new CancellableRouteGuard(g.BeforeRouteUpdateAsync)).Concat(UpdateGuards);

    /// <summary>按需创建，同一页面的视图和视图模型共享初始目标，页面淘汰时解除订阅。</summary>
    internal RouteRef GetRouteRef(IRouter router, RouteContext target) => _routeRef ??= new RouteRef(router, target);

    internal void ActivateRouteRef() => _routeRef?.Activate();
    internal void TrackLink(RouteLinkState link) => _owned.Add(link);

    public IEnumerable<object> Targets => Bindings.Models.Concat(Views.Values.SelectMany(view =>
            view.DataContext is { } vm && view.IsSet(Control.DataContextProperty) ? new object[] { vm, view } : [view]))
        .Distinct(ReferenceEqualityComparer.Instance);

    /// <summary>按层计算缓存键，切换子路由时保留相同父路径的页面。</summary>
    /// <param name="route">当前层的记录。</param>
    /// <param name="target">目标快照。</param>
    /// <param name="depth">当前记录在匹配链中的索引。</param>
    public static string KeyFor(RouteDefinition route, RouteContext target, int depth) => route.EffectiveCache switch {
        CacheMode.ByPath => target.MatchedPaths[depth],
        CacheMode.ByFullPath => target.FullPath,
        CacheMode.Custom => route.Policy.CacheKey!(target),
        _ => ""
    };

    /// <summary>使用调用方配置的工厂创建页面，记录各对象的释放责任。</summary>
    /// <param name="context">当前导航上下文，异步工厂可观察其中的取消令牌。</param>
    public async Task LoadAsync(RouteFactoryContext context) {
        // 先登记作用域，逆序清理时让它最后释放，覆盖工厂失败、预加载及缓存淘汰。
        if (record.HasViews && context.ComponentFactory.CreatePageScope(context.Router) is { } pageScope) {
            _owned.Add(pageScope);
            context = context with { ComponentFactory = pageScope.Factory };
        }
        using var scope = RouterHooks.Enter(this, context);
        object Track(RouteInstance component) {
            if (component.Instance == null) throw new InvalidOperationException(RouterMessages.Format(RouterMessage.NullInstance, record.Path));
            if (component.OwnedByRouter && !_owned.Any(item => ReferenceEquals(item, component.Instance)))
                _owned.Add(component.Instance);
            return component.Instance;
        }

        // 仅在加载时解析服务。预加载、普通导航和命名出口共用同一条解析与释放路径。
        object Create([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type type,
            object? serviceKey) => Track(serviceKey is null
                ? context.ComponentFactory.Create(type)
                : context.ComponentFactory.CreateKeyed(type, serviceKey));

        await LoadOutlet("default", record.Views);
        foreach (var (name, outlet) in record.Views.Outlets) {
            context.CancellationToken.ThrowIfCancellationRequested();
            await LoadOutlet(name, outlet.Views);
        }

        async Task LoadOutlet(string outletName, RouteViews record) {
            if (record.Factory != null) {
                var control = await record.Factory(context);
                Track(new(control));
                Views.Add(outletName, control);
            }
            else if (record.Component is { } view) Views.Add(outletName, (Control)Create(view, record.ComponentKey));

            foreach (var (name, component) in record.Components)
                Views.Add(name, (Control)Create(component.Type, component.Key));
            foreach (var (name, factory) in record.ViewFactories) {
                context.CancellationToken.ThrowIfCancellationRequested();
                Views.Add(name == "default" ? outletName : name, (Control)Track(await factory(context)));
            }

            if (record.ViewModel is not { } model) return;
            context.CancellationToken.ThrowIfCancellationRequested();
            var primary = record.ControllerFactory == null
                ? Create(model, record.ControllerKey)
                : Track(await record.ControllerFactory(context));
            context.CancellationToken.ThrowIfCancellationRequested();
            Bindings.BindModel(primary, model, record.Props);
            foreach (var binding in record.ChildModels) {
                var child = Create(binding.ModelType, binding.Key);
                binding.Assign(primary, child);
                Bindings.BindModel(child, binding.ModelType);
            }
            // 主模型和子模型全部就绪后再发布 DataContext，首次绑定即可读取完整属性链。
            Views[outletName].DataContext = primary;
        }
    }

    public async ValueTask DisposeAsync() {
        _routeRef?.Detach();
        LeaveGuards.Clear();
        UpdateGuards.Clear();
        List<Exception>? errors = null;
        foreach (var item in _owned.AsEnumerable().Reverse()) {
            try {
                if (item is IAsyncDisposable asyncDisposable) await asyncDisposable.DisposeAsync();
                else if (item is IDisposable disposable) disposable.Dispose();
            }
            catch (Exception error) { (errors ??= []).Add(error); }
        }

        _owned.Clear();
        if (errors != null) throw new AggregateException(RouterMessages.Format(RouterMessage.PageDisposal, Record.Path), errors);
    }
}
