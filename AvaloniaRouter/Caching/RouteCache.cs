namespace AvaloniaRouter;

/// <summary>全局缓存决策的只读输入。</summary>
public sealed record RouteCacheContext(string Path, string? Name, RouteMetadata Meta);

/// <summary>缓存策略，为空的字段沿用原行为。</summary>
/// <param name="TimeToLive">离屏有效期。</param>
/// <param name="Quota">本记录允许缓存的最大层数，零表示不保存。</param>
/// <param name="Mode">可选的缓存键策略。</param>
public sealed record RouteCacheRule(TimeSpan? TimeToLive = null, int? Quota = null, CacheMode? Mode = null);

/// <summary>缓存查询、领取和淘汰原因。</summary>
public enum RouteCacheEventKind { Hit, Miss, Capacity, Quota, Expired, Removed }
/// <summary>缓存事件不持有页面实例。</summary>
public sealed record RouteCacheEvent(RouteCacheEventKind Kind, string? Name, string Path);

/// <summary>只缓存离开屏幕的页面。链表末端为最近使用，达到上限时淘汰头部。</summary>
public sealed class RouteCache
{
    private readonly LinkedList<RoutePage> _pages = new();
    private readonly int _capacity;
    private readonly TimeProvider _clock;
    private readonly Action<Exception> _report;
    /// <summary>观察命中、未命中和淘汰。处理器应避免在缓存操作中重入。</summary>
    public event Action<RouteCacheEvent>? Changed;
    public long Hits { get; private set; }
    public long Misses { get; private set; }
    internal RouteCache(int capacity, TimeProvider clock, Action<Exception> report)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(capacity);
        _capacity = capacity;
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _report = report;
    }

    private bool Expired(RoutePage page) => page.Record.CacheRule?.TimeToLive is { } ttl &&
        _clock.GetElapsedTime(page.CachedAt) >= ttl;

    /// <summary>主动回收过期页面。导航及预加载也会在查缓存前执行。</summary>
    public ValueTask PruneExpiredAsync() => HasPages ? Evict(Expired, RouteCacheEventKind.Expired) : default;

    internal void Lookup(RoutePage page, bool hit, string path) {
        if (hit) Hits++; else Misses++;
        Publish(hit ? RouteCacheEventKind.Hit : RouteCacheEventKind.Miss, page, path);
    }

    private void Publish(RouteCacheEventKind kind, RoutePage page, string path) {
        RouterDiagnostics.Cache.Add(1, new KeyValuePair<string, object?>("event", kind.ToString()));
        if (Changed == null) return;
        var change = new RouteCacheEvent(kind, page.Record.Name, path);
        foreach (Action<RouteCacheEvent> handler in Changed.GetInvocationList()) {
            try { handler(change); }
            catch (Exception error) { _report(error); }
        }
    }

    internal bool HasPages => _pages.Count != 0;
    public int Count => _pages.Count(page => !Expired(page));
    public bool Contains(string path) => _pages.Any(page => page.Path == path && !Expired(page));
    internal RoutePage? Peek(RouteDefinition record, string key) =>
        _pages.FirstOrDefault(page => !Expired(page) && page.PreloadedFor == null && page.Record == record && page.Key == key);
    internal RoutePage? Prepared(RouteDefinition record, RouteContext target) =>
        _pages.FirstOrDefault(page => !Expired(page) && page.Record == record && page.PreloadedFor is { } prepared &&
            prepared.FullPath == target.FullPath && prepared.Records[^1] == target.Records[^1] &&
            ReferenceEquals(prepared.State, target.State));
    internal void Take(RoutePage page) => _pages.Remove(page);

    internal RoutePage? Store(RoutePage page)
    {
        page.CachedAt = _clock.GetTimestamp();
        _pages.AddLast(page);
        // 先执行记录配额，避免高频访问同一记录挤掉其他模块的页面。
        var quota = page.Record.CacheRule?.Quota;
        var limited = quota.HasValue && _pages.Count(item => item.Record == page.Record) > quota;
        if (!limited && _pages.Count <= _capacity) return null;
        var oldest = limited ? _pages.First(item => item.Record == page.Record) : _pages.First!.Value;
        _pages.Remove(oldest);
        Publish(limited ? RouteCacheEventKind.Quota : RouteCacheEventKind.Capacity, oldest, oldest.Path);
        return oldest;
    }

    /// <summary>删除路径对应的所有缓存层并异步释放资源。</summary>
    /// <param name="path">不含查询和片段的实际路径。</param>
    public ValueTask Remove(string path) => Evict(page => page.Path == path);
    public ValueTask Clear() => Evict(_ => true);

    internal async ValueTask Evict(Func<RoutePage,bool> predicate, RouteCacheEventKind reason = RouteCacheEventKind.Removed)
    {
        var removed = _pages.Where(predicate).ToArray();
        foreach (var page in removed) _pages.Remove(page);
        // 从链表移出的每个页面都必须尝试释放，不能因第一项失败而遗失后续资源。
        List<Exception>? errors = null;
        foreach (var page in removed) {
            Publish(reason, page, page.Path);
            try { await page.DisposeAsync(); }
            catch (Exception error) { (errors ??= []).Add(error); }
        }
        if (errors != null) throw new AggregateException("部分离屏页面释放失败。", errors);
    }
}
