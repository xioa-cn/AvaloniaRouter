namespace AvaloniaRouter;

public sealed partial class Router {
    private readonly Func<RouteRecordSnapshot, RouteLocation?>? _warmup;
    private readonly CancellationTokenSource _preloadLifetime = new();
    private readonly Dictionary<PreloadKey, Task> _preloads = [];

    // State 参与值比较，但不把调用方可能修改的对象哈希放进字典桶。
    private readonly record struct PreloadKey(RouteDefinition Record, string Address, object? State) {
        public override int GetHashCode() => HashCode.Combine(Record, Address);
    }

    /// <summary>注册路由并等待标记为 Preload 的页面创建完成，不发起导航。</summary>
    /// <param name="configure">路由配置委托。</param>
    /// <param name="cancellationToken">预加载期间的取消令牌。</param>
    public static Task<Router> CreateAsync(Action<RouteBuilder> configure, CancellationToken cancellationToken = default) {
        var builder = new RouteBuilder();
        configure(builder);
        return CreateAsync(new RouterOptions { Routes = builder.Build() }, cancellationToken);
    }

    /// <summary>使用声明式配置创建路由器并预加载。失败时释放已创建的页面并向调用者报告异常。</summary>
    /// <param name="options">路由表、缓存和工厂配置。</param>
    /// <param name="cancellationToken">预加载期间的取消令牌。</param>
    public static async Task<Router> CreateAsync(RouterOptions options, CancellationToken cancellationToken = default) {
        var router = Create(options);
        try {
            await router.PreloadAsync(cancellationToken);
            return router;
        }
        catch {
            await router.DisposeAsync();
            throw;
        }
    }

    /// <inheritdoc/>
    public async Task PreloadAsync(CancellationToken cancellationToken = default) {
        ObjectDisposedException.ThrowIf(_disposed, this);
        using var operation = _operations.Begin();
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var (record, path) in _matcher.PreloadTargets().ToArray()) {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Resolve(path).Records.Contains(record))
                throw new ArgumentException(RouterMessages.Format(RouterMessage.InvalidPreload, path, record.Path));
            await PreloadAsync(path, cancellationToken);
        }
        if (_warmup == null) return;
        foreach (var record in GetRoutes()) {
            cancellationToken.ThrowIfCancellationRequested();
            if (_warmup(record) is not { } address) continue;
            if (!Resolve(address).Matched.Contains(record))
                throw new ArgumentException(RouterMessages.Format(RouterMessage.InvalidWarmup, record.Path));
            await PreloadAsync(address, cancellationToken);
        }
    }

    /// <inheritdoc/>
    public async Task PreloadAsync(RouteLocation target, CancellationToken cancellationToken = default) {
        ObjectDisposedException.ThrowIf(_disposed, this);
        using var operation = _operations.Begin();
        cancellationToken.ThrowIfCancellationRequested();
        var route = ResolvePreloadTarget(target);
        var key = new PreloadKey(route.Records[^1], route.FullPath, route.State);
        if (_preloads.TryGetValue(key, out var pending)) {
            await pending.WaitAsync(cancellationToken);
            return;
        }

        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _preloadLifetime.Token);
        var loading = LoadChainAsync(route, lifetime.Token);
        _preloads.Add(key, loading);
        try { await loading; }
        finally { _preloads.Remove(key); }
    }

    /// <summary>只跟随记录重定向，与正式导航共用循环判断和轮次上限。</summary>
    /// <param name="target">调用方给出的预加载地址。</param>
    private RouteContext ResolvePreloadTarget(RouteLocation target) {
        var redirects = new RedirectTracker();
        var route = Resolve(target);
        while (redirects.Visit(route)) {
            if (RouteMatcher.Redirect(route) is not { } redirect) return route;
            if (!redirects.CanResolve) break;
            route = Resolve(redirect);
        }
        throw new InvalidOperationException(RouterMessages.Format(RouterMessage.PreloadLoop, route.FullPath));
    }

    /// <summary>先准备整条匹配链，再移交给有容量限制的离屏缓存。失败时回收本次临时实例。</summary>
    /// <param name="target">重定向完成后的具体地址。</param>
    /// <param name="token">主动取消或路由器释放时触发。</param>
    private async Task LoadChainAsync(RouteContext target, CancellationToken token) {
        var created = new List<RoutePage>();
        var matcher = _matcher;
        try {
            await Cache.PruneExpiredAsync();
            for (int depth = 0; depth < target.Records.Count; depth++) {
                token.ThrowIfCancellationRequested();
                var record = target.Records[depth];
                if (!record.HasViews) continue;
                var key = RoutePage.KeyFor(record, target, depth);
                var active = _active.ElementAtOrDefault(depth);
                if ((active?.Record == record && active.Key == key) ||
                    Cache.Peek(record, key) != null || Cache.Prepared(record, target) != null) continue;

                var page = new RoutePage(record, key) {
                    Path = target.MatchedPaths[depth],
                    PreloadedFor = target
                };
                created.Add(await LoadPageAsync(page, target, token));
            }

            token.ThrowIfCancellationRequested();
            if (matcher != _matcher) throw new OperationCanceledException(RouterMessages.Format(RouterMessage.PreloadChanged));
            var retired = new List<RoutePage>();
            foreach (var page in created) {
                Cache.Store(page, retired);
            }
            created.Clear();
            await ReleaseAsync(retired);
        }
        finally {
            await ReleaseAsync(created.AsEnumerable().Reverse());
        }
    }

    /// <summary>共享同一目标的加载结果。预加载被其他调用方取消时，普通导航仍可按需加载。</summary>
    /// <param name="target">已通过前置守卫的目标。</param>
    /// <param name="token">导航自身的取消令牌。</param>
    private async Task WaitForPreloadAsync(RouteContext target, CancellationToken token) {
        if (!_preloads.TryGetValue(new(target.Records[^1], target.FullPath, target.State), out var pending)) return;
        try { await pending.WaitAsync(token); }
        catch (Exception) when (pending.IsCanceled || pending.IsFaulted) {
            token.ThrowIfCancellationRequested();
            // 加载方已释放临时页面，后续按正常导航流程重新创建。
        }
    }
}
