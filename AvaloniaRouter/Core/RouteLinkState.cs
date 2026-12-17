using System.ComponentModel;
using System.Windows.Input;

namespace AvaloniaRouter;

/// <summary>可绑定到菜单、按钮或标签页的链接状态。释放后停止监听路由变化。</summary>
public sealed class RouteLinkState : INotifyPropertyChanged, IDisposable {
    private readonly IRouter _router;
    private readonly RouteLocation _target;
    private readonly bool _replace;
    private readonly LinkCommand _command;
    private readonly Func<RouteContext, RouteContext, bool>? _activeRule;
    private bool _disposed;

    internal RouteLinkState(IRouter router, RouteLocation target, bool replace, Func<RouteContext, RouteContext, bool>? activeRule = null) {
        _activeRule = activeRule;
        _router = router;
        _target = target;
        _replace = replace;
        _command = new(this);
        Refresh();
        router.PropertyChanged += OnChanged;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    /// <summary>链接解析结果，动态路由尚未注册时可能为空。</summary>
    public RouteContext? Route { get; private set; }
    public bool IsActive { get; private set; }
    /// <summary>与 Vue Router 一致，完整记录链和路径参数匹配，忽略查询串及锚点。</summary>
    public bool IsExactActive { get; private set; }
    /// <summary>在精确激活基础上要求规范化后的完整地址相同，包含实际路径、查询串及锚点。</summary>
    public bool IsExactLocation { get; private set; }
    public bool IsNavigating { get; private set; }
    public ICommand NavigateCommand => _command;

    /// <summary>按照创建链接时指定的追加或替换方式导航。</summary>
    /// <param name="cancellationToken">提交前可取消本次导航。</param>
    public async Task<NavigationResult> NavigateAsync(CancellationToken cancellationToken = default) {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsNavigating) return new(NavigationStatus.Duplicate, _router.CurrentRoute);
        SetNavigating(true);
        try {
            return await (_replace ? _router.ReplaceAsync(_target, cancellationToken)
                : _router.PushAsync(_target, cancellationToken));
        }
        finally { SetNavigating(false); }
    }

    private void SetNavigating(bool value) {
        IsNavigating = value;
        PropertyChanged?.Invoke(this, new(nameof(IsNavigating)));
        _command.Refresh();
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs args) {
        if (args.PropertyName is nameof(IRouter.CurrentRoute) or nameof(IRouter.RoutesVersion)) Refresh();
    }

    private void Refresh() {
        var current = _router.CurrentRoute;
        try { Route = _router.Resolve(_target); }
        catch (Exception ex) when (ex is ArgumentException or KeyNotFoundException) { Route = null; }
        // 只比较匹配记录与路径参数，查询和锚点不参与激活判断。
        IsActive = Route is { } link && current.Records.Contains(link.Records[^1]) &&
            link.Params.Keys.All(key => current.GetParams(key).SequenceEqual(link.GetParams(key)));
        IsExactActive = IsActive && current.Records.SequenceEqual(Route!.Records) &&
            current.Params.Count == Route.Params.Count;
        IsExactLocation = IsExactActive && current.FullPath == Route!.FullPath;
        if (_activeRule != null && Route != null) IsActive = _activeRule(current, Route);
        PropertyChanged?.Invoke(this, new(string.Empty));
    }

    public void Dispose() {
        if (_disposed) return;
        _disposed = true;
        _router.PropertyChanged -= OnChanged;
        _command.Refresh();
    }

    private sealed class LinkCommand(RouteLinkState owner) : ICommand {
        public event EventHandler? CanExecuteChanged;
        public bool CanExecute(object? parameter) => !owner.IsNavigating && !owner._disposed;
        public void Execute(object? parameter) {
            if (CanExecute(parameter)) _ = Router.ObserveNavigationAsync(owner._router, () => owner.NavigateAsync());
        }
        public void Refresh() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }
}
