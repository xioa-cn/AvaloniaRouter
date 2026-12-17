using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using Avalonia.Animation;
using Avalonia.Controls;

namespace AvaloniaRouter;

/// <summary>路由器初始化选项，每个窗口应使用独立的历史实例。</summary>
public sealed class RouterOptions {
    public List<RouteRecord> Routes { get; set; } = [];
    /// <summary>显式指定的历史实例。省略时每次创建路由器都生成独立的内存历史。</summary>
    public IRouterHistory? History { get; set; }
    /// <summary>区分末尾斜杠，可按路由单独覆盖。</summary>
    public bool Strict { get; set; }
    /// <summary>区分路径大小写，可按路由单独覆盖。</summary>
    public bool Sensitive { get; set; }
    /// <summary>解析不带问号的查询串，每个键可以有多个值。</summary>
    public Func<string, Dictionary<string, string[]>> ParseQuery { get; set; } = RouteQueryCodec.Parse;
    /// <summary>生成不带问号的查询串。</summary>
    public Func<IReadOnlyDictionary<string, string[]>, string> StringifyQuery { get; set; } = RouteQueryCodec.Stringify;
    /// <summary>读取路由参数和自动绑定属性时使用的转换规则。</summary>
    public RouteBindingOptions Binding { get; set; } = new();
    /// <summary>启动预热时按路由表选择具体地址。返回 null 跳过该记录，动态路径可提供示例参数。</summary>
    public Func<RouteRecordSnapshot, RouteLocation?>? WarmupTarget { get; set; }
    public int CacheCapacity { get; set; } = 20;
    /// <summary>注册时按路径、名称和元信息选择缓存规则。路由局部规则优先。</summary>
    public Func<RouteCacheContext, RouteCacheRule?>? CachePolicy { get; set; }
    /// <summary>用于计算离屏缓存的生存时间。</summary>
    public TimeProvider TimeProvider { get; set; } = TimeProvider.System;
    public IRouteComponentFactory ComponentFactory { get; set; } = new DefaultComponentFactory();
}

/// <summary>无缓存、按记录、按实际路径、按完整地址或自定义键缓存。</summary>
public enum CacheMode {
    None,
    ByRoute,
    ByPath,
    ByFullPath,
    Custom
}

/// <summary>Lazy 在导航时按需创建页面，Preload 在调用预加载入口时提前创建。</summary>
public enum RouteLoadMode { Lazy, Preload }

/// <summary>注册时可扩展的元信息，使用索引器存放业务键值。</summary>
public sealed class RouteMeta : Dictionary<string, object?> {
    public string? Title {
        get => this.GetValueOrDefault(nameof(Title)) as string;
        set => this[nameof(Title)] = value;
    }

    public bool KeepAlive {
        get => this.GetValueOrDefault(nameof(KeepAlive)) is true;
        set => this[nameof(KeepAlive)] = value;
    }
}

/// <summary>描述单个路由及其子树。注册完成后请使用动态路由 API 修改路由表。</summary>
public sealed class RouteRecord {
    public required string Path { get; init; }
    public string? Name { get; set; }
    public string? Redirect { get; set; }
    public Func<RouteContext, RouteLocation>? RedirectTo { get; set; }
    public bool? Strict { get; set; }
    public bool? Sensitive { get; set; }
    public string[] Alias { get; set; } = [];

    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)]
    public Type? Component { get; set; }
    /// <summary>默认出口的页面服务键。为空时仅按类型解析。</summary>
    public object? ComponentKey { get; set; }

    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors |
                                DynamicallyAccessedMemberTypes.PublicProperties)]
    public Type? ViewModel { get; set; }
    /// <summary>主控制器的服务键，与页面服务键互相独立。</summary>
    public object? ControllerKey { get; set; }
    internal Func<RouteFactoryContext, ValueTask<RouteInstance>>? ControllerFactory { get; set; }
    internal Dictionary<string, Func<RouteFactoryContext, ValueTask<RouteInstance>>> ViewFactories { get; init; } = [];
    internal List<ChildModelBinding> ChildModels { get; init; } = [];

    public Dictionary<string, RouteComponent> Components { get; init; } = [];
    public List<RouteRecord> Children { get; init; } = [];

    public RouteMeta Meta { get; init; } = new();
    /// <summary>页面首次加载策略，与离开页面后的缓存策略相互独立。</summary>
    public RouteLoadMode LoadMode { get; set; } = RouteLoadMode.Lazy;
    /// <summary>预加载动态路由时使用的具体地址，包含父级的参数。</summary>
    public string? PreloadPath { get; set; }
    public CacheMode CacheMode { get; set; }
    public RouteCacheRule? CacheRule { get; set; }
    internal LoadOptions Load { get; set; } = new();
    public Func<RouteContext, string>? CacheKey { get; set; }
    public IPageTransition? Transition { get; set; }
    public IPageTransition? LeaveTransition { get; set; }
    public RouteGuard? BeforeEnter { get; set; }
    public RouteGuardCollection BeforeEnterGuards { get; init; } = [];
    internal bool HasViews => Component != null || Factory != null || Components.Count > 0 ||
        ViewFactories.Count > 0 || Outlets.Count > 0;
    internal Dictionary<string, RouteRecord> Outlets { get; init; } = [];
    internal List<RouteProp> Props { get; init; } = [];
    public Func<RouteFactoryContext, Task<Control>>? Factory { get; init; }
}

/// <summary>保留子视图模型的构造函数与参数属性，装配委托直接调用属性赋值，兼容 Native AOT。</summary>
internal sealed class ChildModelBinding {
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicProperties)]
    internal Type ModelType { get; }
    internal object? Key { get; }
    internal Action<object, object> Assign { get; }

    internal ChildModelBinding([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors |
        DynamicallyAccessedMemberTypes.PublicProperties)] Type modelType, object? key, Action<object, object> assign) {
        ModelType = modelType;
        Key = key;
        Assign = assign;
    }
}

/// <summary>按需创建控件时传给工厂的上下文。</summary>
/// <param name="Router">当前导航所属的路由器。</param>
/// <param name="Route">待进入的目标快照。</param>
/// <param name="ComponentFactory">创建视图和视图模型的工厂。</param>
/// <param name="CancellationToken">被后续导航取代或主动取消时触发。</param>
public sealed record RouteFactoryContext(
    IRouter Router,
    RouteContext Route,
    IRouteComponentFactory ComponentFactory,
    CancellationToken CancellationToken);

/// <summary>导航目标。Name 与 Params 用于生成地址，直接传路径时可省略 Name。</summary>
public sealed record RouteLocation {
    /// <summary>相同地址也执行导航，仍经过守卫并遵循页面复用规则。</summary>
    public bool Force { get; init; }
    public string? Path { get; init; }
    public string? Name { get; init; }
    public Dictionary<string, string> Params { get; init; } = [];
    /// <summary>用于 :key+、:key*，每个元素单独编码。</summary>
    public Dictionary<string, string[]> ParamArrays { get; init; } = [];
    private readonly Dictionary<string, string> _query = [];
    private readonly bool _querySpecified;
    public Dictionary<string, string> Query {
        get => _query;
        init { _query = value; _querySpecified = true; }
    }
    /// <summary>多值查询，同名时覆盖 Query 中的单值。</summary>
    public Dictionary<string, string[]> QueryArrays { get; init; } = [];
    internal bool HasQuery => _querySpecified || Query.Count != 0 || QueryArrays.Count != 0;
    public string? Hash { get; init; }
    public object? State { get; init; }

    // 历史项同时包含原始完整地址和命中名称。不能按普通命名导航重新构造，否则会丢失别名和查询。
    internal bool IsHistoryEntry { get; init; }
    // 以最近的具名记录为起点，记录其下所有匿名子级的模板。历史不持有路由配置或页面。
    internal string[]? DescendantPaths { get; init; }

    // 自定义历史也可以传入 "/"，比较模板时与空路径视为同一层默认页。
    private static bool SameTemplate(string left, string right) =>
        left == right || RoutePath.IsIndex(left) && RoutePath.IsIndex(right);

    /// <summary>快照提供了名称时，桌面位置也必须属于相同的匿名子页链。</summary>
    /// <param name="name">该槽位保存的最近具名记录。</param>
    /// <param name="paths">该记录以下的匿名模板，具名叶子为 null。</param>
    internal bool MatchesHistorySlot(string? name, string[]? paths) {
        if (name == null) return true;
        if (Name != name || DescendantPaths?.Length != paths?.Length) return false;
        if (paths == null) return true;
        for (int i = 0; i < paths.Length; i++)
            if (!SameTemplate(DescendantPaths![i], paths[i])) return false;
        return true;
    }

    /// <summary>从已提交的路由建立历史项，保留匿名默认子页的具名祖先和匹配关系。</summary>
    /// <param name="route">重定向结束后实际提交的路由。</param>
    public static RouteLocation FromHistory(RouteContext route) {
        ArgumentNullException.ThrowIfNull(route);
        var chain = route.Records;
        int anchor = chain.Count - 1;
        while (anchor >= 0 && chain[anchor].Name == null) anchor--;
        if (anchor < 0 || anchor == chain.Count - 1) return FromHistory(route.FullPath, route.Name, route.State);

        var paths = new string[chain.Count - anchor - 1];
        for (int i = 0; i < paths.Length; i++) {
            var path = chain[anchor + 1 + i].Path;
            paths[i] = RoutePath.IsIndex(path) ? "" : path;
        }
        return new RouteLocation {
            IsHistoryEntry = true, Path = route.FullPath, State = route.State,
            Name = chain[anchor].Name, DescendantPaths = paths
        };
    }

    /// <summary>历史重放与桌面位置复用共用此检查。无名称的旧快照仍由完整地址决定。</summary>
    /// <param name="chain">当前候选模板对应的完整记录链。</param>
    internal bool MatchesHistory(IReadOnlyList<RouteDefinition> chain) {
        if (Name == null) return true;
        int anchor = chain.Count - 1 - (DescendantPaths?.Length ?? 0);
        if (anchor < 0 || chain[anchor].Name != Name) return false;
        for (int i = anchor + 1; i < chain.Count; i++) {
            var record = chain[i];
            var saved = DescendantPaths![i - anchor - 1];
            if (record.Name != null || !SameTemplate(record.Path, saved)) return false;
        }
        return true;
    }

    /// <summary>根据完整地址和叶子名称构造历史项。保存嵌套页面时优先传入完整 RouteContext。</summary>
    /// <param name="path">已提交的完整地址，包含原别名、查询和片段。</param>
    /// <param name="name">最终匹配的路由名称，未命名时传 null。</param>
    /// <param name="state">关联的业务状态。</param>
    public static RouteLocation FromHistory(string path, string? name, object? state = null) =>
        new() { Path = path, Name = name, State = state, IsHistoryEntry = true };

    public static implicit operator RouteLocation(string path) => new() { Path = path };
}

/// <summary>导航解析结果，保存匹配链和已解码参数的只读快照。</summary>
public sealed class RouteContext {
    internal RouteContext(string path, string fullPath, string hash, Dictionary<string, string> parameters,
        Dictionary<string, string[]> query, RouteDefinition[] matched, object? state, string[] paths,
        Dictionary<string, string[]>? repeated = null,
        IReadOnlyList<RouteRecordSnapshot>? snapshots = null, RouteBindingOptions? binding = null) {
        Binding = binding ?? new();
        Path = path;
        FullPath = fullPath;
        Hash = hash;
        Params = parameters.AsReadOnly();
        Query = query.ToDictionary(p => p.Key, p => p.Value.LastOrDefault() ?? "").AsReadOnly();
        _queries = query;
        _repeated = repeated ?? [];
        Records = matched;
        Matched = snapshots ?? [];
        MatchedPaths = Array.AsReadOnly(paths);
        State = state;
        var meta = new Dictionary<string, object?>();
        foreach (var route in matched)
        foreach (var pair in route.Meta)
            meta[pair.Key] = pair.Value;
        Meta = new RouteMetadata(meta);
    }

    internal static readonly RouteContext Empty = new("", "", "", [], [], [], null, []);
    /// <summary>最终匹配的叶子名称。匿名默认子页返回 null，具名祖先可从 Matched 查询。</summary>
    public string? Name => Matched.LastOrDefault()?.Name;
    public string Path { get; }
    public string FullPath { get; }
    public string Hash { get; }
    public object? State { get; }
    public IReadOnlyDictionary<string, string> Params { get; }
    public IReadOnlyDictionary<string, string> Query { get; }
    private readonly Dictionary<string, string[]> _queries;
    private readonly Dictionary<string, string[]> _repeated;
    internal bool IsRepeated(string name) => _repeated.ContainsKey(name);

    /// <summary>获取重复路径段，保留编码斜杠所在元素的边界。</summary>
    /// <param name="name">路径参数名。</param>
    public string[] GetParams(string name) => _repeated.TryGetValue(name, out var values)
        ? [.. values] : Params.TryGetValue(name, out var value) ? [value] : [];

    /// <summary>按原始顺序读取所有同名查询值。</summary>
    /// <param name="name">查询键。</param>
    public string[] GetQueries(string name) => _queries.TryGetValue(name, out var values) ? [.. values] : [];

    internal Dictionary<string, string[]> CopyQuery() => _queries.ToDictionary(p => p.Key, p => p.Value.ToArray());
    public RouteMetadata Meta { get; }
    public IReadOnlyList<RouteRecordSnapshot> Matched { get; }
    /// <summary>直属父记录声明的标题，根记录或未声明标题时返回 null。</summary>
    public string? ParentTitle => Matched.Count < 2 ? null : Matched[^2].Meta.Title;
    /// <summary>按匹配层级生成面包屑，标题依次回退到名称和实际路径。仅在访问时生成。</summary>
    public IReadOnlyList<RouteBreadcrumb> Breadcrumbs => _breadcrumbs ??= Array.AsReadOnly(Matched.Select((item, i) =>
        new RouteBreadcrumb(item.Meta.Title ?? item.Name ?? MatchedPaths[i], MatchedPaths[i], item.Name, i == Matched.Count - 1)).ToArray());
    private IReadOnlyList<RouteBreadcrumb>? _breadcrumbs;
    // 内部比较记录身份，公开的只读快照不参与匹配与复用。
    internal IReadOnlyList<RouteDefinition> Records { get; }
    /// <summary>与 Matched 同序的各层实际路径，不含查询与锚点。</summary>
    public IReadOnlyList<string> MatchedPaths { get; }
    /// <summary>历史跳转的有符号步数，普通追加或替换时为空。</summary>
    public int? HistoryDelta { get; internal set; }
    /// <summary>当前导航是否为主动替换历史。</summary>
    public bool IsReplace { get; internal set; }
    public RouteContext? RedirectedFrom { get; internal set; }

    /// <summary>读取路径参数并转换为指定类型。</summary>
    /// <typeparam name="T">目标类型。</typeparam>
    /// <param name="name">路径模板中的参数名。</param>
    /// <param name="fallback">缺失或转换失败时返回的值。</param>
    public T? GetParam<T>(string name, T? fallback = default) => ConvertValue(
        ReadInput(name, false, typeof(T)), fallback);
    /// <summary>读取查询参数并转换为指定类型。</summary>
    /// <typeparam name="T">目标类型。</typeparam>
    /// <param name="name">查询键。</param>
    /// <param name="fallback">缺失或转换失败时返回的值。</param>
    public T? GetQuery<T>(string name, T? fallback = default) => ConvertValue(
        ReadInput(name, true, typeof(T)), fallback);

    /// <summary>手动读取和特性绑定共享同一输入，缺失返回 null，空字符串仍是有效输入。</summary>
    /// <param name="name">参数键。</param>
    /// <param name="query">为 true 时读取查询，否则读取路径段。</param>
    /// <param name="type">目标类型，数组按原始元素边界读取。</param>
    internal object? ReadInput(string name, bool query, Type type) {
        if (!(query ? Query : Params).TryGetValue(name, out var value)) return null;
        if (!type.IsArray) return value;
        return query ? GetQueries(name) : GetParams(name);
    }
    /// <summary>读取按父子顺序合并的元信息。</summary>
    /// <typeparam name="T">目标类型。</typeparam>
    /// <param name="name">元信息键。</param>
    /// <param name="fallback">缺失或转换失败时返回的值。</param>
    public T? GetMeta<T>(string name, T? fallback = default) => ConvertValue(Meta.GetValueOrDefault(name), fallback);
    /// <summary>读取历史项附带的内存状态，类型不符时返回默认值。</summary>
    /// <typeparam name="T">业务对象类型。</typeparam>
    public T? GetState<T>() => State is T value ? value : default;

    internal RouteBindingOptions Binding { get; }

    private T? ConvertValue<T>(object? value, T? fallback) {
        if (value is null) return fallback;
        try {
            return (T?)Binding.ConvertTo(value, typeof(T));
        }
        catch (Exception ex) when (RouteBindingOptions.IsConversionError(ex)) {
            return fallback;
        }
    }
}

/// <summary>匹配链合并后的只读元信息。</summary>
public sealed class RouteMetadata : ReadOnlyDictionary<string, object?> {
    internal RouteMetadata(Dictionary<string, object?> values) : base(values) {
    }

    public string? Title => this.GetValueOrDefault("Title") as string;
    public bool KeepAlive => this.GetValueOrDefault("KeepAlive") is true;
}

/// <summary>面包屑中的单个层级。</summary>
/// <param name="Title">该层显示文字。</param>
/// <param name="Path">填充参数后的路径，不含查询或片段。</param>
/// <param name="Name">路由名，可用于区分路径相同的默认子页。</param>
/// <param name="IsCurrent">是否为当前匹配链的末项。</param>
public sealed record RouteBreadcrumb(string Title, string Path, string? Name, bool IsCurrent);
