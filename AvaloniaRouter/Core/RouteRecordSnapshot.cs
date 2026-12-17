using Avalonia.Animation;
using Avalonia.Controls;

namespace AvaloniaRouter;

/// <summary>路由表在一次索引构建时的只读描述。业务元数据值、服务键和动画实例保留原引用。</summary>
public sealed class RouteRecordSnapshot {
    /// <summary>由下而上复用未改变的快照。仅新增、替换和子树改变的节点需要分配新描述。</summary>
    /// <param name="record">路由器内部节点。</param>
    /// <param name="index">本次构建的索引。</param>
    /// <param name="previous">上一版索引，不会持有整张旧表。</param>
    internal static RouteRecordSnapshot Build(RouteDefinition record, Dictionary<RouteDefinition, RouteRecordSnapshot> index,
        Dictionary<RouteDefinition, RouteRecordSnapshot>? previous) {
        var old = previous?.GetValueOrDefault(record);
        var reuse = old != null && old.Children.Count == record.Children.Count;
        for (int i = 0; i < record.Children.Count; i++) {
            var child = Build(record.Children[i], index, previous);
            if (reuse && child != old!.Children[i]) reuse = false;
        }
        var snapshot = reuse ? old! : new RouteRecordSnapshot(record, index);
        index.Add(record, snapshot);
        return snapshot;
    }

    private RouteRecordSnapshot(RouteDefinition record, Dictionary<RouteDefinition, RouteRecordSnapshot> index) {
        Path = record.Path;
        Name = record.Name;
        Redirect = record.Policy.Redirect;
        RedirectTo = record.Policy.RedirectTo;
        Strict = record.Strict;
        Sensitive = record.Sensitive;
        Alias = record.Alias;
        Component = record.Views.Component;
        ComponentKey = record.Views.ComponentKey;
        Factory = record.Views.Factory;
        ViewModel = record.Views.ViewModel;
        ControllerKey = record.Views.ControllerKey;
        LoadMode = record.Policy.LoadMode;
        PreloadPath = record.Policy.PreloadPath;
        CacheMode = record.EffectiveCache;
        CacheRule = record.CacheRule;
        CacheKey = record.Policy.CacheKey;
        BeforeEnter = record.Policy.BeforeEnter;
        BeforeEnterGuards = record.Policy.BeforeEnterGuards;
        Transition = record.Policy.Transition;
        LeaveTransition = record.Policy.LeaveTransition;
        Meta = record.Meta;
        Components = record.Views.Components;
        Outlets = record.Views.Outlets.ToDictionary(pair => pair.Key,
            pair => new RouteRecordSnapshot(pair.Value, index)).AsReadOnly();
        // 动态增删会改变内部 Children 列表，已发布的快照必须保留当时的子树。
        Children = Array.AsReadOnly(record.Children.Select(child => index[child]).ToArray());
    }

    public string Path { get; }
    public string? Name { get; }
    public string? Redirect { get; }
    public Func<RouteContext, RouteLocation>? RedirectTo { get; }
    public bool? Strict { get; }
    public bool? Sensitive { get; }
    public IReadOnlyList<string> Alias { get; }
    public Type? Component { get; }
    public object? ComponentKey { get; }
    public Func<RouteFactoryContext, Task<Control>>? Factory { get; }
    public Type? ViewModel { get; }
    public object? ControllerKey { get; }
    public RouteLoadMode LoadMode { get; }
    public string? PreloadPath { get; }
    public CacheMode CacheMode { get; }
    public RouteCacheRule? CacheRule { get; }
    public Func<RouteContext, string>? CacheKey { get; }
    public RouteGuard? BeforeEnter { get; }
    public IReadOnlyList<CancellableRouteGuard> BeforeEnterGuards { get; }
    public IPageTransition? Transition { get; }
    public IPageTransition? LeaveTransition { get; }
    public RouteMetadata Meta { get; }
    public IReadOnlyDictionary<string, RouteComponent> Components { get; }
    public IReadOnlyDictionary<string, RouteRecordSnapshot> Outlets { get; }
    public IReadOnlyList<RouteRecordSnapshot> Children { get; }
}
