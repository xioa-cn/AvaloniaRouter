using System.Diagnostics.CodeAnalysis;

namespace AvaloniaRouter;

/// <summary>标记视图模型，编译时按 XxxViewModel 匹配 XxxView。也支持直接标记控件。</summary>
/// <param name="path">子路由相对父路径拼接，空字符串表示默认子页，以 / 开头表示绝对路径。</param>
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
