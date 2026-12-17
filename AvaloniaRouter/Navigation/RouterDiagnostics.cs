using System.Runtime.CompilerServices;
using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace AvaloniaRouter;

/// <summary>使用标准 .NET 诊断接口，默认不记录地址、参数和业务状态。</summary>
public static class RouterDiagnostics {
    /// <summary>ActivityListener、OpenTelemetry 与 MeterListener 的订阅名称。</summary>
    public const string Name = "AvaloniaRouter";
    internal static readonly ActivitySource Activities = new(Name);
    private static readonly Meter Meter = new(Name);
    internal static readonly Histogram<double> Navigation = Meter.CreateHistogram<double>("router.navigation.duration", "ms");
    internal static readonly Histogram<double> Guard = Meter.CreateHistogram<double>("router.guard.duration", "ms");
    internal static readonly Counter<long> Cache = Meter.CreateCounter<long>("router.cache.events");

    private static readonly ConditionalWeakTable<IRouterHistory, List<Action<NavigationTiming>>> Observers = new();

    /// <summary>订阅窗口内完成的导航。可将数据写入日志或导出为应用所需格式，不包含地址或业务数据。</summary>
    /// <param name="router">要观察的路由器。</param>
    /// <param name="observer">在本次导航完成资源回收后调用。释放订阅即可停止接收。</param>
    public static IDisposable Observe(IRouter router, Action<NavigationTiming> observer) =>
        Router.Subscribe(Observers.GetValue(router.History, static _ => []), observer);

    internal static void Publish(Router router, NavigationStatus status, TimeSpan elapsed) {
        if (!Observers.TryGetValue(router.History, out var handlers) || handlers.Count == 0) return;
        var timing = new NavigationTiming(status, elapsed, router.Cache.Hits, router.Cache.Misses);
        foreach (var handler in handlers.ToArray()) {
            try { handler(timing); }
            catch (Exception error) { router.ReportError(error); }
        }
    }
}

/// <summary>一次导航的完成状态、总耗时和当前窗口的缓存累计计数。</summary>
/// <param name="Status">本次导航结果。</param>
/// <param name="Elapsed">包含守卫、页面创建、提交和清理的时间。</param>
/// <param name="CacheHits">累计缓存命中次数。</param>
/// <param name="CacheMisses">累计缓存未命中次数。</param>
public sealed record NavigationTiming(NavigationStatus Status, TimeSpan Elapsed, long CacheHits, long CacheMisses);
