using System.Diagnostics.CodeAnalysis;

namespace AvaloniaRouter;

/// <summary>路径注册入口。选择主模型后，返回可配置子模型的强类型构建器。</summary>
/// <param name="record">由 Map 创建的路由记录。</param>
public sealed class RouteRecordBuilder(RouteRecord record) : RouteBuilderBase<RouteRecordBuilder>(record) {
    /// <summary>通过当前路由工厂创建主模型。接入 DI 时优先解析已注册的服务。</summary>
    /// <typeparam name="TModel">页面主视图模型类型。</typeparam>
    public ModelRouteBuilder<TModel> Controller<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors |
                                    DynamicallyAccessedMemberTypes.PublicProperties)]
        TModel>() where TModel : class => SetController<TModel>(null);

    /// <summary>按服务键解析主模型。使用命名参数 key 可以明确区分服务键和模型实例。</summary>
    /// <typeparam name="TModel">主视图模型的服务类型。</typeparam>
    /// <param name="key">注册主模型时使用的服务键，null 表示普通注册。</param>
    public ModelRouteBuilder<TModel> Controller<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors |
                                    DynamicallyAccessedMemberTypes.PublicProperties)]
        TModel>(object? key) where TModel : class => SetController<TModel>(null, key);

    /// <summary>复用调用方提供的主模型，其生命周期由调用方管理。</summary>
    /// <param name="instance">已有模型，绑定参数时会更新该实例的属性。</param>
    public ModelRouteBuilder<TModel> Controller<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors |
                                    DynamicallyAccessedMemberTypes.PublicProperties)]
        TModel>(TModel instance) where TModel : class {
        ArgumentNullException.ThrowIfNull(instance);
        return SetController<TModel>(_ => new(new RouteInstance(instance, OwnedByRouter: false)));
    }

    /// <summary>按需创建主模型，路由器负责释放工厂返回的实例。</summary>
    /// <param name="factory">不需要路由参数的同步工厂。</param>
    public ModelRouteBuilder<TModel> Controller<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors |
                                    DynamicallyAccessedMemberTypes.PublicProperties)]
        TModel>(Func<TModel> factory) where TModel : class {
        ArgumentNullException.ThrowIfNull(factory);
        return Controller<TModel>(_ => factory());
    }

    /// <summary>通过路由上下文按需创建主模型。</summary>
    /// <param name="factory">可以读取目标、路由器、组件工厂和取消令牌的委托。</param>
    public ModelRouteBuilder<TModel> Controller<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors |
                                    DynamicallyAccessedMemberTypes.PublicProperties)]
        TModel>(Func<RouteFactoryContext, TModel> factory) where TModel : class {
        ArgumentNullException.ThrowIfNull(factory);
        return SetController<TModel>(context => new(new RouteInstance(factory(context))));
    }

    /// <summary>异步创建主模型，例如进入页面前加载初始数据。</summary>
    /// <param name="factory">异步页面工厂，应观察上下文中的取消令牌。</param>
    public ModelRouteBuilder<TModel> ControllerAsync<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors |
                                    DynamicallyAccessedMemberTypes.PublicProperties)]
        TModel>(Func<RouteFactoryContext, Task<TModel>> factory) where TModel : class {
        ArgumentNullException.ThrowIfNull(factory);
        return SetController<TModel>(async context => new RouteInstance(await factory(context)));
    }

    private ModelRouteBuilder<TModel> SetController<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors |
                                    DynamicallyAccessedMemberTypes.PublicProperties)]
        TModel>(Func<RouteFactoryContext, ValueTask<RouteInstance>>? factory, object? key = null) where TModel : class {
        if (Record.ViewModel != null) throw new InvalidOperationException(RouterMessages.Format(RouterMessage.DuplicateController, Record.Path));
        Record.ViewModel = typeof(TModel);
        Record.ControllerKey = key;
        Record.ControllerFactory = factory;
        return new(Record);
    }
}
