using System.Diagnostics.CodeAnalysis;
using Avalonia.Animation;
using Avalonia.Controls;

namespace AvaloniaRouter;

/// <summary>注册时生成的内部节点。仅路由表可以增删子节点，匹配、视图和策略在发布前固定。</summary>
internal sealed class RouteDefinition {
    public string Path { get; }
    public string? Name { get; }
    public bool? Strict { get; }
    public bool? Sensitive { get; }
    public IReadOnlyList<string> Alias { get; }
    public RouteMetadata Meta { get; }
    public RouteViews Views { get; }
    public RoutePolicy Policy { get; }
    public RouteCacheRule? CacheRule { get; }
    public List<RouteDefinition> Children { get; }
    public bool HasViews => Views.HasViews;
    public CacheMode EffectiveCache => CacheRule?.Mode ?? (Policy.CacheMode == CacheMode.None && Meta.KeepAlive
        ? CacheMode.ByRoute : Policy.CacheMode);

    /// <param name="source">构建器或手写的输入配置，不保存输入对象本身。</param>
    /// <param name="ancestors">当前递归链，防止子树循环。</param>
    /// <param name="cachePolicy">每条注册记录仅计算一次全局缓存规则。</param>
    internal RouteDefinition(RouteRecord source, HashSet<RouteRecord> ancestors,
        Func<RouteCacheContext, RouteCacheRule?>? cachePolicy = null) {
        if (!ancestors.Add(source)) throw new ArgumentException(RouterMessages.Format(RouterMessage.CyclicRoute, source.Path));
        ArgumentNullException.ThrowIfNull(source.Path);
        Path = source.Path;
        Name = source.Name;
        Strict = source.Strict;
        Sensitive = source.Sensitive;
        Alias = Array.AsReadOnly(source.Alias.ToArray());
        Meta = new RouteMetadata(new(source.Meta));
        CacheRule = source.CacheRule ?? cachePolicy?.Invoke(new(Path, Name, Meta));
        if (CacheRule?.Quota is < 0 || CacheRule?.TimeToLive <= TimeSpan.Zero)
            throw new ArgumentException(RouterMessages.Format(RouterMessage.InvalidCacheRule, Path));
        if (CacheRule?.Mode == CacheMode.Custom && source.CacheKey == null)
            throw new ArgumentException(RouterMessages.Format(RouterMessage.MissingRouteCacheKey, Path));
        Policy = new RoutePolicy(source);
        Views = new RouteViews(source, ancestors);
        Children = source.Children.Select(child => new RouteDefinition(child, ancestors, cachePolicy)).ToList();
        ancestors.Remove(source);
    }
}

/// <summary>页面和模型的创建、装配及参数映射。仅复制容器，保留调用方指定的实例、服务键和委托。</summary>
internal sealed class RouteViews {
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)]
    public Type? Component { get; }
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicProperties)]
    public Type? ViewModel { get; }
    public object? ComponentKey { get; }
    public object? ControllerKey { get; }
    public Func<RouteFactoryContext, Task<Control>>? Factory { get; }
    public Func<RouteFactoryContext, ValueTask<RouteInstance>>? ControllerFactory { get; }
    public IReadOnlyDictionary<string, RouteComponent> Components { get; }
    public IReadOnlyDictionary<string, RouteDefinition> Outlets { get; }
    public IReadOnlyDictionary<string, Func<RouteFactoryContext, ValueTask<RouteInstance>>> ViewFactories { get; }
    public IReadOnlyList<ChildModelBinding> ChildModels { get; }
    public IReadOnlyList<RouteProp> Props { get; }
    public bool HasViews { get; }

    /// <summary>构建时及时报错，发布时复查，避免调用方保留构建器后修改出口配置。</summary>
    /// <param name="outlet">只允许页面、控制器与属性装配的同层出口。</param>
    internal static void ValidateOutlet(RouteRecord outlet) {
        if (!outlet.HasViews || outlet.Outlets.Count > 0 || outlet.Components.Count > 0 ||
            outlet.ViewFactories.Keys.Any(key => key != "default") || outlet.Children.Count > 0 ||
            outlet.Redirect != null || outlet.RedirectTo != null || outlet.Name != null || outlet.Meta.Count > 0 ||
            outlet.Load != new LoadOptions() || outlet.BeforeEnterGuards.Count > 0 || outlet.Strict != null || outlet.Sensitive != null ||
            outlet.CacheRule != null || outlet.LoadMode != RouteLoadMode.Lazy || outlet.Transition != null || outlet.LeaveTransition != null || outlet.Alias.Length > 0)
            throw new ArgumentException(RouterMessages.Format(RouterMessage.InvalidOutlet), nameof(outlet));
    }

    /// <param name="source">单层页面配置，手写和链式注册共用校验。</param>
    /// <param name="ancestors">当前节点的递归链。</param>
    internal RouteViews(RouteRecord source, HashSet<RouteRecord> ancestors) {
        Component = source.Component;
        ViewModel = source.ViewModel;
        ComponentKey = source.ComponentKey;
        ControllerKey = source.ControllerKey;
        Factory = source.Factory;
        ControllerFactory = source.ControllerFactory;
        Components = new Dictionary<string, RouteComponent>(source.Components, source.Components.Comparer).AsReadOnly();
        ViewFactories = source.ViewFactories.ToDictionary(p => p.Key, p => p.Value, source.ViewFactories.Comparer).AsReadOnly();
        foreach (var outlet in source.Outlets.Values) ValidateOutlet(outlet);
        Outlets = source.Outlets.ToDictionary(p => p.Key, p => new RouteDefinition(p.Value, ancestors)).AsReadOnly();
        ChildModels = Array.AsReadOnly(source.ChildModels.ToArray());
        Props = Array.AsReadOnly(source.Props.ToArray());

        var names = new HashSet<string>(StringComparer.Ordinal);
        if (Component != null) Register("default");
        if (Factory != null) Register("default");
        foreach (var key in Components.Keys.Concat(ViewFactories.Keys).Concat(Outlets.Keys)) Register(key);
        HasViews = names.Count != 0;
        if (ViewModel != null && !names.Contains("default"))
            throw new ArgumentException(RouterMessages.Format(RouterMessage.MissingComponent, source.Path));
        if (ControllerKey != null && ViewModel == null || ComponentKey != null && Component == null)
            throw new ArgumentException(RouterMessages.Format(RouterMessage.MissingKeyedType, source.Path));
        if (Component != null && !typeof(Control).IsAssignableFrom(Component) ||
            Components.Values.Any(view => view == null || !typeof(Control).IsAssignableFrom(view.Type)))
            throw new ArgumentException(RouterMessages.Format(RouterMessage.InvalidView, source.Path));

        void Register(string name) {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            if (!names.Add(name)) throw new ArgumentException(RouterMessages.Format(RouterMessage.DuplicateOutlet, source.Path, name));
        }
    }
}

/// <summary>重定向、加载、缓存、转场和进入守卫在注册时确定，导航时直接读取。</summary>
internal sealed class RoutePolicy {
    public string? Redirect { get; }
    public Func<RouteContext, RouteLocation>? RedirectTo { get; }
    public LoadOptions Load { get; }
    public RouteLoadMode LoadMode { get; }
    public string? PreloadPath { get; }
    public CacheMode CacheMode { get; }
    public Func<RouteContext, string>? CacheKey { get; }
    public IPageTransition? Transition { get; }
    public IPageTransition? LeaveTransition { get; }
    public RouteGuard? BeforeEnter { get; }
    public IReadOnlyList<CancellableRouteGuard> BeforeEnterGuards { get; }

    /// <param name="source">尚未发布的配置。</param>
    internal RoutePolicy(RouteRecord source) {
        if (source.CacheMode == CacheMode.Custom && source.CacheKey == null)
            throw new ArgumentException(RouterMessages.Format(RouterMessage.MissingCacheKey));
        if (source.Redirect != null && source.RedirectTo != null)
            throw new ArgumentException(RouterMessages.Format(RouterMessage.DuplicateRedirect, source.Path));
        Redirect = source.Redirect;
        RedirectTo = source.RedirectTo;
        Load = source.Load;
        LoadMode = source.LoadMode;
        PreloadPath = source.PreloadPath;
        CacheMode = source.CacheMode;
        CacheKey = source.CacheKey;
        Transition = source.Transition;
        LeaveTransition = source.LeaveTransition;
        BeforeEnter = source.BeforeEnter;
        BeforeEnterGuards = Array.AsReadOnly(source.BeforeEnterGuards.ToArray());
    }

    internal IEnumerable<CancellableRouteGuard> EnterGuards() {
        if (BeforeEnter is { } first) yield return (to, from, _) => first(to, from);
        foreach (var guard in BeforeEnterGuards) yield return guard;
    }
}
