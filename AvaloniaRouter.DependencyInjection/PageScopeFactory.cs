using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using AvaloniaRouter;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>仅在当前页面作用域记录所属窗口，不使用静态全局路由器。</summary>
internal sealed class PageOwner {
    public object? Key { get; set; }
    public IRouter? Router { get; set; }

    internal IRouter? Borrow(object? requestedKey) {
        if (Router == null || Equals(Key, requestedKey)) return Router;
        throw new InvalidOperationException(Key == null
            ? RouterMessages.Format(RouterMessage.UnkeyedOwner)
            : RouterMessages.Format(RouterMessage.KeyedOwner, Key));
    }
}

/// <summary>只转发历史操作，不转移底层历史的所有权。</summary>
internal sealed class BorrowedHistory(IRouterHistory history) : IRouterHistory {
    public int Index => history.Index;
    public int Count => history.Count;
    public RouteLocation? Current => history.Current;
    public RouteLocation? At(int delta) => history.At(delta);
    public void Commit(RouteContext route, bool replace, int? delta) => history.Commit(route, replace, delta);
    public HistorySnapshot Export() => history.Export();
    public Task SaveAsync(Stream output, CancellationToken cancellationToken = default) =>
        history.SaveAsync(output, cancellationToken);
}

/// <summary>页面进入缓存后保留子作用域，直到页面淘汰、加载失败或窗口关闭。</summary>
internal sealed class PageScopeFactory(IServiceProvider provider, object? key, IRouteComponentFactory parent)
    : IRouteComponentFactory {
    public IRouteComponentScope CreatePageScope(IRouter router) => new PageScope(provider.CreateAsyncScope(), key, router);

    public RouteInstance Create([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type type) =>
        parent.Create(type);

    public RouteInstance CreateKeyed([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type type,
        object serviceKey) => parent.CreateKeyed(type, serviceKey);

    private sealed class PageScope(AsyncServiceScope scope, object? key, IRouter router) : IRouteComponentScope {
        // RoutePage 先取得本对象的释放责任，再访问 Factory，依赖解析失败也会清理作用域。
        public IRouteComponentFactory Factory {
            get {
                var owner = scope.ServiceProvider.GetRequiredService<PageOwner>();
                owner.Key = key;
                owner.Router ??= new BorrowedRouter(router);
                return RouterServiceExtensions.Resolve<IRouteComponentFactory>(scope.ServiceProvider, key);
            }
        }
        public ValueTask DisposeAsync() => scope.DisposeAsync();
    }
}

/// <summary>容器会自动跟踪工厂返回的异步释放对象，页面只能借用窗口路由器，不能随页面释放它。</summary>
/// <param name="owner">窗口实际拥有的路由器。</param>
internal sealed class BorrowedRouter(IRouter owner) : IRouter {
    public event PropertyChangedEventHandler? PropertyChanged {
        add {
            if (_changed == null) owner.PropertyChanged += Forward;
            _changed += value;
        }
        remove {
            _changed -= value;
            if (_changed == null) owner.PropertyChanged -= Forward;
        }
    }
    private PropertyChangedEventHandler? _changed;
    private void Forward(object? sender, PropertyChangedEventArgs args) => _changed?.Invoke(this, args);
    public ValueTask DisposeAsync() {
        owner.PropertyChanged -= Forward;
        _changed = null;
        return default;
    }

    public Control? NavigationFeedback => owner.NavigationFeedback;
    public RouteCache Cache => owner.Cache;
    public IRouterHistory History => owner.History;
    public ICommand BackCommand => owner.BackCommand;
    public ICommand ForwardCommand => owner.ForwardCommand;
    public ICommand PushCommand => owner.PushCommand;
    public void Install(StyledElement root) =>
        owner.Install(root);
    public Task PreloadAsync(CancellationToken cancellationToken = default) =>
        owner.PreloadAsync(cancellationToken);
    public Task PreloadAsync(RouteLocation target, CancellationToken cancellationToken = default) =>
        owner.PreloadAsync(target, cancellationToken);
    public Control? GetView(int depth = 0, string outlet = "default") =>
        owner.GetView(depth, outlet);
    public RouteContext CurrentRoute => owner.CurrentRoute;
    public bool CanGoBack => owner.CanGoBack;
    public bool CanGoForward => owner.CanGoForward;
    public bool IsNavigating => owner.IsNavigating;
    public bool IsBackNavigation => owner.IsBackNavigation;
    public Task IsReadyAsync(CancellationToken cancellationToken = default) =>
        owner.IsReadyAsync(cancellationToken);
    public RouteContext Resolve(RouteLocation target) =>
        owner.Resolve(target);
    public Task<NavigationResult> PushAsync(RouteLocation target, CancellationToken cancellationToken = default) =>
        owner.PushAsync(target, cancellationToken);
    public Task<NavigationResult> ReplaceAsync(RouteLocation target, CancellationToken cancellationToken = default) =>
        owner.ReplaceAsync(target, cancellationToken);
    public Task<NavigationResult> BackAsync(CancellationToken cancellationToken = default) =>
        owner.BackAsync(cancellationToken);
    public Task<NavigationResult> ForwardAsync(CancellationToken cancellationToken = default) =>
        owner.ForwardAsync(cancellationToken);
    public Task<NavigationResult> GoAsync(int delta, CancellationToken cancellationToken = default) =>
        owner.GoAsync(delta, cancellationToken);
    public int RoutesVersion => owner.RoutesVersion;
    public IDisposable AddRoute(RouteRecord record) =>
        owner.AddRoute(record);
    public IDisposable AddRoute(string parentName, RouteRecord record) =>
        owner.AddRoute(parentName, record);
    public IDisposable AddRoutes(IEnumerable<RouteRecord> records, string? parentName = null) =>
        owner.AddRoutes(records, parentName);
    public void ClearRoutes() =>
        owner.ClearRoutes();
    public Task WaitForRouteCleanupAsync() =>
        owner.WaitForRouteCleanupAsync();
    public bool RemoveRoute(string name) =>
        owner.RemoveRoute(name);
    public bool HasRoute(string name) =>
        owner.HasRoute(name);
    public IReadOnlyList<RouteRecordSnapshot> GetRoutes() =>
        owner.GetRoutes();
    public IDisposable BeforeEach(RouteGuard guard) =>
        owner.BeforeEach(guard);
    public IDisposable BeforeEach(CancellableRouteGuard guard) =>
        owner.BeforeEach(guard);
    public IDisposable BeforeResolve(RouteGuard guard) =>
        owner.BeforeResolve(guard);
    public IDisposable BeforeResolve(CancellableRouteGuard guard) =>
        owner.BeforeResolve(guard);
    public IDisposable AfterEach(Action<RouteContext, RouteContext, NavigationResult?> hook) =>
        owner.AfterEach(hook);
    public event Action<Exception>? Error { add => owner.Error += value; remove => owner.Error -= value; }
    public IDisposable OnError(Action<Exception> handler) =>
        owner.OnError(handler);
}
