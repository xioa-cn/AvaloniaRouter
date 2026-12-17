# API 索引

从要完成的操作查找接口。主要导航入口定义在 IRouter 和 NavigationExtensions 上，返回 `Task<NavigationResult>`。各表还列出了相关的构建器、控件和类型。

## 按职责选择接口

- `IRouteNavigator` 适合需要读取当前路由、Resolve、Push、Replace 和历史跳转的页面。
- `IRouteTable` 适合模块注册、查询和卸载。`IRouteGuards` 提供守卫、后置钩子和错误订阅。
- `IRouter` 继承以上接口，并提供控件安装、命令、预加载、缓存、历史及异步释放。默认 DI 适配器在同一作用域对四种接口返回同一实例。

## 导航和地址

| 成员 | 用途 |
| --- | --- |
| InstallDesktop(root, options) | 安装桌面交互，返回可解除的绑定 |
| Install(root) | 为窗口或局部控件树提供路由器 |
| Push / PushAsync | 追加历史并丢弃前进分支 |
| Replace / ReplaceAsync | 覆盖当前项，保留更早的历史 |
| PushNamedAsync | 使用名称和强类型参数导航 |
| Back / Forward / Go | 后退、前进或按偏移量跳转 |
| Resolve | 只解析目标，返回 RouteContext |
| CurrentRoute | 当前已提交的路由快照 |
| IsNavigating / IsReadyAsync | 查询是否正在导航或等待首屏完成 |
| GetView(depth, outlet) | 获取正在显示的默认或命名出口控件 |
| PreloadAsync | 准备指定地址或全部标记的页面 |

## 路由表和生命周期

| 成员 | 用途 |
| --- | --- |
| AddRoute / AddRoutes | 挂载路由，返回可释放的注册句柄 |
| HasRoute / GetRoutes | 按名称检查或读取 RouteRecordSnapshot 只读快照 |
| RemoveRoute / ClearRoutes | 移除指定子树或清空注册表 |
| AddRouteAsync / AddRoutesAsync | 等待同名替换引起的离屏清理 |
| RemoveRouteAsync / ClearRoutesAsync | 等待删除或清空引起的离屏清理 |
| WaitForRouteCleanupAsync | 等待已登记的清理，适用于同步入口及注销句柄 |
| BeforeEach / BeforeResolve | 支持双参 RouteGuard 和三参 CancellableRouteGuard |
| AfterEach / OnError | 观察导航结束或异常 |
| IBeforeRouteEnter | 新页面加载后检查是否允许进入 |
| IBeforeRouteLeave / IBeforeRouteUpdate | 在离开或复用实例之前检查 |
| IRouteEnter / IRouteUpdate / IRouteLeave | 观察已提交的页面变化 |
| IRouteActivated / IRouteDeactivated | 观察缓存页面激活与停用 |
| Cache.Changed / Hits / Misses | 缓存命中和淘汰事件及统计 |
| Cache.PruneExpiredAsync | 立即释放超过 TTL 的离屏页 |
| Cache.Remove / Cache.Clear | 按路径或全部释放离屏缓存 |

## 视图与绑定

| 成员 | 用途 |
| --- | --- |
| RouterView / RouterLink | 显示路由内容或发起导航 |
| UseRouter / UseRoute / UseLink | 读取路由器、可观察的路由和链接状态 |
| Controller / Component | 指定主控制器和页面 |
| AssignChildController | 把一个子控制器赋给主控制器属性 |
| Outlet / Props | 配置命名出口和属性映射 |
| Children / Redirect / Alias | 定义子路由、重定向、别名 |
| KeepAlive / Lazy / Preload | 控制页面复用和创建时机 |
| GetParam / GetQuery / GetMeta / GetState | 从快照读取有类型的值 |

## 导航结果

| NavigationStatus | 含义 |
| --- | --- |
| Success | 当前记录与历史已提交 |
| Duplicate | 当前地址和状态相同，未启用 Force |
| Cancelled | 守卫拒绝或主动取消 |
| Superseded | 新导航取代未完成的旧导航 |
| NotFound | 没有匹配记录 |
| OutOfRange | 历史偏移量越界 |
| RedirectLoop | 重定向循环或次数超限 |
| MatchTimeout | 路径匹配超时，Error 保存原始正则异常 |
| Error | 创建、绑定或守卫执行失败，查看 result.Error |

## 创建与选项

| 入口 | 行为 |
| --- | --- |
| Router.Create(configure / options) | 同步创建，尚未首次导航 |
| Router.CreateAsync(configure / options, token) | 创建并等待声明式预加载 |
| RouteBuilder.Map / Add / Build | 追加路径、追加记录、导出顶层列表 |
| RouteBuilder.Redirect / Fallback | 注册跳转记录或通配页面 |
| RouterOptions.Routes / History | 初始记录表、每个实例独立使用的历史 |
| Strict / Sensitive | 默认为 false，可按记录覆盖 |
| ParseQuery / StringifyQuery | 查询文本与按键分组的字符串数组互转 |
| CacheCapacity | 默认 20，按离屏页面层计数，允许 0 |
| Binding | RouteBindingOptions，支持 AddConverter<T> 和 UseInitialValueOnConversionError |
| ComponentFactory | 负责按类型或服务键解析实例 |
| AddKeyedAvaloniaRouter / CreateRouterScopeAsync | 在同一作用域选择独立路由器或为新窗口创建作用域 |
| AddAvaloniaRouter | 注册作用域服务，可指定 requireRegistration、cacheCapacity |

## 地址与读取方式

| 输入 RouteLocation | 说明 |
| --- | --- |
| Name / Path | 名称优先，单独传路径时不替换 Params |
| Params / ParamArrays | 路径段单值、重复段逐项编码 |
| Query / QueryArrays | 标量与数组，同名时数组覆盖标量 |
| Hash / State | 地址片段、仅内存保存的关联对象 |
| Force | 跳过重复判断，仍执行守卫和复用逻辑 |

| 输出 RouteContext | 说明 |
| --- | --- |
| Path / FullPath | 纯路径、含规范化查询及片段的完整地址 |
| Name / Hash / State | 最后一条记录名、锚点、关联状态 |
| Params / Query | 只读字典，值为已解码字符串 |
| GetParams / GetQueries | 保留元素边界的字符串数组副本 |
| GetParam<T> / GetQuery<T> | 类型转换，缺失或常见转换失败时用 fallback |
| Matched / MatchedPaths | 记录链与每层的实际路径，一一对应 |
| Meta / GetMeta<T> | 从父到子合并的键值和类型读取 |
| GetState<T> | 类型匹配后返回关联状态 |
| RedirectedFrom | 连续重定向时最初的目标 |

## 构建器和特性

| 成员 | 参数和注意事项 |
| --- | --- |
| Controller<T> | 无参、key、已有实例、Func 或上下文工厂 |
| Component<T> / View<T> | 单个字符串为出口名，View 是命名出口的简写 |
| KeyedComponent<T>(key, outlet) | 按服务键解析页面，省略 outlet 时显示在默认出口 |
| ControllerAsync / ComponentAsync | 接收 RouteFactoryContext，返回 Task<T> |
| AssignChildController<T> | assign 委托，可指定子模型的 key |
| Name / Title / Meta | 名称区分大小写，Title 是 Meta 中的标题 |
| Strict / Sensitive / Alias | 局部匹配策略和额外的地址模板 |
| ComponentModule / Pending / ErrorView / RetryLoad | 静态模块入口、临时视图和加载失败策略 |
| BeforePageEnter | 进入守卫中读取已装配的控件和控制器 |
| Cache / CachePolicy | 局部或全局控制 TTL、配额和缓存键策略 |
| LeaveTransition / RouterView.SelectTransition | 离场动画和按导航上下文选择整场动画 |
| Transition | 设置该层使用的 IPageTransition |
| Route | path、Name、Parent、View、ViewModel、LoadMode、PreloadPath、ControllerKey、ComponentKey |
| RouteParam / RouteQuery | 作用于公开可读写属性，名称默认取属性名 |
| RouteMeta / KeepAlive | 元信息与缓存策略 |

## 状态、命令和释放

| 成员 | 使用约定 |
| --- | --- |
| CanGoBack / CanGoForward | 是否有相邻历史项，仍需通过守卫 |
| IsBackNavigation | 最近提交的历史偏移是否小于零 |
| RoutesVersion | 运行期变更注册表时更新，链接据此重新解析 |
| BackCommand / ForwardCommand | 可执行状态跟随历史游标 |
| PushCommand | 参数用字符串或 RouteLocation |
| Router.Instance / Router.To | 逻辑树路由作用域、按钮或菜单项点击地址 |
| RouterView.Outlet / ContentTemplate | 默认名称 default，模板接收 RouteViewContext |
| RouterLink.To / Replace | 目标地址、是否覆盖当前历史 |
| IsActive / IsExactActive / IsNavigating | 链接激活、精确激活与自身导航状态 |
| RouterHooks.OnBeforeRouteLeave / OnBeforeRouteUpdate | 在创建阶段订阅局部守卫，句柄可提前注销 |
| IsExactLocation | 精确匹配记录、参数和完整地址，包含查询与锚点 |
| History.At / Current / Commit | 预览、读取、提交，由路由器负责调用 Commit |
| AutoSaveHistory / ResumeAsync | 自动保存成功导航并在启动时恢复当前项 |
| HistoryPersistence.LoadAsync / Capture / Entries | 加载、导出与还原可带 State 的历史项 |
| RouterDiagnostics.Name | ActivitySource 与 Meter 的订阅名称 |
| History.Export / SaveAsync | 导出快照、异步写入 JSON |
| MemoryHistory.Restore / LoadAsync | 从快照、流恢复历史 |
| RouteCache.Count / Contains | 离屏层数、按层实际路径查询 |
| IRouter.DisposeAsync | 取消并等待导航、预加载和清理，重置活动状态并释放资源 |
| IRouteComponentFactory.Create / CreateKeyed | 返回 RouteInstance，OwnedByRouter 决定释放责任 |

## 标题层级、反馈和资源替换

`route.ParentTitle` 返回直属父记录声明的标题。`route.Breadcrumbs` 按 Matched 顺序给出 Title、Path、Name 和 IsCurrent。Path 来自填好参数的 MatchedPaths，不含查询和锚点。标题缺省时先用名称，再用路径。父页和默认子页可能共享路径，必要时按 Name 导航。

```csharp
foreach (var item in router.CurrentRoute.Breadcrumbs)
    Console.WriteLine($"{item.Title}  {item.Path}");

RouterMessages.Translate = (id, culture) =>
    culture.TwoLetterISOLanguageName == "en" && id == RouterMessage.UnknownPath
        ? "No route matches {0}." : null;
```

Translate 是应用级资源入口，通常只在启动时设置一次。也可返回 `resources.GetString(id.ToString(), culture)`。模板参数从 0 开始，RouterMessage 的 XML 注释列出了每个默认模板。未提供翻译或格式错误时回退到内置中文。路由器自己的运行时异常、DI 提示和耗时面板使用这个入口，编译期诊断及第三方抛出的异常保持原始消息。

<!-- repository-links -->

---

**对照源码**　[Contracts.cs](../AvaloniaRouter/Navigation/Contracts.cs)

[← 故障排查手册](troubleshooting.md)　[文档目录](../README.md)　[构建与 Native AOT →](aot.md)
