using System.Globalization;

namespace AvaloniaRouter;

/// <summary>运行时消息标识。资源文件可用枚举名称作键，位置参数与中文模板一致。</summary>
public enum RouterMessage {
    /// <summary>当前页面属于无键路由器，请使用无键解析。</summary>
    UnkeyedOwner,
    /// <summary>路由 {0} 下只能声明一个默认子页，/ 和空字符串等价。</summary>
    DuplicateIndex,
    /// <summary>当前页面属于键控路由器“{0}”，请使用相同的键解析，例如 [FromKeyedServices("{0}")]。</summary>
    KeyedOwner,
    /// <summary>页面作用域需要从容器解析工厂，请按路由器键注册 IRouteComponentFactory。</summary>
    PageFactoryRequired,
    /// <summary>普通服务 {0} 未注册，正在使用 ActivatorUtilities 创建实例。</summary>
    ActivatingService,
    /// <summary>路由 {0} 已指定出口 {1} 的页面。</summary>
    DuplicateComponent,
    /// <summary>路由 {0} 已指定主模型。</summary>
    DuplicateController,
    /// <summary>请直接在路由上配置默认出口。</summary>
    DefaultOutlet,
    /// <summary>请选择主控制器上可公开读写的属性。</summary>
    InvalidProperty,
    /// <summary>属性 {0} 已映射。</summary>
    DuplicateMapping,
    /// <summary>部分离屏页面释放失败。</summary>
    CacheDisposal,
    /// <summary>Router.To 仅支持路径字符串或 RouteLocation。</summary>
    UnsupportedTarget,
    /// <summary>{0}  {1:F1} ms  缓存命中 {2}/{3}</summary>
    Timing,
    /// <summary>当前组件工厂不支持按键解析 {0}，服务键为“{1}”。</summary>
    UnsupportedKey,
    /// <summary>属性 {0} 不能同时绑定路径参数和查询参数。</summary>
    ConflictingBinding,
    /// <summary>属性 {0} 必须是公开可读写的非索引属性。</summary>
    InvalidBinding,
    /// <summary>路由 {0} 的服务键缺少对应的模型或页面类型。</summary>
    MissingKeyedType,
    /// <summary>路由 {0} 的页面类型必须继承 Control。</summary>
    InvalidView,
    /// <summary>路由 {0} 的出口“{1}”重复。</summary>
    DuplicateOutlet,
    /// <summary>自定义缓存需要提供缓存键选择器。</summary>
    MissingCacheKey,
    /// <summary>路由 {0} 只能设置一种重定向方式。</summary>
    DuplicateRedirect,
    /// <summary>路由 {0} 的子树包含循环。</summary>
    CyclicRoute,
    /// <summary>路由 {0} 的缓存配额须为非负数且有效期须为正数。</summary>
    InvalidCacheRule,
    /// <summary>路由 {0} 的自定义缓存需要缓存键。</summary>
    MissingRouteCacheKey,
    /// <summary>命名出口需配置一个页面，路由级配置应写在外层。</summary>
    InvalidOutlet,
    /// <summary>路由 {0} 已注册视图模型，请使用 .Component&lt;TView&gt;() 指定页面。</summary>
    MissingComponent,
    /// <summary>路由 {0} 的资源释放失败。</summary>
    PageDisposal,
    /// <summary>路由 {0} 的创建工厂返回了 null。</summary>
    NullInstance,
    /// <summary>请至少注册一条路由。</summary>
    EmptyRegistration,
    /// <summary>找不到名为“{0}”的父路由。</summary>
    MissingParent,
    /// <summary>不能替换挂载目标或其祖先。</summary>
    InvalidReplacement,
    /// <summary>同一批次中路由名重复：{0}。</summary>
    DuplicateBatchName,
    /// <summary>请在路由创建页面或视图模型时调用 UseRouter()/UseRoute() 并保存返回值，或从已挂载的控件获取路由。</summary>
    MissingContext,
    /// <summary>导航地址字段“{0}”未知、重复或不可读。</summary>
    InvalidAddressField,
    /// <summary>请指定名称、路径、路径参数、查询参数或锚点。</summary>
    EmptyAddress,
    /// <summary>匿名 Params 和 Query 需要在调用项目引用 AvaloniaRouter.Generator。也可传入字符串字典或使用 PushNamedAsync。</summary>
    MissingGenerator,
    /// <summary>历史快照为空。</summary>
    EmptySnapshot,
    /// <summary>历史路径必须从根路径开始。</summary>
    InvalidPath,
    /// <summary>桌面状态与历史地址不匹配或滚动位置无效。</summary>
    InvalidPosition,
    /// <summary>状态数量与历史地址数量不一致。</summary>
    StateCount,
    /// <summary>路由名称数量与历史地址数量不一致。</summary>
    NameCount,
    /// <summary>历史地址、路由身份或游标与快照不一致，请先按原顺序恢复历史。</summary>
    RestoreOrder,
    /// <summary>历史项缺少完整路径。</summary>
    MissingHistoryPath,
    /// <summary>路由名称“{0}”重复。</summary>
    DuplicateName,
    /// <summary>找不到名为“{0}”的路由。</summary>
    UnknownName,
    /// <summary>当前没有可复用的路由。</summary>
    MissingCurrent,
    /// <summary>没有匹配路径“{0}”的路由。</summary>
    UnknownPath,
    /// <summary>重定向函数不能返回 null。</summary>
    NullRedirect,
    /// <summary>无效的路由路径段“{0}”。</summary>
    InvalidSegment,
    /// <summary>参数 {0} 不是重复参数。</summary>
    UnexpectedArray,
    /// <summary>缺少路径参数 {0}。</summary>
    MissingParameter,
    /// <summary>请实现 BeforeRouteEnterAsync 的双参数或含取消令牌重载。</summary>
    EnterGuard,
    /// <summary>请实现 BeforeRouteLeaveAsync 的双参数或含取消令牌重载。</summary>
    LeaveGuard,
    /// <summary>请实现 BeforeRouteUpdateAsync 的双参数或含取消令牌重载。</summary>
    UpdateGuard,
    /// <summary>路由提交期间禁止重入导航。请在守卫中返回重定向，或在 AfterEach 中发起下一次导航。</summary>
    ReentrantNavigation,
    /// <summary>路由 {0} 重复配置了 Pending。</summary>
    DuplicatePending,
    /// <summary>路由 {0} 重复配置了 ErrorView。</summary>
    DuplicateErrorView,
    /// <summary>路由 {0} 重复配置了 RetryLoad。</summary>
    DuplicateRetry,
    /// <summary>预加载期间路由表已更改。</summary>
    PreloadChanged,
    /// <summary>预加载地址 {0} 未命中注册路径 {1}。</summary>
    InvalidPreload,
    /// <summary>预热目标未命中注册路径 {0}。</summary>
    InvalidWarmup,
    /// <summary>预加载遇到循环重定向 {0}。</summary>
    PreloadLoop,
}

/// <summary>运行时消息资源。应用可在启动时安装按 UI 区域性查找模板的委托。</summary>
public static class RouterMessages {
    /// <summary>接收消息标识和当前 UI 区域性。返回 null 时沿用内置中文模板。</summary>
    public static Func<RouterMessage, CultureInfo, string?>? Translate { get; set; }

    /// <summary>使用应用资源格式化消息。资源查找或格式化失败时回退，保留原始路由错误。</summary>
    /// <param name="message">稳定的消息标识。</param>
    /// <param name="arguments">模板中从零开始的位置参数。</param>
    public static string Format(RouterMessage message, params object?[] arguments) {
        if (Translate is { } translate) {
            try {
                if (translate(message, CultureInfo.CurrentUICulture) is { } translated)
                    return string.Format(CultureInfo.CurrentCulture, translated, arguments);
            }
            catch (Exception error) { System.Diagnostics.Trace.TraceWarning(error.ToString()); }
        }
        var template = message switch {
            RouterMessage.DuplicateIndex => "路由 {0} 下只能声明一个默认子页，/ 和空字符串等价。",
            RouterMessage.UnkeyedOwner => "当前页面属于无键路由器，请使用无键解析。",
            RouterMessage.KeyedOwner => "当前页面属于键控路由器“{0}”，请使用相同的键解析，例如 [FromKeyedServices(\"{0}\")]。",
            RouterMessage.PageFactoryRequired => "页面作用域需要从容器解析工厂，请按路由器键注册 IRouteComponentFactory。",
            RouterMessage.ActivatingService => "普通服务 {0} 未注册，正在使用 ActivatorUtilities 创建实例。",
            RouterMessage.DuplicateComponent => "路由 {0} 已指定出口 {1} 的页面。",
            RouterMessage.DuplicateController => "路由 {0} 已指定主模型。",
            RouterMessage.DefaultOutlet => "请直接在路由上配置默认出口。",
            RouterMessage.InvalidProperty => "请选择主控制器上可公开读写的属性。",
            RouterMessage.DuplicateMapping => "属性 {0} 已映射。",
            RouterMessage.CacheDisposal => "部分离屏页面释放失败。",
            RouterMessage.UnsupportedTarget => "Router.To 仅支持路径字符串或 RouteLocation。",
            RouterMessage.Timing => "{0}  {1:F1} ms  缓存命中 {2}/{3}",
            RouterMessage.UnsupportedKey => "当前组件工厂不支持按键解析 {0}，服务键为“{1}”。",
            RouterMessage.ConflictingBinding => "属性 {0} 不能同时绑定路径参数和查询参数。",
            RouterMessage.InvalidBinding => "属性 {0} 必须是公开可读写的非索引属性。",
            RouterMessage.MissingKeyedType => "路由 {0} 的服务键缺少对应的模型或页面类型。",
            RouterMessage.InvalidView => "路由 {0} 的页面类型必须继承 Control。",
            RouterMessage.DuplicateOutlet => "路由 {0} 的出口“{1}”重复。",
            RouterMessage.MissingCacheKey => "自定义缓存需要提供缓存键选择器。",
            RouterMessage.DuplicateRedirect => "路由 {0} 只能设置一种重定向方式。",
            RouterMessage.CyclicRoute => "路由 {0} 的子树包含循环。",
            RouterMessage.InvalidCacheRule => "路由 {0} 的缓存配额须为非负数且有效期须为正数。",
            RouterMessage.MissingRouteCacheKey => "路由 {0} 的自定义缓存需要缓存键。",
            RouterMessage.InvalidOutlet => "命名出口需配置一个页面，路由级配置应写在外层。",
            RouterMessage.MissingComponent => "路由 {0} 已注册视图模型，请使用 .Component<TView>() 指定页面。",
            RouterMessage.PageDisposal => "路由 {0} 的资源释放失败。",
            RouterMessage.NullInstance => "路由 {0} 的创建工厂返回了 null。",
            RouterMessage.EmptyRegistration => "请至少注册一条路由。",
            RouterMessage.MissingParent => "找不到名为“{0}”的父路由。",
            RouterMessage.InvalidReplacement => "不能替换挂载目标或其祖先。",
            RouterMessage.DuplicateBatchName => "同一批次中路由名重复：{0}。",
            RouterMessage.MissingContext => "请在路由创建页面或视图模型时调用 UseRouter()/UseRoute() 并保存返回值，或从已挂载的控件获取路由。",
            RouterMessage.InvalidAddressField => "导航地址字段“{0}”未知、重复或不可读。",
            RouterMessage.EmptyAddress => "请指定名称、路径、路径参数、查询参数或锚点。",
            RouterMessage.MissingGenerator => "匿名 Params 和 Query 需要在调用项目引用 AvaloniaRouter.Generator。也可传入字符串字典或使用 PushNamedAsync。",
            RouterMessage.EmptySnapshot => "历史快照为空。",
            RouterMessage.InvalidPath => "历史路径必须从根路径开始。",
            RouterMessage.InvalidPosition => "桌面状态与历史地址不匹配或滚动位置无效。",
            RouterMessage.NameCount => "路由名称数量与历史地址数量不一致。",
            RouterMessage.StateCount => "状态数量与历史地址数量不一致。",
            RouterMessage.RestoreOrder => "历史地址、路由身份或游标与快照不一致，请先按原顺序恢复历史。",
            RouterMessage.MissingHistoryPath => "历史项缺少完整路径。",
            RouterMessage.DuplicateName => "路由名称“{0}”重复。",
            RouterMessage.UnknownName => "找不到名为“{0}”的路由。",
            RouterMessage.MissingCurrent => "当前没有可复用的路由。",
            RouterMessage.UnknownPath => "没有匹配路径“{0}”的路由。",
            RouterMessage.NullRedirect => "重定向函数不能返回 null。",
            RouterMessage.InvalidSegment => "无效的路由路径段“{0}”。",
            RouterMessage.UnexpectedArray => "参数 {0} 不是重复参数。",
            RouterMessage.MissingParameter => "缺少路径参数 {0}。",
            RouterMessage.EnterGuard => "请实现 BeforeRouteEnterAsync 的双参数或含取消令牌重载。",
            RouterMessage.LeaveGuard => "请实现 BeforeRouteLeaveAsync 的双参数或含取消令牌重载。",
            RouterMessage.UpdateGuard => "请实现 BeforeRouteUpdateAsync 的双参数或含取消令牌重载。",
            RouterMessage.ReentrantNavigation => "路由提交期间禁止重入导航。请在守卫中返回重定向，或在 AfterEach 中发起下一次导航。",
            RouterMessage.DuplicatePending => "路由 {0} 重复配置了 Pending。",
            RouterMessage.DuplicateErrorView => "路由 {0} 重复配置了 ErrorView。",
            RouterMessage.DuplicateRetry => "路由 {0} 重复配置了 RetryLoad。",
            RouterMessage.PreloadChanged => "预加载期间路由表已更改。",
            RouterMessage.InvalidPreload => "预加载地址 {0} 未命中注册路径 {1}。",
            RouterMessage.InvalidWarmup => "预热目标未命中注册路径 {0}。",
            RouterMessage.PreloadLoop => "预加载遇到循环重定向 {0}。",
            _ => throw new ArgumentOutOfRangeException(nameof(message))
        };
        return string.Format(CultureInfo.CurrentCulture, template, arguments);
    }
}
