# 依赖注入

安装 `AvaloniaRouter.DependencyInjection` 即可自动获得核心路由包和生成器。应用若要自行调用 BuildServiceProvider，请同时引用与目标框架匹配的 `Microsoft.Extensions.DependencyInjection`。Demo 在 `DemoServices.cs` 中启用了严格模式。窗口、主 VM 和路由器共享一个作用域。每次加载未缓存的路由时，容器提供新的页面和控制器。

```csharp
using AvaloniaRouter;
using Microsoft.Extensions.DependencyInjection;

var services = new ServiceCollection();
services.AddTransient<HomeView>();
services.AddTransient<HomeViewModel>();
services.AddTransient<WorkspaceShortcutViewModel>();
services.AddTransient<UserShortcutViewModel>();
services.AddTransient<UserView>();
services.AddTransient<UserViewModel>();
services.AddAvaloniaRouter(routes =>
{
    routes.Map("/home").Controller<HomeViewModel>().Component<HomeView>()
        .AssignChildController<WorkspaceShortcutViewModel>((home, projects) => home.Projects = projects)
        .AssignChildController<UserShortcutViewModel>((home, users) => home.Users = users);
    routes.Map("/user/:id").Controller<UserViewModel>().Component<UserView>().Name("User");
}, requireRegistration: true);

await using var provider = services.BuildServiceProvider(validateScopes: true);
await using var scope = provider.CreateAsyncScope();
var router = scope.ServiceProvider.GetRequiredService<IRouter>();
router.Install(window);
await router.Replace("/home");
// 在此作用域内运行窗口，关闭后再释放作用域。
```

- `requireRegistration: true` 对按类型声明的页面、命名出口、主控制器、子控制器使用当前作用域的 `GetRequiredService`。源生成路由和预加载也遵循同一规则。漏注册时导航返回 `NavigationStatus.Error`，异常见 `result.Error`，预加载则直接抛出异常。
- 省略该参数时兼容原有行为。先从容器获取，未注册时再由 `ActivatorUtilities` 注入构造参数并创建，回退创建的对象由路由器释放。显式传入的实例和委托仍按各自约定使用。
- 容器解析的对象由容器管理。需要为不同路径隔离状态时用 `AddTransient`。容器跟踪的可释放瞬态对象在作用域结束时释放，清理路由缓存不会提前释放这些对象。
- 其他容器可实现 `IRouteComponentFactory`，通过 `RouterOptions.ComponentFactory` 传入，或在 `AddAvaloniaRouter` 前注册自定义的 `IRouteComponentFactory`。普通注册使用 `Create(type)`，按键注册使用 `CreateKeyed(type, key)`。返回 `new RouteInstance(instance, OwnedByRouter: false)` 表示释放责任归容器。

## 按服务键解析 VM 和 View

同一类型在容器里有多份注册时，分别给控制器和页面指定 `key`。也可以只给其中一个指定键，另一个沿用普通注册。下面是独立的 .NET 8 及以上版本 Keyed Services 示例。合并到已有项目时，将服务注册放在构建容器之前，路由定义放进同一个 AddAvaloniaRouter 回调。

```csharp
services.AddKeyedTransient<LoginHistoryViewModel>("login-history");
services.AddKeyedTransient<ActivityHistoryView>("login-list");
services.AddAvaloniaRouter(routes =>
{
    routes.Map("/users/:id/logins")
        .Controller<LoginHistoryViewModel>(key: "login-history")
        .KeyedComponent<ActivityHistoryView>("login-list");
}, requireRegistration: true);
```

链式 API 接收 `object` 类型的键，字符串、整数和枚举都可以使用。键的类型和值要与容器注册一致。指定键后，默认适配器调用当前作用域的 `GetRequiredKeyedService`。即使省略 `requireRegistration`，找不到键也会返回导航错误，防止加载错误的页面。

- `.Component<ToolView>("side")` 指定出口名。要同时指定服务键，写成 `.KeyedComponent<ToolView>("tools", outlet: "side")`。旧的双参 Component 和 View 重载已删除。通过服务键解析统一使用 KeyedComponent。
- 子控制器可以单独指定键，例如 `.AssignChildController<UserShortcutViewModel>((vm, users) => vm.Users = users, key: "users")`。每个子控制器和命名出口都独立解析。
- Demo 首页的 `summary` 出口使用两个不同的服务键。登录记录页在 VM 的路由特性里指定字符串键，由源码生成器生成同样的调用。

```csharp
[Route("logins", Name = "LoginHistory", Parent = typeof(UserActivityViewModel),
    View = typeof(ActivityHistoryView), ControllerKey = "login-history", ComponentKey = "login-list")]
public partial class LoginHistoryViewModel : ActivityHistoryViewModel
{
    public override string EmptyMessage => $"用户 {UserId} 暂无登录记录。";
}
```

## 两个窗口怎样隔离

根容器可以共享配置、无状态仓储和其他应用级服务。每个窗口创建一个独立的异步作用域，从这个作用域同时取得主窗口和路由器。不要在每次导航时新建窗口作用域。下例假设根容器已注册 MainWindow 和路由所需服务，Home 路由可访问。

```csharp
using Avalonia.Controls;
using Microsoft.Extensions.DependencyInjection;

// 在 UI 线程调用，owner 是已经显示的父窗口。
static async Task OpenDocumentAsync(IServiceProvider root, Window owner)
{
    await using var scope = root.CreateAsyncScope();
    var services = scope.ServiceProvider;
    var window = services.GetRequiredService<MainWindow>();
    var router = services.GetRequiredService<IRouter>();
    router.Install(window);
    var first = await router.Replace("/home");
    if (!first.Succeeded)
        throw new InvalidOperationException($"首屏导航失败 {first.Status}", first.Error);

    await window.ShowDialog(owner);
}
```

此处用模态窗口让作用域自然跨越整个显示周期。非模态 `Show()` 立即返回，不能照搬方法末尾自动释放的写法。参考 `AvaloniaRouter.Demo/App.axaml.cs` 在 Closed 时释放窗口作用域。多个窗口共享根容器时，只在应用结束时释放根容器。若 MainWindow 已在自己的构造函数中 Install 或在 Opened 内导航，保留一个启动入口。

| 容器生命周期 | 同一窗口两次请求 | 典型用途 |
| --- | --- | --- |
| Transient | 通常每次创建新的对象 | 可缓存的控件、按路径隔离的编辑模型 |
| Scoped | 同一作用域、同一服务注册会复用 | 路由器、历史、窗口级状态 |
| Singleton | 多个窗口都可能取到同一对象 | 与 UI 无关的共享服务 |

`KeepAlive(ByPath)` 可以分开两条缓存记录，但无法让容器的 Scoped 控件变成两个实例。若同一窗口需要同时保留多份草稿，首先检查 View 和 VM 是否都能返回不同实例。DI 跟踪的可释放瞬态对象可能一直保留到窗口关闭，需在离开回调中暂停定时器等活动。

## 接入自己的容器

实现 `IRouteComponentFactory.Create(Type)` 和按需实现的 `CreateKeyed(Type, object)`。两者都返回 `RouteInstance`。完整适配例子、裁剪标注与释放顺序见源码解析第 06 章。

## 让消费方只依赖需要的接口

在默认作用域中，页面可注入 `IRouteNavigator` 并调用 `await navigator.Push("/home")`，插件可注入 `IRouteTable` 并等待 `table.RemoveRouteAsync("Reports")`，登录模块可注入 `IRouteGuards` 注册 BeforeEach。它们都解析到同一个窗口路由器。窗口宿主需要安装控件、预加载或管理历史时继续使用 IRouter。生命周期由容器作用域负责。

## 配置完整选项与启动校验

```csharp
services.AddAvaloniaRouter(routes =>
{
    routes.Map("/editor/:id").Controller<EditorViewModel>().Component<EditorView>()
        .KeepAlive(CacheMode.ByPath);
}, options =>
{
    options.Strict = true;
    options.Sensitive = true;
    options.ParseQuery = RouteQueryCodec.Parse;
    options.StringifyQuery = RouteQueryCodec.Stringify;
    options.History = new MemoryHistory();
    options.CacheCapacity = 6;
}, policy: RouteServicePolicy.RequireRegistration, createPageScope: true);
```

示例中的模型和控件应先注册。完整选项回调每个窗口作用域执行一次，可覆盖 History、Binding 和查询编解码器。默认使用严格解析。需要按路由表预热时使用 `await provider.CreateRouterScopeAsync(preload: true)`。仅当需要旧式普通服务回退时显式使用 `RouteServicePolicy.ActivateUnregistered`，运行时会通过 Trace 提示回退。按键请求始终严格匹配，避免退回另一个键或默认服务。旧版只传构建器的重载维持兼容模式。

`CreateRouterScopeAsync` 在创建窗口之前立即解析 IRouter，校验路由名、模板、缓存容量和选项。失败会释放新作用域。底层容器的 ValidateOnBuild 不会执行所有工厂，路由页面也不会因此提前创建。若要检查具体 View 和 VM 的服务注册，请预加载对应真实地址。

## 每层页面一个作用域

开启 createPageScope 后，首次加载时创建 AsyncServiceScope。默认页面、命名出口、主模型和子模型共享这一层的依赖。不同层、不同缓存键分别创建作用域。预加载成功后交给缓存保管，第一次导航时带着同一批服务进入活动链。路由拒绝、构造失败、过期或淘汰都会释放该作用域。普通未缓存页在成功离开后释放。未开启时，容器创建的可释放 transient 仍可能保留至窗口关闭。

Microsoft DI 的新作用域不继承窗口的 scoped 对象。页面中注入的 IRouter 为指向所属窗口的借用对象，History、Cache、导航和事件都转向同一个路由器。它与窗口实例的引用不相等，页面作用域结束时仅解除自身监听。其他 scoped 依赖按页面重新解析，依赖窗口主模型的页面需自行明确共享方式。开启页面作用域时，自定义组件工厂应注册在容器中，由子作用域解析。

## 在同一窗口运行两个独立区域

```csharp
services.AddKeyedAvaloniaRouter("main", b => b.Map("/home").Component<HomeView>());
services.AddKeyedAvaloniaRouter("side", b => b.Map("/notes").Component<NotesView>());
await using var provider = services.BuildServiceProvider(validateScopes: true);
await using var scope = await provider.CreateRouterScopeAsync("main");
var main = scope.Router;
var side = scope.Services.GetRequiredKeyedService<IRouter>("side");
using var mainSession = main.InstallDesktop(mainRegion);
using var sideSession = side.InstallDesktop(sideRegion);
await main.Replace("/home");
await side.Replace("/notes");
// 保持 scope 和两份 session 存活，直至窗口关闭。
```

假设已注册 HomeView 和 NotesView，mainRegion、sideRegion 是各自包含 RouterView 的控件。两份导航历史、缓存、守卫和路由表互相独立。构造注入按键使用 `[FromKeyedServices("side")] IRouter router`。路由器键选择哪一套导航状态，KeyedComponent 的键选择哪个页面服务，两者互不替代。

## 页面里取得窗口历史

开启 createPageScope 后，页面作用域会先写入 PageOwner，再解析组件工厂。窗口已创建路由器时，页面注入的历史和导航接口都指向该窗口的历史。可释放的历史通过不持有释放权的包装对象转发，避免页面退出时连带关闭窗口历史。自定义历史应先于路由器注册，同一键只注册一个历史实现。直接在 options.History 中传入的对象由提供者负责其生命周期。

```csharp
public sealed class ToolsModel(
    [FromKeyedServices("tools")] IRouteNavigator navigator,
    [FromKeyedServices("tools")] IRouterHistory history)
{
    public int CurrentIndex => history.Index;
    public Task<NavigationResult> BackAsync() => navigator.BackAsync();
}
```

示例对应 AddKeyedAvaloniaRouter("tools", …, createPageScope: true)。在页面中尝试解析另一个已注册路由器的键会被拒绝。需要协调多个区域时，先在窗口作用域解析两个路由器，再将协调逻辑交给窗口服务。

<!-- repository-links -->

---

**对照源码**　[RouterServiceExtensions.cs](../AvaloniaRouter.DependencyInjection/RouterServiceExtensions.cs) · [DemoServices.cs](../AvaloniaRouter.Demo/DemoServices.cs) · [App.axaml.cs](../AvaloniaRouter.Demo/App.axaml.cs)

[← 特性与源码生成](attributes.md)　[文档目录](../README.md)　[导航与历史 →](navigation.md)
