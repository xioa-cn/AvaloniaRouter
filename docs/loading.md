# 加载与缓存

`Map` 和 `ComponentAsync` 默认懒加载。注册只描述页面，实际创建 Avalonia 控件时应在 UI 线程上执行。这里的加载策略针对页面、视图模型和工厂，不需要运行时动态加载程序集。

```csharp
await using var router = await Router.CreateAsync(routes =>
{
    routes.Map("/home").Controller(ctx => new HomeViewModel(ctx.Router)).Component<HomeView>()
        .AssignChildController<WorkspaceShortcutViewModel>((home, projects) => home.Projects = projects)
        .AssignChildController<UserShortcutViewModel>((home, users) => home.Users = users).Preload();
    routes.Map("/user/:id").Controller<UserViewModel>().Component<UserView>()
        .Name("User").Preload("/user/1001").KeepAlive(CacheMode.ByPath);
    routes.Map("/admin").Component<AdminView>().Lazy();
});
await router.ReplaceAsync("/home");
await router.PreloadAsync("/user/1002");
```

- `Router.CreateAsync` 创建路由器并等待所有标记的页面准备好。同步 `Router.Create` 和 DI 注册只构建路由表，在适合的时机调用 `await router.PreloadAsync()`。Demo 的 `MainViewModel.InitializeAsync` 先展示首页，再预加载常规设置及用户 1001。
- `await router.PreloadAsync("/user/1002")` 主动预加载指定地址，也接受命名路由。动态模板需要具体参数，可用 `.Preload("/user/1001")` 或 `[Route("/user/:id", Name = "User", PreloadPath = "/user/1001")]`。静态路径可用 `[Route("/home", LoadMode = RouteLoadMode.Preload)]`。声明式 `RouteRecord` 提供相同属性。
- 预加载解析重定向并创建匹配链，保留实际导航时的守卫、参数写入和进入回调，不修改历史记录或当前路由。预加载会执行构造函数和异步工厂，请勿在其中提前读取需要授权的数据。权限检查通过后再读取，或为受限页面保留懒加载。
- 预加载页和离屏缓存共用 `CacheCapacity`，可用 `await router.Cache.Clear()` 释放。第一次导航命中时取走预加载实例，离开后的复用由 `KeepAlive` 单独控制。加载失败时释放本次临时实例，异常传给调用者，允许重试。

## 导航和资源管理

- 通过 `BeforeEach`、`BeforeEnter`、`BeforeResolve` 返回允许、取消或重定向。守卫中使用 `NavigationGuard.Redirect(...)`。订阅返回的 IDisposable 可注销守卫。
- 在 UI 线程发起导航。异步工厂应使用上下文的 CancellationToken。新导航会取消尚未提交的旧导航。通过 `NavigationResult.Status` 检查失败原因，异常可通过 `Error` 观察。
- `KeepAlive()` 默认按记录缓存。按不同用户保留状态使用 `CacheMode.ByPath`。查询和锚点也参与区分时使用 `ByFullPath`。默认最多缓存 20 个离屏页面层，使用 `await router.Cache.Clear()` 清理。
- `await router.History.SaveAsync(stream)` 写入完整地址和游标，包含查询参数，请避免保存敏感信息。State 不会写入。用 `MemoryHistory.LoadAsync(stream)` 读取后传给 RouterOptions.History，再调用 ReplaceAsync 恢复当前项并重新经过守卫。

## 如何选择缓存键

| 配置 | 同层复用键 | 离开该记录后 |
| --- | --- | --- |
| 不写 KeepAlive | 空字符串 | 没有 Meta.KeepAlive 时不保留 |
| KeepAlive() | 空字符串 | 同一记录共用一份页面 |
| ByPath | 当前层的 MatchedPaths 值 | 按用户、项目等实际路径隔离 |
| ByFullPath | 整个目标的 FullPath | 子路径、查询、片段都会影响父页 |
| 自定义函数 | 由函数决定 | 适用于只区分少数业务字段 |

```csharp
routes.Map("/orders/:id").Controller<OrderViewModel>().Component<OrderView>()
    .KeepAlive(to => to.Params["id"] + ":" + to.GetQuery("mode", "read"));
```

这个例子假设 id 是不含冒号的编号。`/orders/7?mode=edit&page=1` 和 `/orders/7?mode=edit&page=2` 共享编辑状态，但切换 mode 会选择另一页。键函数在导航和预加载期间都可能调用，使用目标快照计算稳定结果，避免副作用。不要把随机数或时间戳当作键。

## 淘汰与数据保存

`router.Cache.Count` 只统计离屏页面层。`Contains("/user/42")` 按当前层实际路径检查，正在显示的页面通常不在里面。`await router.Cache.Remove("/user/42")` 会淘汰该路径下不同查询对应的离屏条目。它不会自动匹配所有更深的子路径。

容量由 `new RouterOptions { CacheCapacity = 8, Routes = routes.Build() }` 或 `services.AddAvaloniaRouter(configure, cacheCapacity: 8)` 设置。容量为 0 时新存入的条目立刻被淘汰，预加载的构造开销依然存在。需要跨应用重启恢复的草稿必须另行持久化。

## 异步加载、错误视图和重试

```csharp
routes.Map("/report/:id")
    .Controller<ReportViewModel>()
    .ComponentModule<ReportModule>()
    .Pending(_ => new LoadingView())
    .ErrorView(error => new LoadFailedView { DataContext = error })
    .RetryLoad(2, TimeSpan.FromMilliseconds(250), ex => ex is IOException)
    .BeforePageEnter(async ctx =>
    {
        var vm = ctx.Controller<ReportViewModel>()!;
        await vm.CheckAccessAsync(ctx.To.GetParam<int>("id"), ctx.CancellationToken);
        return NavigationGuard.Allow();
    });
```

这里的 LoadingView、LoadFailedView 和 ReportView 是普通 AXAML 页面。ReportModule 实现 `IRouteViewModule`，提供 `public static async Task<Control> LoadAsync(RouteFactoryContext context)`，等待资源就绪后返回 ReportView。也可以直接使用 ComponentAsync。模块的类型在编译时确定，Native AOT 下只延后资源读取和对象创建，不支持任意动态加载托管程序集。

异步装配未同步完成时，根默认 RouterView 展示 Pending。页面层构造失败先释放这一轮已创建的控件和作用域，匹配 shouldRetry 时再等待间隔重新构造，示例最多尝试三次。取消和业务守卫拒绝不会自动重试。预加载复用相同的加载重试策略，不主动显示反馈控件。临时展示控件由提供它的业务代码管理，建议保持轻量。

达到上限仍失败时返回 Error，原页面和历史没有提交变化。错误页从 RouteLoadError 读取异常，按钮命令可以 `await error.RetryAsync()` 重新走守卫。下次导航自动清除反馈。路由器通过 NavigationFeedback 单独发布临时内容，GetView 仍返回已提交的控件。

## 按路由表预热和显示加载条

```csharp
var routes = new RouteBuilder();
routes.Map("/user/:id").Name("User").Component<UserView>();
await using var router = await Router.CreateAsync(new RouterOptions
{
    Routes = routes.Build(),
    WarmupTarget = record => record.Name == "User"
        ? new RouteLocation { Path = "/user/42" } : null
});
```

无参 PreloadAsync 先处理显式 Preload，再对 GetRoutes 返回的每条记录调用 WarmupTarget。返回 null 表示跳过，返回的具体地址必须命中该记录。预热不改变历史和当前页。同步创建的路由器要主动调用无参 PreloadAsync，容器窗口可在 CreateRouterScopeAsync 中传 preload: true。地址涉及权限时，注意预热不执行守卫。

```xml
<Grid xmlns:r="using:AvaloniaRouter">
    <r:RouterView />
    <r:RouterProgress Height="3" VerticalAlignment="Top" Delay="0:0:0.15" />
</Grid>
```

RouterProgress 继承 ProgressBar，观察同区域的 IsNavigating。默认等待 150 毫秒再显示，快速导航不会闪烁。离开控件树、路由器切换或导航结束时停止定时器。IRouteNavigator.NavigationFeedback 可以独立读取加载或错误控件，避免把同一个控件再次挂到第二个容器上。

Pending、ErrorView 和 RetryLoad 分别只能设置一次，重复设置立即抛出 InvalidOperationException，包括第一次设置 RetryLoad(0) 的情况。BeforePageEnter 可追加，任一守卫拒绝或重定向会中断后面的回调。

<!-- repository-links -->

---

**对照源码**　[PageLoading.cs](../AvaloniaRouter/Navigation/PageLoading.cs) · [Preloading.cs](../AvaloniaRouter/Navigation/Preloading.cs)

[← 路由与链接状态](hooks.md)　[文档目录](../README.md)　[动态路由与重定向 →](dynamic.md)
