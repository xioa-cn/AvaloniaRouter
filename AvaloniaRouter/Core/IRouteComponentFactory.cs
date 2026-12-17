using System.Diagnostics.CodeAnalysis;

namespace AvaloniaRouter;

/// <summary>页面和视图模型的创建契约，核心库不依赖任何服务容器。</summary>
public interface IRouteComponentFactory {
    /// <summary>可选的页面作用域，随整层页面缓存和释放。返回 null 时共用当前工厂。</summary>
    /// <param name="router">当前窗口路由器，作用域不能接管它的释放责任。</param>
    IRouteComponentScope? CreatePageScope(IRouter router) => null;

    /// <summary>创建指定类型的页面或视图模型。</summary>
    /// <param name="type">注册时声明的类型，裁剪时保留公开构造函数。</param>
    /// <returns>创建的实例与释放责任。</returns>
    RouteInstance Create([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type type);

    /// <summary>按类型与服务键解析实例。未适配按键解析的工厂不能回退到默认实例。</summary>
    /// <param name="type">注册时声明的页面或视图模型类型。</param>
    /// <param name="key">注册服务时使用的非空键，保留键的原始类型。</param>
    /// <returns>解析的实例与释放责任。</returns>
    RouteInstance CreateKeyed([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type type,
        object key) => throw new NotSupportedException(RouterMessages.Format(RouterMessage.UnsupportedKey, type, key));
}

/// <summary>一层页面及其全部出口使用的独立组件作用域，由页面负责异步释放。</summary>
public interface IRouteComponentScope : IAsyncDisposable {
    /// <summary>从本作用域解析页面和控制器的工厂。</summary>
    IRouteComponentFactory Factory { get; }
}

/// <param name="Instance">创建的控件或视图模型。</param>
/// <param name="OwnedByRouter">为 true 时，由路由器在离开或淘汰缓存时释放。</param>
public readonly record struct RouteInstance(object Instance, bool OwnedByRouter = true);

internal sealed class DefaultComponentFactory : IRouteComponentFactory {
    public RouteInstance Create(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type type)
        => new(Activator.CreateInstance(type)!);
}
