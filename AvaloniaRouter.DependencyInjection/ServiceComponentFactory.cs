using System.Diagnostics.CodeAnalysis;
using AvaloniaRouter;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>向当前作用域请求路由对象，容器返回的实例始终由容器管理。</summary>
/// <param name="provider">当前窗口所在的服务作用域。</param>
/// <param name="requireRegistration">是否禁止自动构造未注册的类型。</param>
public sealed class ServiceComponentFactory(IServiceProvider provider, bool requireRegistration = false) : IRouteComponentFactory
{
    /// <inheritdoc/>
    public RouteInstance Create([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type type)
    {
        var registered = requireRegistration ? provider.GetRequiredService(type) : provider.GetService(type);
        if (registered != null) return new(registered, OwnedByRouter: false);
        System.Diagnostics.Trace.TraceWarning(RouterMessages.Format(RouterMessage.ActivatingService, type));
        // 仅兼容模式允许回退。容器没有跟踪这个实例，由路由器负责释放。
        return new(ActivatorUtilities.CreateInstance(provider, type));
    }

    /// <inheritdoc/>
    public RouteInstance CreateKeyed(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type type, object key)
    {
        ArgumentNullException.ThrowIfNull(key);
        // 显式指定服务键时，即使在兼容模式下也只能从当前作用域按键解析。
        return new(provider.GetRequiredKeyedService(type, key), OwnedByRouter: false);
    }
}
