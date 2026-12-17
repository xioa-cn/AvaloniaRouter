using System.Runtime.CompilerServices;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace AvaloniaRouter;

public static partial class NavigationExtensions {
    /// <summary>解析对象形式的地址，不执行导航、守卫或重定向。</summary>
    /// <param name="router">当前路由器。</param>
    /// <param name="target">包含 Name、Params 或 Path、Query 等属性的对象。</param>
    public static RouteContext Resolve<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>(
        this IRouteNavigator router, T target) => router.Resolve(ToLocation(target));

    /// <summary>按对象地址追加历史，支持匿名对象中的路径参数、查询参数和锚点。</summary>
    /// <param name="router">当前路由器。</param>
    /// <param name="target">含 Name 或 Path 的地址对象，地址字段名不区分大小写。</param>
    /// <param name="cancellationToken">提交前可取消导航。</param>
    public static Task<NavigationResult> PushAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>(
        this IRouteNavigator router, T target, CancellationToken cancellationToken = default) =>
        router.PushAsync(ToLocation(target), cancellationToken);

    /// <summary>用对象地址替换当前历史项，保留更早的历史项。</summary>
    /// <param name="router">当前路由器。</param>
    /// <param name="target">含 Name 或 Path 的地址对象。</param>
    /// <param name="cancellationToken">提交前可取消导航。</param>
    public static Task<NavigationResult> ReplaceAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>(
        this IRouteNavigator router, T target, CancellationToken cancellationToken = default) =>
        router.ReplaceAsync(ToLocation(target), cancellationToken);

    /// <summary>将对象转换成统一的导航目标，路径匹配、编码和历史提交仍走同一条导航流程。</summary>
    /// <param name="target">路径、强类型地址或匿名对象。</param>
    private static RouteLocation ToLocation<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>(T target) {
        ArgumentNullException.ThrowIfNull(target);
        if (target is string path) return path;
        if (target is RouteLocation location) return location;

        // 按类型缓存公开属性的映射。无生成器或传入普通 DTO 时，运行时仍拒绝未知、重复字段。
        if (!AddressReaders.TryGetValue(typeof(T), out var fields)) {
            fields = new Dictionary<string, PropertyInfo>();
            foreach (var property in typeof(T).GetProperties(BindingFlags.Instance | BindingFlags.Public)) {
                var name = AddressFields.Normalize(property.Name);
                if (name == null || property.GetIndexParameters().Length != 0 ||
                    property.GetMethod?.IsPublic != true || !fields.TryAdd(name, property))
                    throw new ArgumentException(RouterMessages.Format(RouterMessage.InvalidAddressField, property.Name), nameof(target));
            }
            AddressReaders.AddOrUpdate(typeof(T), fields);
        }
        object? Field(string name) => fields.GetValueOrDefault(name)?.GetValue(target);

        var routeName = (string?)Field(AddressFields.Name);
        var routePath = (string?)Field(AddressFields.Path);
        var hash = (string?)Field(AddressFields.Hash);
        var query = ReadValues(Field(AddressFields.Query));
        var parameters = ReadValues(Field(AddressFields.Params));
        if (routeName == null && routePath == null && query == null && hash == null && parameters == null)
            throw new ArgumentException(RouterMessages.Format(RouterMessage.EmptyAddress), nameof(target));
        return CreateTarget(routeName, routePath, parameters, query) with {
            Hash = hash, State = Field(AddressFields.State), Force = (bool?)Field(AddressFields.Force) ?? false
        };
    }

    // 对可卸载模块使用弱类型键。只缓存属性与读取委托，不能捕获导航时传入的参数实例或窗口作用域。
    private static readonly ConditionalWeakTable<Type, Dictionary<string, PropertyInfo>> AddressReaders = new();
    private static readonly ConditionalWeakTable<Type, Func<object, Values>> Readers = new();

    /// <summary>供源码生成器注册嵌套参数的实际类型，确保 Native AOT 保留其公开属性。</summary>
    /// <param name="sample">供编译器推断匿名类型的样本，不保存样本及其属性值。</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void RegisterRouteValues<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>(T sample) =>
        Readers.AddOrUpdate(typeof(T), static value => Read((T)value));

    private static Values? ReadValues(object? values) {
        if (values == null) return null;
        if (values is System.Collections.IDictionary dictionary) return Read(dictionary);
        if (values is IEnumerable<KeyValuePair<string, string>> pairs) return Read(pairs);
        if (Readers.TryGetValue(values.GetType(), out var read)) return read(values);
        throw new ArgumentException(RouterMessages.Format(RouterMessage.MissingGenerator));
    }
}
