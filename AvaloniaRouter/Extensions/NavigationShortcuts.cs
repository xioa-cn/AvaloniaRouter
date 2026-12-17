using System.Diagnostics.CodeAnalysis;

namespace AvaloniaRouter;

/// <summary>与 Vue Router 同名的简写，返回的任务与对应的 Async 方法相同。</summary>
public static partial class NavigationExtensions {
    /// <summary>追加一条历史记录。</summary>
    /// <param name="router">当前路由器。</param>
    /// <param name="target">路径、RouteLocation 或匿名地址对象。</param>
    /// <param name="cancellationToken">提交前可取消导航。</param>
    public static Task<NavigationResult> Push<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>(
        this IRouteNavigator router, T target, CancellationToken cancellationToken = default) =>
        router.PushAsync(ToLocation(target), cancellationToken);

    /// <summary>替换当前历史项。</summary>
    /// <param name="router">当前路由器。</param>
    /// <param name="target">路径、RouteLocation 或匿名地址对象。</param>
    /// <param name="cancellationToken">提交前可取消导航。</param>
    public static Task<NavigationResult> Replace<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>(
        this IRouteNavigator router, T target, CancellationToken cancellationToken = default) =>
        router.ReplaceAsync(ToLocation(target), cancellationToken);

    /// <summary>在历史中后退一步。</summary>
    /// <param name="router">当前路由器。</param>
    /// <param name="cancellationToken">提交前可取消导航。</param>
    public static Task<NavigationResult> Back(
        this IRouteNavigator router, CancellationToken cancellationToken = default) =>
        router.BackAsync(cancellationToken);

    /// <summary>在历史中前进一步。</summary>
    /// <param name="router">当前路由器。</param>
    /// <param name="cancellationToken">提交前可取消导航。</param>
    public static Task<NavigationResult> Forward(
        this IRouteNavigator router, CancellationToken cancellationToken = default) =>
        router.ForwardAsync(cancellationToken);

    /// <summary>按偏移量移动历史游标。</summary>
    /// <param name="router">当前路由器。</param>
    /// <param name="delta">负数后退，正数前进，越界不移动。</param>
    /// <param name="cancellationToken">提交前可取消导航。</param>
    public static Task<NavigationResult> Go(
        this IRouteNavigator router, int delta, CancellationToken cancellationToken = default) =>
        router.GoAsync(delta, cancellationToken);
}
