using System.Diagnostics.CodeAnalysis;

namespace AvaloniaRouter;

/// <summary>标记视图模型，编译时按 XxxViewModel 匹配 XxxView。也支持直接标记控件。</summary>
/// <param name="path">子路由相对父路径拼接，子级 / 或空字符串表示本级首页，其他以 / 开头的模板为绝对路径。</param>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class RouteAttribute(string path) : Attribute {
    public string Path => path;
    public string? Name { get; set; }
    /// <summary>父路由特性所在的类型。一般填写父级 ViewModel，省略时注册为顶层路由。</summary>
    public Type? Parent { get; set; }
    /// <summary>首次加载策略，默认在实际导航时加载。</summary>
    public RouteLoadMode LoadMode { get; set; } = RouteLoadMode.Lazy;
    /// <summary>预加载时使用的完整地址。指定此项即启用预加载。</summary>
    public string? PreloadPath { get; set; }
    /// <summary>标记视图模型时可显式指定页面，优先于约定匹配。</summary>
    public Type? View { get; set; }
    /// <summary>直接标记控件时，可指定要创建的数据上下文类型。</summary>
    public Type? ViewModel { get; set; }
    /// <summary>按键解析主控制器，省略时使用普通类型注册。</summary>
    public string? ControllerKey { get; set; }
    /// <summary>按键解析页面，与主控制器的服务键互相独立。</summary>
    public string? ComponentKey { get; set; }
    /// <summary>额外匹配的路径列表。</summary>
    public string[] Alias { get; set; } = [];
    /// <summary>显式设置时覆盖全局尾斜杠规则。</summary>
    public bool Strict { get; set; }
    /// <summary>显式设置时覆盖全局大小写规则。</summary>
    public bool Sensitive { get; set; }
    /// <summary>默认出口的静态加载模块，实现 IRouteViewModule。与 View 和 ComponentKey 互斥。</summary>
    public Type? ComponentModule { get; set; }
    /// <summary>可无参创建的进入转场类型。</summary>
    public Type? Transition { get; set; }
    /// <summary>可无参创建的离开转场类型。</summary>
    public Type? LeaveTransition { get; set; }
    /// <summary>加载中显示的控件类型，DataContext 为 RouteContext。</summary>
    public Type? Pending { get; set; }
    /// <summary>加载失败时的控件类型，DataContext 为 RouteLoadError。</summary>
    public Type? ErrorView { get; set; }
    /// <summary>装配失败后允许的额外尝试次数。</summary>
    public int RetryLoad { get; set; }
    /// <summary>重试间隔，单位为毫秒。</summary>
    public int RetryDelayMilliseconds { get; set; }
}

/// <summary>在同一层声明一个命名出口，省略独立模型时保持控件自己的数据上下文。</summary>
/// <param name="name">与 RouterView.Outlet 一致的出口名。</param>
/// <param name="view">目标控件类型。</param>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class RouteOutletAttribute(string name, Type view) : Attribute {
    public string Name => name;
    public Type View => view;
    public string? ComponentKey { get; set; }
    public Type? ViewModel { get; set; }
    public string? ControllerKey { get; set; }
}

/// <summary>声明页面装配之后依次执行的守卫，类型应实现 IRoutePageGuard。</summary>
/// <param name="guard">提供静态 BeforePageEnterAsync 方法的类型。</param>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class BeforePageEnterAttribute(Type guard) : Attribute {
    public Type Guard => guard;
}

/// <summary>编译时将额外信息写入路由记录。</summary>
/// <param name="key">元信息键，例如 Title。</param>
/// <param name="value">可用作特性参数的常量。</param>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
public sealed class RouteMetaAttribute(string key, object value) : Attribute {
    public string Key => key;
    public object Value => value;
}

/// <summary>声明离屏缓存策略。</summary>
/// <param name="mode">按记录、实际路径或完整地址复用页面。</param>
[AttributeUsage(AttributeTargets.Class)]
public sealed class KeepAliveAttribute(CacheMode mode = CacheMode.ByRoute) : Attribute {
    public CacheMode Mode => mode;
    /// <summary>离屏有效期，单位为秒。省略表示不设期限。</summary>
    public int TtlSeconds { get; set; }
    /// <summary>同一记录的缓存容量。显式指定零表示不保存。</summary>
    public int Quota { get; set; }
}

/// <summary>把路径参数绑定到视图模型的可写属性，省略名称时使用属性名。</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class RouteParamAttribute(string? name = null) : Attribute {
    public string? Name => name;
}

/// <summary>把查询参数绑定到视图模型的可写属性。</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class RouteQueryAttribute(string? name = null) : Attribute {
    public string? Name => name;
}

/// <summary>为命名视图保留构造函数信息，防止 Type 存入字典后丢失裁剪标注。</summary>
public sealed class RouteComponent {
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)]
    public Type Type { get; }

    /// <summary>命名出口的页面服务键，与出口名称无关。</summary>
    public object? Key { get; }

    /// <summary>描述需要从组件工厂解析的命名出口页面。</summary>
    /// <param name="type">页面控件类型。</param>
    /// <param name="key">页面服务键，省略时仅按类型解析。</param>
    public RouteComponent([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type type,
        object? key = null) {
        Type = type;
        Key = key;
    }

    public static implicit operator RouteComponent(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)]
        Type type) => new(type);
}
