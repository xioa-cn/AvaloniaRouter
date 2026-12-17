using System.ComponentModel;
using System.Windows.Input;
using Avalonia.Controls;

namespace AvaloniaRouter;

/// <summary>负责路由匹配、导航事务和页面生命周期。每个实例独立管理历史和缓存。</summary>
public sealed partial class Router : IRouter {
    private readonly List<RouteDefinition> _routes;
    private readonly IRouteComponentFactory _factory;
    private readonly RouteMatcher.Settings _options;
    private readonly Func<RouteCacheContext, RouteCacheRule?>? _cachePolicy;
    private TaskCompletionSource? _ready;
    private RouteMatcher _matcher;
    private RoutePage[] _active = [];
    private readonly List<CancellableRouteGuard> _before = [], _resolve = [];
    private readonly List<Action<RouteContext, RouteContext, NavigationResult?>> _after = [];
    private CancellationTokenSource? _pending;
    private bool _disposed;
    private bool _committing;
    private readonly OperationGroup _operations = new(), _cleanup = new();
    private TaskCompletionSource? _shutdown;

    private Router(RouterOptions options) {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.Routes);
        ArgumentNullException.ThrowIfNull(options.ParseQuery);
        ArgumentNullException.ThrowIfNull(options.StringifyQuery);
        ArgumentNullException.ThrowIfNull(options.Binding);
        ArgumentNullException.ThrowIfNull(options.ComponentFactory);
        // 仅保留匹配选项，清空时不通过原配置持有旧页面工厂。
        _options = new(options.Strict, options.Sensitive, options.ParseQuery, options.StringifyQuery, options.Binding.Copy());
        _cachePolicy = options.CachePolicy;
        _warmup = options.WarmupTarget;
        _routes = options.Routes.Select(route => new RouteDefinition(route, [], _cachePolicy)).ToList();
        _matcher = new(_routes, _options);
        _factory = options.ComponentFactory;
        History = options.History ?? new MemoryHistory();
        Cache = new(options.CacheCapacity, options.TimeProvider, ReportError, clear => _ = PruneCacheAsync(clear));
        BackCommand = new RouterCommand(this, _ => BackAsync(), _ => CanGoBack);
        ForwardCommand = new RouterCommand(this, _ => ForwardAsync(), _ => CanGoForward);
        PushCommand = new RouterCommand(this, p => PushAsync(p is RouteLocation location ? location : (string)p!),
            p => p is RouteLocation or string);
    }

    /// <summary>通过声明式路由表创建路由器，首次导航由调用方发起。</summary>
    /// <param name="options">路由、历史、依赖注入和缓存配置。</param>
    public static Router Create(RouterOptions options) => new(options);

    /// <summary>通过链式 API 配置路由。</summary>
    /// <param name="configure">注册页面和嵌套关系的委托。</param>
    public static Router Create(Action<RouteBuilder> configure) {
        var builder = new RouteBuilder();
        configure(builder);
        return new(new RouterOptions { Routes = builder.Records });
    }

    public RouteContext CurrentRoute { get; private set; } = RouteContext.Empty;
    public bool CanGoBack => History.At(-1) != null;
    public bool CanGoForward => History.At(1) != null;
    public bool IsBackNavigation { get; private set; }
    public bool IsNavigating => _pending != null;
    public IRouterHistory History { get; }
    public int RoutesVersion { get; private set; }
    /// <inheritdoc/>
    public Task IsReadyAsync(CancellationToken cancellationToken = default) {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (CurrentRoute.Matched.Count > 0) return Task.CompletedTask;
        _ready ??= new(TaskCreationOptions.RunContinuationsAsynchronously);
        return _ready.Task.WaitAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public IDisposable OnError(Action<Exception> handler) {
        ArgumentNullException.ThrowIfNull(handler);
        Error += handler;
        return new Subscription(() => Error -= handler);
    }
    public RouteCache Cache { get; }
    public ICommand BackCommand { get; }
    public ICommand ForwardCommand { get; }
    public ICommand PushCommand { get; }
    public event Action<Exception>? Error;
    public event PropertyChangedEventHandler? PropertyChanged;

    private void Notify(string property) {
        if (PropertyChanged is not { } handlers) return;
        var args = new PropertyChangedEventArgs(property);
        foreach (PropertyChangedEventHandler handler in handlers.GetInvocationList())
            Report(() => handler(this, args));
    }

    /// <inheritdoc/>
    public RouteContext Resolve(RouteLocation target) => _matcher.Resolve(target, CurrentRoute);

    /// <inheritdoc/>
    public Control? GetView(int depth = 0, string outlet = "default") =>
        _active.Where(page => page.Record.HasViews).ElementAtOrDefault(depth)?.Views.GetValueOrDefault(outlet);

    /// <inheritdoc/>
    public bool HasRoute(string name) => _matcher.Find(name) != null;
    /// <inheritdoc/>
    public IReadOnlyList<RouteRecordSnapshot> GetRoutes() => _matcher.Snapshots;
    /// <inheritdoc/>
    public IDisposable AddRoute(RouteRecord record) => AddRoutes([record]);

    /// <inheritdoc/>
    public IDisposable AddRoute(string parentName, RouteRecord record) => AddRoutes([record], parentName);

    /// <inheritdoc/>
    public IDisposable AddRoutes(IEnumerable<RouteRecord> records, string? parentName = null) {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var added = records.Select(r => new RouteDefinition(r, [], _cachePolicy)).ToArray();
        if (added.Length == 0) throw new ArgumentException(RouterMessages.Format(RouterMessage.EmptyRegistration), nameof(records));
        var parent = parentName == null ? null : _matcher.Find(parentName) ?? throw new KeyNotFoundException(RouterMessages.Format(RouterMessage.MissingParent, parentName));
        var destination = parent?.Children ?? _routes;
        var names = new HashSet<string>(StringComparer.Ordinal);
        CollectNames(added);
        var replaced = _matcher.Records.Where(r => r.Name != null && names.Contains(r.Name)).ToHashSet();
        // 只有校验通过才发布新索引。父节点不能在同一批注册中被自己的子节点替换。
        var snapshots = new Dictionary<List<RouteDefinition>, RouteDefinition[]>();
        try {
            foreach (var list in Lists()) {
                if (list != destination && (list.Count == 0 || replaced.Count == 0 || !list.Any(replaced.Contains))) continue;
                snapshots[list] = list.ToArray();
                list.RemoveAll(replaced.Contains);
            }
            destination.AddRange(added);
            var matcher = new RouteMatcher(_routes, _options, _matcher);
            if (parent != null && !matcher.Records.Contains(parent))
                throw new ArgumentException(RouterMessages.Format(RouterMessage.InvalidReplacement), nameof(records));
            _matcher = matcher;
        }
        catch {
            foreach (var (list, original) in snapshots) {
                list.Clear();
                list.AddRange(original);
            }
            throw;
        }
        RoutesChanged();
        // 用记录身份卸载，旧句柄不能删除稍后注册的同名路由。
        return new Subscription(() => {
            if (!_disposed) RemoveRecords(added.ToHashSet());
        });

        void CollectNames(IEnumerable<RouteDefinition> items) {
            foreach (var item in items) {
                if (item.Name != null && !names.Add(item.Name))
                    throw new ArgumentException(RouterMessages.Format(RouterMessage.DuplicateBatchName, item.Name), nameof(records));
                CollectNames(item.Children);
            }
        }
    }

    private IEnumerable<List<RouteDefinition>> Lists() =>
        _matcher.Records.Select(r => r.Children).Prepend(_routes);

    /// <inheritdoc/>
    public bool RemoveRoute(string name) => _matcher.Find(name) is { } record && RemoveRecords([record]);

    /// <inheritdoc/>
    public void ClearRoutes() => RemoveRecords(_routes.ToHashSet());

    private bool RemoveRecords(HashSet<RouteDefinition> records) {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var removed = 0;
        foreach (var list in Lists())
            if (list.Count != 0) removed += list.RemoveAll(records.Contains);
        if (removed == 0) return false;
        _matcher = new(_routes, _options, _matcher);
        RoutesChanged();
        return true;
    }

    private void RoutesChanged() {
        RoutesVersion++;
        // 取消回调和版本订阅者都可能立即等待清理或关闭窗口，先登记这次变更。
        using var change = _cleanup.Begin();
        if (_pending != null) Report(_pending.Cancel);
        Notify(nameof(RoutesVersion));
        _ = ReleaseRemovedPagesAsync();
    }

    /// <inheritdoc/>
    public Task WaitForRouteCleanupAsync() => _cleanup.WhenIdle;

    private async Task PruneCacheAsync(bool clear) {
        if (_disposed) return;
        using var operation = _cleanup.Begin();
        try {
            if (clear) await Cache.Clear();
            else await Cache.PruneExpiredAsync();
        }
        catch (Exception error) { ReportError(error); }
    }

    private async Task ReleaseRemovedPagesAsync() {
        using var operation = _cleanup.Begin();
        try {
            if (!Cache.HasPages) return;
            var live = _matcher.Records.ToHashSet();
            // 为旧子路由预加载的父页面也无法再次领取。
            await Cache.Evict(page => !live.Contains(page.Record) ||
                page.PreloadedFor is { } target && !live.Contains(target.Records[^1]));
        }
        catch (Exception ex) {
            ReportError(ex);
        }
    }

    /// <inheritdoc/>
    public IDisposable BeforeEach(RouteGuard guard) {
        ArgumentNullException.ThrowIfNull(guard);
        return BeforeEach((to, from, _) => guard(to, from));
    }

    /// <inheritdoc/>
    public IDisposable BeforeEach(CancellableRouteGuard guard) => Subscribe(_before, guard);
    /// <inheritdoc/>
    public IDisposable BeforeResolve(RouteGuard guard) {
        ArgumentNullException.ThrowIfNull(guard);
        return BeforeResolve((to, from, _) => guard(to, from));
    }

    /// <inheritdoc/>
    public IDisposable BeforeResolve(CancellableRouteGuard guard) => Subscribe(_resolve, guard);
    /// <inheritdoc/>
    public IDisposable AfterEach(Action<RouteContext, RouteContext, NavigationResult?> hook) => Subscribe(_after, hook);

    internal static IDisposable Subscribe<T>(List<T> list, T hook) {
        ArgumentNullException.ThrowIfNull(hook);
        list.Add(hook);
        return new Subscription(() => list.Remove(hook));
    }

    private sealed class Subscription(Action remove) : IDisposable {
        private Action? _remove = remove;
        public void Dispose() => Interlocked.Exchange(ref _remove, null)?.Invoke();
    }

    private sealed class RouterCommand(Router router, Func<object?, Task<NavigationResult>> execute, Predicate<object?> enabled)
        : ICommand {
        public event EventHandler? CanExecuteChanged;
        public bool CanExecute(object? parameter) => enabled(parameter);

        public void Execute(object? parameter) {
            if (CanExecute(parameter)) _ = ObserveNavigationAsync(router, () => execute(parameter));
        }

        public void Refresh() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>关闭时先取消并等待在途工作，再解绑窗口并释放活动页和缓存页。重复调用共享同一次关闭。</summary>
    public ValueTask DisposeAsync() {
        if (_shutdown != null) return new(_shutdown.Task);
        _disposed = true;
        _shutdown = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = ShutdownAsync(_shutdown);
        return new(_shutdown.Task);
    }

    private async Task ShutdownAsync(TaskCompletionSource completion) {
        Exception? failure = null;
        try {
            Cache.StopTimer();
            _ready?.TrySetCanceled();
            _ready = null;
            if (_pending != null) Report(_pending.Cancel);
            Report(_preloadLifetime.Cancel);
            await Task.WhenAll(_operations.WhenIdle, _cleanup.WhenIdle);

            var pages = _active;
            _active = [];
            CurrentRoute = RouteContext.Empty;
            IsBackNavigation = false;
            ShowFeedback(null);
            Notify(nameof(CurrentRoute));
            Notify(nameof(IsBackNavigation));
            await ReleaseAsync(pages.Reverse());
            await Cache.Clear();
        }
        catch (Exception error) {
            ReportError(error);
            failure = error;
        }
        finally {
            _preloadLifetime.Dispose();
            _before.Clear();
            _resolve.Clear();
            _after.Clear();
            PropertyChanged = null;
            Error = null;
        }
        if (failure == null) completion.TrySetResult();
        else completion.TrySetException(failure);
    }

    // 在执行任何外部委托之前登记。即使回调同步触发关闭，也能等到当前操作的 finally。
    private sealed class OperationGroup {
        private int _count;
        private TaskCompletionSource? _idle;
        private readonly object _gate = new();
        internal Task WhenIdle {
            get { lock (_gate) return _idle?.Task ?? Task.CompletedTask; }
        }

        internal IDisposable Begin() {
            lock (_gate) {
                if (_count++ == 0) _idle = new(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            return new Subscription(() => {
                lock (_gate) {
                    if (--_count == 0) _idle!.TrySetResult();
                }
            });
        }
    }
}
