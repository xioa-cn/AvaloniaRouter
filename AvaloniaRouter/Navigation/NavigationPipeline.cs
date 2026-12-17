using System.Diagnostics;

namespace AvaloniaRouter;

public sealed partial class Router {
    /// <inheritdoc/>
    public Task<NavigationResult> PushAsync(RouteLocation target, CancellationToken cancellationToken = default) =>
        NavigateAsync(target, false, null, cancellationToken);

    /// <inheritdoc/>
    public Task<NavigationResult> ReplaceAsync(RouteLocation target, CancellationToken cancellationToken = default) =>
        NavigateAsync(target, true, null, cancellationToken);

    /// <inheritdoc/>
    public Task<NavigationResult> BackAsync(CancellationToken cancellationToken = default) =>
        GoAsync(-1, cancellationToken);

    /// <inheritdoc/>
    public Task<NavigationResult> ForwardAsync(CancellationToken cancellationToken = default) =>
        GoAsync(1, cancellationToken);

    /// <inheritdoc/>
    public Task<NavigationResult> GoAsync(int delta, CancellationToken cancellationToken = default) {
        EnsureNavigationAllowed();
        return History.At(delta) is { } target
            ? NavigateCoreAsync(target, false, delta, cancellationToken)
            : Task.FromResult(new NavigationResult(NavigationStatus.OutOfRange, CurrentRoute));
    }

    // 同一地址可以命中不同的路由。记录和地址都重复才是环，地址持续变化时仍限制为 32 轮。
    private sealed class RedirectTracker {
        private readonly HashSet<(RouteDefinition Record, string FullPath)> _visited = [];
        public bool CanResolve => _visited.Count < 32;
        public bool Visit(RouteContext route) => _visited.Add((route.Records[^1], route.FullPath));
    }

    private void EnsureNavigationAllowed() {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_committing)
            throw new InvalidOperationException(RouterMessages.Format(RouterMessage.ReentrantNavigation));
    }

    // 在进入异步方法之前同步检查，防止 setter 或生命周期回调丢弃返回任务后看不到异常。
    private Task<NavigationResult> NavigateAsync(RouteLocation target, bool replace, int? delta,
        CancellationToken external) {
        EnsureNavigationAllowed();
        return NavigateCoreAsync(target, replace, delta, external);
    }

    /// <summary>准备、验证、提交三个阶段共享一个取消令牌。后发的导航优先。</summary>
    /// <param name="target">目标地址，守卫重定向时会替换。</param>
    /// <param name="replace">是否替换当前历史项。</param>
    /// <param name="delta">历史跳转的偏移量，普通导航为 null。</param>
    /// <param name="external">调用者的取消令牌。</param>
    private async Task<NavigationResult> NavigateCoreAsync(RouteLocation target, bool replace, int? delta,
        CancellationToken external) {
        using var operation = _operations.Begin();
        using var activity = RouterDiagnostics.Activities.StartActivity("router.navigate");
        var started = Stopwatch.GetTimestamp();
        using var source = CancellationTokenSource.CreateLinkedTokenSource(external);
        var previous = _pending;
        _pending = source;
        if (previous != null) Report(previous.Cancel);
        var token = source.Token;
        var from = CurrentRoute;
        var to = from;
        RouteContext? original = null;
        LoadOptions? loading = null;
        var redirects = new RedirectTracker();
        var created = new List<RoutePage>();
        var retired = new List<RoutePage>();
        NavigationResult result;
        bool keepError = false;
        try {
            ShowFeedback(null);
            Notify(nameof(IsNavigating));
            result = await RunAsync();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) {
            result = new(external.IsCancellationRequested ? NavigationStatus.Cancelled : NavigationStatus.Superseded,
                from);
        }
        catch (Exception ex) {
            result = new(NavigationStatus.Error, CurrentRoute, ex);
            if (_pending == source && !token.IsCancellationRequested && loading?.Error is { } errorView) {
                var failedTarget = target;
                Report(() => {
                    var view = errorView(new(to, ex, () => delta.HasValue
                        ? GoAsync(delta.Value) : NavigateAsync(failedTarget, replace, null, default)));
                    if (_pending == source) { keepError = true; ShowFeedback(view); }
                });
            }
        }
        finally {
            if (_pending == source) {
                _pending = null;
                if (!keepError) ShowFeedback(null);
                Notify(nameof(IsNavigating));
            }
        }

        // 首次导航失败只结束当前等待，后续调用可再次等待。
        if (_ready != null && result.Status != NavigationStatus.Superseded) {
            var waiting = _ready;
            _ready = null;
            if (result.Succeeded) waiting.TrySetResult();
            else if (result.Error != null) waiting.TrySetException(result.Error);
            else waiting.TrySetCanceled();
        }
        if (result.Error != null) ReportError(result.Error);
        foreach (var hook in _after.ToArray()) Report(() => hook(to, from, result.Succeeded ? null : result));
        // 未提交的临时页面和已淘汰的页面都由本次导航负责释放。
        await ReleaseAsync(created.Concat(retired));
        activity?.SetTag("router.status", result.Status.ToString());
        if (result.Error != null) activity?.SetStatus(ActivityStatusCode.Error);
        var elapsed = Stopwatch.GetElapsedTime(started);
        RouterDiagnostics.Publish(this, result.Status, elapsed);
        RouterDiagnostics.Navigation.Record(elapsed.TotalMilliseconds,
            new KeyValuePair<string, object?>("status", result.Status.ToString()));
        return result;

        async Task<NavigationResult> RunAsync() {
            while (redirects.CanResolve) {
                token.ThrowIfCancellationRequested();
                try {
                    to = Resolve(target);
                }
                catch (System.Text.RegularExpressions.RegexMatchTimeoutException ex) {
                    return new(NavigationStatus.MatchTimeout, from, ex);
                }
                catch (KeyNotFoundException ex) {
                    return new(NavigationStatus.NotFound, from, ex);
                }

                if (!redirects.Visit(to)) return new(NavigationStatus.RedirectLoop, from);
                to.RedirectedFrom = original;
                to.HistoryDelta = delta;
                to.IsReplace = replace;
                if (RouteMatcher.Redirect(to) is { } redirect) {
                    original ??= to;
                    target = target.Force ? redirect with { Force = true } : redirect;
                    continue;
                }

                if (!target.Force && (delta is null or 0) && from.FullPath == to.FullPath && Equals(to.State, from.State)
                    && from.Records.SequenceEqual(to.Records))
                    return new(NavigationStatus.Duplicate, from);

                var next = to.Records.Select((r, depth) => new RoutePage(r, RoutePage.KeyFor(r, to, depth))).ToArray();
                // 只复用连续相同的父级，不能把旧父级的子控件直接挂到另一个父级。
                var shared = 0;
                while (shared < Math.Min(next.Length, _active.Length)
                       && next[shared].Record == _active[shared].Record && next[shared].Key == _active[shared].Key) {
                    next[shared] = _active[shared];
                    shared++;
                }

                var guard = await PrepareAsync(to, from, next, shared, created, token, options => loading = options);
                token.ThrowIfCancellationRequested();
                if (guard.RedirectTo is { } location) {
                    original ??= to;
                    target = target.Force ? location with { Force = true } : location;
                    await ReleaseAsync(created);
                    created.Clear();
                    continue;
                }

                if (!guard.Allowed) return new(NavigationStatus.Cancelled, from);

                // 异步守卫等待期间，调用方可能已经清空缓存。不能重新挂载被释放的控件。
                if (next.Skip(shared).Any(page => !created.Contains(page) && Cache.Peek(page.Record, page.Key) != page))
                    return new(NavigationStatus.Cancelled, from);
                var bindings = next.SelectMany(page => page.Bindings.PrepareBindings(to)).ToArray();
                token.ThrowIfCancellationRequested();
                // 提交区间不包含 await，避免异步守卫回来后覆盖较新的导航。
                _committing = true;
                try {
                    var initial = from.Matched.Count == 0;
                    var previousEntry = delta.HasValue || initial && replace ? History.At(delta ?? 0) : null;
                    RouteBindings.ApplyParameters(bindings, () => History.Commit(to, replace, delta), ReportError);
                    DesktopHistory.Committed(History, to, initial, previousEntry);
                    Commit(to, from, next, shared, delta, created, retired);
                }
                finally {
                    _committing = false;
                }

                return new(NavigationStatus.Success, to);
            }

            return new(NavigationStatus.RedirectLoop, from);
        }
    }

    /// <summary>先执行离开、全局和复用守卫，最后才加载新页面并执行进入与解析守卫。</summary>
    /// <param name="to">待进入的目标。</param>
    /// <param name="from">导航前的快照。</param>
    /// <param name="next">准备显示的各层页面。</param>
    /// <param name="shared">从根开始连续复用的层数。</param>
    /// <param name="created">本次新建的页面，中止时统一释放。</param>
    /// <param name="token">新导航取代当前导航时触发的取消令牌。</param>
    /// <param name="loading">仅在实际加载失败时选择对应记录的错误模板。</param>
    private async Task<NavigationGuardResult> PrepareAsync(RouteContext to, RouteContext from,
        RoutePage[] next, int shared, List<RoutePage> created, CancellationToken token, Action<LoadOptions?> loading) {
        var guards = _active.Skip(shared).Reverse().SelectMany(page => page.BeforeLeave())
            .Concat(_before)
            .Concat(_active.Take(shared).SelectMany(page => page.BeforeUpdate()))
            .Concat(next.Skip(shared).SelectMany(page => page.Record.Policy.EnterGuards()));

        var decision = await Check(guards);
        if (!decision.Allowed) return decision;
        // 导航和预加载命中同一地址时等待正在运行的工厂，避免重复创建控件。
        await WaitForPreloadAsync(to, token);
        await Cache.PruneExpiredAsync();
        await Cache.DiscardIncompatibleAsync(to);
        for (int i = shared; i < next.Length; i++) {
            token.ThrowIfCancellationRequested();
            var page = next[i];
            if (Cache.Peek(page.Record, page.Key) is { } cached) {
                next[i] = cached;
                Cache.Lookup(page, true, to.MatchedPaths[i]);
            }
            else if (Cache.Prepared(page.Record, to) is { } prepared) {
                // 首次进入仍执行进入守卫。中止时和普通新页面一样释放，不触发缓存激活回调。
                Cache.Take(prepared);
                prepared.PreloadedFor = null;
                next[i] = prepared;
                created.Add(prepared);
                Cache.Lookup(page, true, to.MatchedPaths[i]);
            }
            else {
                if (page.Record.HasViews) Cache.Lookup(page, false, to.MatchedPaths[i]);
                var options = page.Record.Policy.Load;
                loading(options);
                var task = LoadPageAsync(page, to, token);
                if (!task.IsCompleted && !token.IsCancellationRequested && options.Pending is { } pending)
                    Report(() => {
                        var view = pending(to);
                        if (!token.IsCancellationRequested) ShowFeedback(view);
                    });
                next[i] = await task;
                created.Add(next[i]);
                loading(null);
            }
        }

        return await Check(next.Skip(shared).SelectMany(page => page.Targets)
            .OfType<IBeforeRouteEnter>().Select(g => new CancellableRouteGuard(g.BeforeRouteEnterAsync))
            .Concat(next.Skip(shared).SelectMany(p => p.Record.Policy.Load.Enter.Select(guard =>
                new CancellableRouteGuard((target, origin, ct) => guard(new(target, origin, p, ct))))))
            .Concat(_resolve));

        async Task<NavigationGuardResult> Check(IEnumerable<CancellableRouteGuard> sequence) {
            foreach (var guard in sequence.ToArray()) {
                token.ThrowIfCancellationRequested();
                using var span = RouterDiagnostics.Activities.StartActivity("router.guard");
                var guardStart = Stopwatch.GetTimestamp();
                Task<NavigationGuardResult>? task = null;
                NavigationGuardResult answer;
                try {
                    task = guard(to, from, token);
                    answer = await task.WaitAsync(token);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) {
                    // 旧守卫可能不响应令牌，退出等待后仍要观察它迟到的异常。
                    if (task != null) _ = ObserveCancelledGuardAsync(task);
                    throw;
                }
                finally {
                    RouterDiagnostics.Guard.Record(Stopwatch.GetElapsedTime(guardStart).TotalMilliseconds);
                }
                if (!answer.Allowed) return answer;
            }

            token.ThrowIfCancellationRequested();
            return NavigationGuard.Allow();
        }
    }

    /// <summary>提交页面与历史，先移出即将复用的缓存项，再放入离开的页面，避免误淘汰。</summary>
    /// <param name="to">已通过守卫的目标。</param>
    /// <param name="from">离开前的快照。</param>
    /// <param name="next">新页面链。</param>
    /// <param name="shared">原地更新的父级数量。</param>
    /// <param name="delta">历史游标偏移量，普通导航为 null。</param>
    /// <param name="created">本次新建的页面，用于区分首次进入和缓存激活。</param>
    /// <param name="retired">退出后等待释放的页面。</param>
    private void Commit(RouteContext to, RouteContext from, RoutePage[] next, int shared,
        int? delta, List<RoutePage> created, List<RoutePage> retired) {
        var leaving = _active.Skip(shared).Reverse().ToArray();
        for (var depth = 0; depth < next.Length; depth++) {
            var page = next[depth];
            Cache.Take(page);
            page.Path = to.MatchedPaths[depth];
        }

        IsBackNavigation = delta < 0;
        CurrentRoute = to;
        _active = next;
        ShowFeedback(null);
        var added = created.ToHashSet();
        foreach (var page in created) page.ActivateRouteRef();
        created.Clear();

        foreach (var page in leaving) {
            var cacheable = page.Record.HasViews && page.Record.EffectiveCache != CacheMode.None && _matcher.Records.Contains(page.Record);
            foreach (var target in page.Targets) {
                if (target is IRouteLeave leave) Report(() => leave.OnRouteLeave(from));
                if (cacheable && target is IRouteDeactivated inactive) Report(() => inactive.OnRouteDeactivated(from));
            }

            if (!cacheable) retired.Add(page);
            else Cache.Store(page, retired);
        }

        foreach (var property in new[]
                     { nameof(CurrentRoute), nameof(CanGoBack), nameof(CanGoForward), nameof(IsBackNavigation) })
            Notify(property);
        Report(((RouterCommand)BackCommand).Refresh);
        Report(((RouterCommand)ForwardCommand).Refresh);
        for (var i = 0; i < next.Length; i++) {
            foreach (var target in next[i].Targets) {
                if (i < shared) {
                    if (target is IRouteUpdate update) Report(() => update.OnRouteUpdate(to));
                }
                else {
                    if (target is IRouteEnter enter) Report(() => enter.OnRouteEnter(to));
                    if (!added.Contains(next[i]) && target is IRouteActivated active)
                        Report(() => active.OnRouteActivated(to));
                }
            }
        }
    }

    private async Task ReleaseAsync(IEnumerable<RoutePage> pages) {
        foreach (var page in pages) {
            try {
                await page.DisposeAsync();
            }
            catch (Exception ex) {
                ReportError(ex);
            }
        }
    }

    private async Task ObserveCancelledGuardAsync(Task task) {
        try { await task; }
        catch (OperationCanceledException) { }
        catch (Exception error) { ReportError(error); }
    }

    /// <summary>控件与命令没有可等待的返回值，统一观察同步调用和异步任务异常。</summary>
    /// <param name="router">发起导航的路由器。</param>
    /// <param name="navigate">延迟执行，确保同步重入异常也能被捕获。</param>
    internal static async Task ObserveNavigationAsync(IRouter router, Func<Task<NavigationResult>> navigate) {
        try { await navigate(); }
        catch (Exception error) {
            if (router is Router owner) owner.ReportError(error);
            else System.Diagnostics.Trace.TraceError(error.ToString());
        }
    }

    private void Report(Action callback) {
        try {
            callback();
        }
        catch (Exception ex) {
            ReportError(ex);
        }
    }
    // 异常观察者之间相互隔离，防止中断页面清理。
    internal void ReportError(Exception error) {
        if (Error is not { } handlers) {
            System.Diagnostics.Trace.TraceError(error.ToString());
            return;
        }
        foreach (Action<Exception> handler in handlers.GetInvocationList()) {
            try { handler(error); }
            catch (Exception ex) { System.Diagnostics.Trace.TraceError(ex.ToString()); }
        }
    }
}
