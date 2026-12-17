using System.ComponentModel;

namespace AvaloniaRouter;

/// <summary>可绑定的当前路由引用。每次成功导航后读取最新快照，原先保存的 RouteContext 仍保持不变。</summary>
public sealed class RouteRef : INotifyPropertyChanged {
    private readonly IRouter _router;
    private RouteContext? _initial;

    internal RouteRef(IRouter router, RouteContext? initial = null) {
        _router = router;
        _initial = initial;
        if (initial == null) router.PropertyChanged += OnRouterChanged;
    }

    // 预加载页在首次提交前不订阅其他路由的变化，构造时的目标保持有效。
    internal void Activate() {
        if (_initial == null) return;
        _initial = null;
        _router.PropertyChanged += OnRouterChanged;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>新页面构造时先读取待进入的目标，首次提交后跟随所属路由器。</summary>
    public RouteContext Current => _initial ?? _router.CurrentRoute;
    public string? Name => Current.Name;
    public string Path => Current.Path;
    public string FullPath => Current.FullPath;
    public string Hash => Current.Hash;
    public object? State => Current.State;
    public IReadOnlyDictionary<string, string> Params => Current.Params;
    public IReadOnlyDictionary<string, string> Query => Current.Query;
    /// <inheritdoc cref="RouteContext.GetParams"/>
    public string[] GetParams(string name) => Current.GetParams(name);
    /// <inheritdoc cref="RouteContext.GetQueries"/>
    public string[] GetQueries(string name) => Current.GetQueries(name);
    public RouteMetadata Meta => Current.Meta;
    public IReadOnlyList<RouteRecordSnapshot> Matched => Current.Matched;
    public IReadOnlyList<string> MatchedPaths => Current.MatchedPaths;
    public RouteContext? RedirectedFrom => Current.RedirectedFrom;

    /// <inheritdoc cref="RouteContext.GetParam{T}"/>
    public T? GetParam<T>(string name, T? fallback = default) => Current.GetParam(name, fallback);
    /// <inheritdoc cref="RouteContext.GetQuery{T}"/>
    public T? GetQuery<T>(string name, T? fallback = default) => Current.GetQuery(name, fallback);
    /// <inheritdoc cref="RouteContext.GetMeta{T}"/>
    public T? GetMeta<T>(string name, T? fallback = default) => Current.GetMeta(name, fallback);
    /// <inheritdoc cref="RouteContext.GetState{T}"/>
    public T? GetState<T>() => Current.GetState<T>();

    private void OnRouterChanged(object? sender, PropertyChangedEventArgs args) {
        if (args.PropertyName != nameof(IRouter.CurrentRoute)) return;
        // 空属性名通知 Avalonia 重新求值所有绑定，包括 Params 和 Query 上的索引器。
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }

    internal void Detach() => _router.PropertyChanged -= OnRouterChanged;
}
