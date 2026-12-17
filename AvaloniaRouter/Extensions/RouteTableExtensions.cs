namespace AvaloniaRouter;

public static partial class NavigationExtensions {
    /// <summary>注册记录并等待同名替换产生的离屏页清理。</summary>
    /// <param name="router">当前窗口的路由器。</param>
    /// <param name="record">新增的路由记录。</param>
    public static Task<IDisposable> AddRouteAsync(this IRouteTable router, RouteRecord record) =>
        router.AddRoutesAsync([record]);

    /// <summary>挂载子路由并等待被替换页面释放。</summary>
    /// <param name="router">当前窗口的路由器。</param>
    /// <param name="parentName">父记录名称。</param>
    /// <param name="record">子路由记录。</param>
    public static Task<IDisposable> AddRouteAsync(this IRouteTable router, string parentName, RouteRecord record) =>
        router.AddRoutesAsync([record], parentName);

    /// <summary>使用构建器注册路由并等待被替换页面释放。</summary>
    /// <param name="router">当前窗口的路由器。</param>
    /// <param name="configure">注册一个或多个页面。</param>
    public static Task<IDisposable> AddRouteAsync(this IRouteTable router, Action<RouteBuilder> configure) =>
        router.AddRouteAsync(null, configure);

    /// <summary>使用构建器批量挂载到父级并等待清理。</summary>
    /// <param name="router">当前窗口的路由器。</param>
    /// <param name="parentName">父路由名称，为 null 时注册到顶层。</param>
    /// <param name="configure">注册页面的委托。</param>
    public static async Task<IDisposable> AddRouteAsync(this IRouteTable router, string? parentName, Action<RouteBuilder> configure) {
        var handle = router.AddRoute(parentName, configure);
        await router.WaitForRouteCleanupAsync();
        return handle;
    }

    /// <summary>批量注册并等待本轮路由表变更的离屏清理。清理异常通过 OnError 报告。</summary>
    /// <param name="router">当前窗口的路由器。</param>
    /// <param name="records">同一批次的路由树。</param>
    /// <param name="parentName">可选的父记录名称。</param>
    public static async Task<IDisposable> AddRoutesAsync(this IRouteTable router, IEnumerable<RouteRecord> records,
        string? parentName = null) {
        var handle = router.AddRoutes(records, parentName);
        await router.WaitForRouteCleanupAsync();
        return handle;
    }

    /// <summary>移除命名记录及子树，等待被淘汰的离屏页释放。</summary>
    /// <param name="router">当前窗口的路由器。</param>
    /// <param name="name">要移除的记录名称。</param>
    public static async Task<bool> RemoveRouteAsync(this IRouteTable router, string name) {
        var removed = router.RemoveRoute(name);
        await router.WaitForRouteCleanupAsync();
        return removed;
    }

    /// <summary>清空路由表并等待离屏页释放。活动页仍保留到下次成功导航或关闭。</summary>
    /// <param name="router">当前窗口的路由器。</param>
    public static async Task ClearRoutesAsync(this IRouteTable router) {
        router.ClearRoutes();
        await router.WaitForRouteCleanupAsync();
    }
}
