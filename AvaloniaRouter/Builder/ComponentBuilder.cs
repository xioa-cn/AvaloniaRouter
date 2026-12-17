using System.Diagnostics.CodeAnalysis;
using Avalonia.Controls;

namespace AvaloniaRouter;

public abstract partial class RouteBuilderBase<TSelf> {
    /// <summary>在默认出口按类型创建页面。</summary>
    public TSelf Component<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TView>()
        where TView : Control => Component<TView>("default", null);

    /// <summary>显式按服务键解析页面。单个字符串参数始终表示服务键。</summary>
    /// <typeparam name="TView">向容器请求的页面类型。</typeparam>
    /// <param name="key">非空服务键。</param>
    /// <param name="outlet">用于显示该页面的出口名。</param>
    public TSelf KeyedComponent<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TView>(
        object key, string outlet = "default") where TView : Control {
        ArgumentNullException.ThrowIfNull(key);
        return Component<TView>(outlet, key);
    }

    /// <summary>按出口名创建页面。服务键请使用 KeyedComponent。</summary>
    /// <typeparam name="TView">Avalonia 页面控件类型。</typeparam>
    /// <param name="outlet">出口名称，默认显示在未命名的 RouterView 中。</param>
    public TSelf Component<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TView>(
        string outlet) where TView : Control => Component<TView>(outlet, key: null);

    /// <summary>保留旧版命名参数 key 的用法。新代码可使用 KeyedComponent。</summary>
    /// <typeparam name="TView">Avalonia 页面控件的服务类型。</typeparam>
    /// <param name="outlet">目标出口名称，省略时使用默认出口。</param>
    /// <param name="key">注册页面时使用的服务键，null 表示普通注册。</param>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    public TSelf Component<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TView>(
        string outlet = "default", object? key = null) where TView : Control {
        EnsureAvailable(outlet);
        if (outlet == "default") {
            Record.Component = typeof(TView);
            Record.ComponentKey = key;
        }
        else Record.Components.Add(outlet, new RouteComponent(typeof(TView), key));
        return Self;
    }

    /// <summary>使用已有控件，路由器不负责释放。一个实例同一时刻只能属于一个出口。</summary>
    /// <param name="instance">由调用方持有的控件。</param>
    /// <param name="outlet">目标出口名称。</param>
    public TSelf Component<TView>(TView instance, string outlet = "default") where TView : Control {
        ArgumentNullException.ThrowIfNull(instance);
        return SetFactory(outlet, _ => new(new RouteInstance(instance, OwnedByRouter: false)));
    }

    /// <summary>使用无参工厂创建控件，实例由路由器释放。</summary>
    /// <param name="factory">在实际加载时创建新控件的委托。</param>
    /// <param name="outlet">目标出口名称。</param>
    public TSelf Component<TView>(Func<TView> factory, string outlet = "default") where TView : Control {
        ArgumentNullException.ThrowIfNull(factory);
        return Component(_ => factory(), outlet);
    }

    /// <summary>按路由参数创建控件，实例由路由器释放。</summary>
    /// <param name="factory">接收路由上下文的同步工厂。</param>
    /// <param name="outlet">目标出口名称。</param>
    public TSelf Component<TView>(Func<RouteFactoryContext, TView> factory, string outlet = "default") where TView : Control {
        ArgumentNullException.ThrowIfNull(factory);
        return SetFactory(outlet, context => new(new RouteInstance(factory(context))));
    }

    /// <summary>异步加载控件，支持预加载与导航取消。</summary>
    /// <param name="factory">接收路由上下文的异步工厂。</param>
    /// <param name="outlet">目标出口名称。</param>
    public TSelf ComponentAsync<TView>(Func<RouteFactoryContext, Task<TView>> factory, string outlet = "default") where TView : Control {
        ArgumentNullException.ThrowIfNull(factory);
        return SetFactory(outlet, async context => new RouteInstance(await factory(context)));
    }

    private TSelf SetFactory(string outlet, Func<RouteFactoryContext, ValueTask<RouteInstance>> factory) {
        EnsureAvailable(outlet);
        Record.ViewFactories.Add(outlet, factory);
        return Self;
    }

    private void EnsureAvailable(string outlet) {
        ArgumentException.ThrowIfNullOrWhiteSpace(outlet);
        if (Record.Outlets.ContainsKey(outlet) || Record.Components.ContainsKey(outlet) || Record.ViewFactories.ContainsKey(outlet) ||
            (outlet == "default" && (Record.Component != null || Record.Factory != null)))
            throw new InvalidOperationException($"路由 {Record.Path} 已指定出口 {outlet} 的页面。");
    }

    /// <summary>按类型注册命名出口，与 Component&lt;TView&gt;(outlet) 等价。</summary>
    /// <param name="outlet">命名出口。</param>
    public TSelf View<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TView>(
        string outlet) where TView : Control => Component<TView>(outlet);

    /// <summary>按服务键解析命名出口的页面。</summary>
    /// <param name="outlet">命名出口。</param>
    /// <param name="key">页面服务键，null 表示普通注册。</param>
    public TSelf View<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TView>(
        string outlet, object? key) where TView : Control => Component<TView>(outlet, key);
}
