using System.Diagnostics;
using AvaloniaRouter;

// 只测不需要 UI 线程和异步等待的纯路由。每个场景预热后独立报告耗时和线程分配的中位数。
foreach (var count in new[] { 30, 1000 }) {
    await using var router = Router.Create(routes => {
        for (int i = 0; i < count; i++) routes.Map($"/module{i}/:id").Name($"Module{i}");
    });
    RouteLocation path = $"/module{count - 1}/42?tab=overview";
    var named = new RouteLocation { Name = $"Module{count - 1}", Params = { ["id"] = "42" } };
    var forced = path with { Force = true };
    Console.WriteLine($"路由数 {count}");
    Measure("Resolve(path)", 5000, () => router.Resolve(path));
    Measure("Resolve(name)", 5000, () => router.Resolve(named));
    Measure("Replace(force)", 2000, () => {
        var navigation = router.ReplaceAsync(forced);
        if (!navigation.IsCompletedSuccessfully || !navigation.Result.Succeeded)
            throw new InvalidOperationException("基准要求导航同步成功。");
    });
    Measure("Add + remove", 20, () => router.AddRoute(b => b.Map("/plugin")).Dispose());
}

/// <summary>动作必须同步结束，避免将其他线程分配误记为零。</summary>
/// <param name="label">场景名称。</param>
/// <param name="iterations">每轮调用次数。</param>
/// <param name="action">待测操作。</param>
static void Measure(string label, int iterations, Action action) {
    for (int i = 0; i < Math.Min(iterations, 300); i++) action();
    var samples = new (double Time, long Bytes)[5];
    for (int round = 0; round < samples.Length; round++) {
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < iterations; i++) action();
        samples[round] = (Stopwatch.GetElapsedTime(start).TotalNanoseconds / iterations,
            (GC.GetAllocatedBytesForCurrentThread() - bytes) / iterations);
    }
    Console.WriteLine($"{label,-18} {samples.OrderBy(x => x.Time).ElementAt(2).Time,10:F0} ns/op " +
        $"{samples.OrderBy(x => x.Bytes).ElementAt(2).Bytes,10} B/op");
}
