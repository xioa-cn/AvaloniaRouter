using AvaloniaRouter;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>找不到普通服务注册时的处理方式。指定键的请求始终要求精确注册。</summary>
public enum RouteServicePolicy {
    /// <summary>缺少注册立即报错。</summary>
    RequireRegistration,
    /// <summary>仅对未注册的普通服务使用 ActivatorUtilities，并将释放责任交给路由器。</summary>
    ActivateUnregistered
}

/// <summary>路由器与 Microsoft DI 的作用域集成，支持同一窗口中的多个独立路由器。</summary>
public static class RouterServiceExtensions {
    /// <summary>兼容原有注册方式，允许自动构造未注册的普通服务。</summary>
    /// <param name="services">应用服务集合。</param>
    /// <param name="configure">每个窗口的路由注册。</param>
    /// <param name="cacheCapacity">最大离屏页面层数。</param>
    public static IServiceCollection AddAvaloniaRouter(this IServiceCollection services,
        Action<RouteBuilder> configure, int cacheCapacity = 20) =>
        services.AddAvaloniaRouter(configure, false, cacheCapacity);

    /// <summary>通过布尔开关选择旧版兼容模式或严格模式。</summary>
    /// <param name="services">应用服务集合。</param>
    /// <param name="configure">每个窗口的路由注册。</param>
    /// <param name="requireRegistration">为 true 时禁止自动创建未注册类型。</param>
    /// <param name="cacheCapacity">最大离屏页面层数。</param>
    /// <param name="createPageScope">为每个有视图的页面层创建独立作用域。</param>
    public static IServiceCollection AddAvaloniaRouter(this IServiceCollection services,
        Action<RouteBuilder> configure, bool requireRegistration, int cacheCapacity = 20, bool createPageScope = false) {
        ArgumentOutOfRangeException.ThrowIfNegative(cacheCapacity);
        return services.AddAvaloniaRouter(configure, options => options.CacheCapacity = cacheCapacity,
            requireRegistration ? RouteServicePolicy.RequireRegistration : RouteServicePolicy.ActivateUnregistered,
            createPageScope);
    }

    /// <summary>按窗口配置完整选项，默认只解析明确注册的服务。首次解析路由器时校验配置。</summary>
    /// <param name="services">应用服务集合。</param>
    /// <param name="configure">构建当前窗口的路由表。</param>
    /// <param name="configureOptions">接收已填充路由表、历史、工厂及绑定规则的选项。</param>
    /// <param name="policy">普通服务缺失时的处理策略。</param>
    /// <param name="createPageScope">由每层页面持有独立的异步服务作用域。</param>
    public static IServiceCollection AddAvaloniaRouter(this IServiceCollection services,
        Action<RouteBuilder> configure, Action<RouterOptions> configureOptions,
        RouteServicePolicy policy = RouteServicePolicy.RequireRegistration, bool createPageScope = false) =>
        Register(services, null, configure, configureOptions, policy, createPageScope);

    /// <summary>按键注册独立路由器，使用 GetRequiredKeyedService&lt;IRouter&gt; 解析。</summary>
    /// <param name="services">应用服务集合。</param>
    /// <param name="key">路由器服务键，与页面服务键无关。</param>
    /// <param name="configure">构建该路由器的路由表。</param>
    /// <param name="configureOptions">设置匹配规则、历史、缓存和参数转换器。</param>
    /// <param name="policy">普通服务缺失时的处理策略。</param>
    /// <param name="createPageScope">是否按页面层隔离服务。</param>
    public static IServiceCollection AddKeyedAvaloniaRouter(this IServiceCollection services, object key,
        Action<RouteBuilder> configure, Action<RouterOptions>? configureOptions = null,
        RouteServicePolicy policy = RouteServicePolicy.RequireRegistration, bool createPageScope = false) {
        ArgumentNullException.ThrowIfNull(key);
        return Register(services, key, configure, configureOptions ?? (_ => { }), policy, createPageScope);
    }

    private static IServiceCollection Register(IServiceCollection services, object? key, Action<RouteBuilder> configure,
        Action<RouterOptions> options, RouteServicePolicy policy, bool pageScope) {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);
        ArgumentNullException.ThrowIfNull(options);
        if (!Enum.IsDefined(policy)) throw new ArgumentOutOfRangeException(nameof(policy));
        services.TryAddScoped<PageOwner>();
        RegisterHistory(services, key, pageScope);
        // 无键注册沿用普通 DI 接口，兼容不实现 IKeyedServiceProvider 的外部服务提供者。
        if (key == null) {
            services.TryAddScoped<IRouteComponentFactory>(sp => new ServiceComponentFactory(sp, policy == RouteServicePolicy.RequireRegistration));
            services.TryAddScoped<IRouteNavigator>(sp => sp.GetRequiredService<IRouter>());
            services.TryAddScoped<IRouteTable>(sp => sp.GetRequiredService<IRouter>());
            services.TryAddScoped<IRouteGuards>(sp => sp.GetRequiredService<IRouter>());
            services.AddScoped<IRouter>(Create);
        }
        else {
            services.TryAddKeyedScoped<IRouteComponentFactory>(key,
                (sp, _) => new ServiceComponentFactory(sp, policy == RouteServicePolicy.RequireRegistration));
            // 仅注册键控窗口时，也要让误用无键构造参数的页面得到明确的键提示。
            if (pageScope) services.TryAddScoped<IRouter>(sp => sp.GetRequiredService<PageOwner>().Borrow(null)!);
            services.TryAddKeyedScoped<IRouteNavigator>(key, (sp, k) => sp.GetRequiredKeyedService<IRouter>(k));
            services.TryAddKeyedScoped<IRouteTable>(key, (sp, k) => sp.GetRequiredKeyedService<IRouter>(k));
            services.TryAddKeyedScoped<IRouteGuards>(key, (sp, k) => sp.GetRequiredKeyedService<IRouter>(k));
            services.AddKeyedScoped<IRouter>(key, (sp, _) => Create(sp));
        }
        return services;

        IRouter Create(IServiceProvider sp) {
            if (sp.GetRequiredService<PageOwner>().Borrow(key) is { } borrowed) return borrowed;
            var routes = new RouteBuilder();
            configure(routes);
            var factory = Resolve<IRouteComponentFactory>(sp, key);
            var settings = new RouterOptions {
                Routes = routes.Build(), ComponentFactory = factory,
                History = Resolve<IRouterHistory>(sp, key),
                Binding = sp.GetService<RouteBindingOptions>() ?? new()
            };
            options(settings);
            if (pageScope) {
                if (!ReferenceEquals(settings.ComponentFactory, factory))
                    throw new InvalidOperationException(RouterMessages.Format(RouterMessage.PageFactoryRequired));
                settings.ComponentFactory = new PageScopeFactory(sp, key, factory);
            }
            return Router.Create(settings);
        }
    }

    // 窗口创建路由器时先创建历史，页面只借用已建好的历史。用私有键保留用户先注册的历史及其释放责任。
    private static void RegisterHistory(IServiceCollection services, object? key, bool pageScope) {
        var prior = services.LastOrDefault(d => d.ServiceType == typeof(IRouterHistory) && Equals(d.ServiceKey, key));
        if (prior != null && !pageScope) return;
        var privateKey = new object();
        if (prior != null) {
            var type = prior.IsKeyedService ? prior.KeyedImplementationType : prior.ImplementationType;
            var instance = prior.IsKeyedService ? prior.KeyedImplementationInstance : prior.ImplementationInstance;
            if (type != null)
                services.Add(ServiceDescriptor.DescribeKeyed(typeof(IRouterHistory), privateKey, type, prior.Lifetime));
            else if (instance is IRouterHistory history)
                services.AddKeyedSingleton(privateKey, history);
            else services.Add(ServiceDescriptor.DescribeKeyed(typeof(IRouterHistory), privateKey,
                (sp, _) => prior.IsKeyedService ? prior.KeyedImplementationFactory!(sp, key) : prior.ImplementationFactory!(sp),
                prior.Lifetime));
            services.Remove(prior);
        }
        IRouterHistory History(IServiceProvider sp) {
            var owner = sp.GetRequiredService<PageOwner>().Borrow(key);
            if (owner == null && prior == null) return new MemoryHistory();
            var actual = owner?.History ?? sp.GetRequiredKeyedService<IRouterHistory>(privateKey);
            // DI 会跟踪工厂返回的 IDisposable，转发对象本身必须不可释放。
            return actual is IDisposable or IAsyncDisposable ? new BorrowedHistory(actual) : actual;
        }
        if (key == null) services.AddScoped(History);
        else services.AddKeyedScoped(key, (sp, _) => History(sp));
    }

    internal static T Resolve<T>(IServiceProvider services, object? key) where T : class =>
        key == null ? services.GetRequiredService<T>() : services.GetRequiredKeyedService<T>(key);

    /// <summary>在窗口创建阶段立即验证路由表。失败时异步释放新作用域并向调用方抛出原异常。</summary>
    /// <param name="provider">根服务提供者。</param>
    /// <param name="key">可选路由器服务键。</param>
    /// <param name="preload">返回窗口之前执行路由表的预加载与预热策略。</param>
    /// <param name="cancellationToken">预热取消令牌。</param>
    public static async ValueTask<RouterWindowScope> CreateRouterScopeAsync(this IServiceProvider provider, object? key = null,
        bool preload = false, CancellationToken cancellationToken = default) {
        var scope = provider.CreateAsyncScope();
        try {
            var router = Resolve<IRouter>(scope.ServiceProvider, key);
            if (preload) await router.PreloadAsync(cancellationToken);
            return new RouterWindowScope(scope, router);
        }
        catch {
            await scope.DisposeAsync();
            throw;
        }
    }
}

/// <summary>由窗口持有的作用域，关闭窗口时应异步释放。</summary>
public sealed class RouterWindowScope : IAsyncDisposable {
    private readonly AsyncServiceScope _scope;
    internal RouterWindowScope(AsyncServiceScope scope, IRouter router) {
        _scope = scope;
        Router = router;
    }
    /// <summary>窗口作用域内的服务。</summary>
    public IServiceProvider Services => _scope.ServiceProvider;
    /// <summary>已通过配置校验的路由器。</summary>
    public IRouter Router { get; }
    /// <inheritdoc/>
    public ValueTask DisposeAsync() => _scope.DisposeAsync();
}
