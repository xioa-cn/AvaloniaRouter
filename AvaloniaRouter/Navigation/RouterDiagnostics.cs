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
}
