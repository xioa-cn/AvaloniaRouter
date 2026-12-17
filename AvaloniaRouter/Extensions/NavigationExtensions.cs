using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;

namespace AvaloniaRouter;

public static partial class NavigationExtensions
{
    /// <summary>动态注册链式路由，释放返回值时卸载本次创建的全部记录。</summary>
    /// <param name="router">当前路由器。</param>
    /// <param name="configure">注册一个或多个页面。</param>
    public static IDisposable AddRoute(this IRouteTable router, Action<RouteBuilder> configure) =>
        AddRoute(router, null, configure);

    /// <summary>向命名父节点挂载一批路由。</summary>
    /// <param name="router">当前路由器。</param>
    /// <param name="parentName">父记录名，为 null 时注册到顶层。</param>
    /// <param name="configure">子路由配置。</param>
    public static IDisposable AddRoute(this IRouteTable router, string? parentName, Action<RouteBuilder> configure) {
        var builder = new RouteBuilder();
        configure(builder);
        return router.AddRoutes(builder.Build(), parentName);
    }

    /// <summary>按名称导航。泛型标记确保匿名对象的公开属性在 Native AOT 下仍可读取。</summary>
    /// <param name="router">目标路由器。</param>
    /// <param name="name">路由名称。</param>
    /// <param name="parameters">与路径占位符同名的属性或字典。</param>
    /// <param name="query">查询参数对象或字典。</param>
    /// <param name="cancellationToken">取消导航的令牌。</param>
    public static Task<NavigationResult> PushNamedAsync<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TParams,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TQuery>(
        this IRouteNavigator router, string name, TParams parameters, TQuery query, CancellationToken cancellationToken = default) =>
        router.PushAsync(CreateTarget(name, null, Read(parameters), Read(query)), cancellationToken);

    /// <summary>使用路径参数导航到指定名称的路由。</summary>
    /// <param name="router">目标路由器。</param>
    /// <param name="name">路由名称。</param>
    /// <param name="parameters">包含路径参数的对象或字典。</param>
    /// <param name="cancellationToken">取消导航的令牌。</param>
    public static Task<NavigationResult> PushNamedAsync<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TParams>(
        this IRouteNavigator router, string name, TParams parameters, CancellationToken cancellationToken = default) =>
        router.PushAsync(CreateTarget(name, null, Read(parameters), null), cancellationToken);

    private sealed class Values {
        public Dictionary<string, string> Scalars { get; } = [];
        public Dictionary<string, string[]> Arrays { get; } = [];
        public void Set(string key, object data) {
            if (data is System.Collections.IEnumerable sequence and not string)
                Arrays[key] = sequence.Cast<object?>().Select(item => Convert.ToString(item, CultureInfo.InvariantCulture) ?? "").ToArray();
            else Scalars[key] = Convert.ToString(data, CultureInfo.InvariantCulture)!;
        }
    }

    private static RouteLocation CreateTarget(string? name, string? path, Values? parameters, Values? query) {
        var target = new RouteLocation { Name = name, Path = path, Params = parameters?.Scalars ?? [],
            ParamArrays = parameters?.Arrays ?? [] };
        return query == null ? target : target with { Query = query.Scalars, QueryArrays = query.Arrays };
    }

    private static Values Read<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>(T value)
    {
        var result = new Values();
        if (value is System.Collections.IDictionary dictionary) {
            foreach (System.Collections.DictionaryEntry pair in dictionary)
                if (pair.Key is string key && pair.Value != null) result.Set(key, pair.Value);
            return result;
        }
        if (value is IEnumerable<KeyValuePair<string, string>> pairs) {
            foreach (var pair in pairs) result.Set(pair.Key, pair.Value);
            return result;
        }
        foreach (var p in typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance))
            if (p.GetIndexParameters().Length == 0 && p.GetValue(value) is { } data)
                result.Set(p.Name, data);
        return result;
    }

    /// <summary>注册同步前置守卫。</summary>
    /// <param name="router">目标路由器。</param>
    /// <param name="guard">以目标和来源为参数的同步检查。</param>
    public static IDisposable BeforeEach(this IRouteGuards router, Func<RouteContext,RouteContext,NavigationGuardResult> guard) =>
        router.BeforeEach((to, from) => Task.FromResult(guard(to, from)));

    /// <summary>注册同步解析守卫。</summary>
    /// <param name="router">目标路由器。</param>
    /// <param name="guard">页面加载后执行的检查。</param>
    public static IDisposable BeforeResolve(this IRouteGuards router, Func<RouteContext,RouteContext,NavigationGuardResult> guard) =>
        router.BeforeResolve((to, from) => Task.FromResult(guard(to, from)));
}
