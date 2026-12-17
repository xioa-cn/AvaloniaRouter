# 注册页面与控制器

`Map(path)` 只定义路径。`Controller` 选择主视图模型，`Component` 选择页面控件。没有独立主模型的页面可省略 Controller，沿用父级 DataContext。原有的泛型 Map 调用需改成下面的链式写法。

| 来源 | 主模型 | 页面 |
| --- | --- | --- |
| 类型或容器解析 | `.Controller<EditorViewModel>()` | `.Component<EditorView>()` |
| 按服务键解析 | `.Controller<EditorViewModel>(key: "edit")` | `.KeyedComponent<EditorView>("form")` |
| 已有实例 | `.Controller(editorModel)` | `.Component(editorView)` |
| 无参工厂 | `.Controller(() => new EditorViewModel())` | `.Component(() => new EditorView())` |
| 上下文工厂 | `.Controller(ctx => CreateModel(ctx.Route))` | `.Component(ctx => CreateView(ctx.Route))` |
| 异步工厂 | `.ControllerAsync(ctx => LoadModelAsync(ctx))` | `.ComponentAsync(ctx => LoadViewAsync(ctx))` |

传入的实例由调用方释放。按类型注册时使用路由器的组件工厂，接入 DI 后已注册的对象由服务作用域释放。委托应返回新实例，路由器在页面离开或缓存淘汰后释放它们。需要不同参数各自保留页面状态时，请使用类型或工厂创建独立实例。

Demo 的 `HomeViewModel` 需要注入 `IRouter`。未接入容器时可以用 `.Controller(ctx => new HomeViewModel(ctx.Router))` 指定工厂。

## 不同路由共用一种页面

每次显示一个主模型。下面两条路由都使用 ActivityHistoryView，分别绑定登录和操作记录模型。使用编译绑定时可以让两个模型实现相同的接口或继承公共基类，作为视图的 x:DataType。

```csharp
routes.Map("/users/:id/logins").Controller<LoginHistoryViewModel>().Component<ActivityHistoryView>();
routes.Map("/users/:id/changes").Controller<ChangeHistoryViewModel>().Component<ActivityHistoryView>();
```

## 一个页面同时使用多个模型

首页的 DataContext 只有 HomeViewModel。通过 `AssignChildController` 指定路由器还要创建哪些子模型，以及把它们交给主模型的哪个属性。

```csharp
routes.Map("/home").Controller<HomeViewModel>().Component<HomeView>()
    .AssignChildController<WorkspaceShortcutViewModel>((home, projects) => home.Projects = projects)
    .AssignChildController<UserShortcutViewModel>((home, users) => home.Users = users);
```

访问 `/home?user=1002&project=101` 后，`home.Users.UserId` 是 1002，`home.Projects.ProjectId` 是 101。首页用 `{Binding Users.OpenUserCommand}` 获取用户区按钮的命令。参与注册的子模型也能接收路由参数、执行导航守卫并跟随主页面缓存。普通业务对象若由主模型自行管理，无需调用 AssignChildController。

## 选择实例、委托还是容器

判断依据是“创建时需要什么”和“离开后谁仍然持有对象”。下面的代码给三种不同的路径分别选择控制器来源。片段位于 `Router.Create(routes => { ... })` 中，假设 EditorViewModel 有接收 int 的构造函数，EditorView 是普通 UserControl。

```csharp
var draft = new EditorViewModel(0);
routes.Map("/draft").Controller(draft).Component<EditorView>();

routes.Map(@"/edit/:id(\d+)")
    .Controller(ctx => new EditorViewModel(ctx.Route.GetParam<int>("id")))
    .Component<EditorView>()
    .KeepAlive(CacheMode.ByPath);

routes.Map("/blank")
    .Controller(() => new EditorViewModel(0))
    .Component(() => new EditorView());
```

- `draft` 在注册之前就存在。每次离开再回来仍是同一个模型，路由器不会替调用方释放它。外部实例的构造函数不能依赖无参的 `UseRoute()`。
- `/edit/1` 的工厂只在这一层需要创建时执行。按路径分开缓存，避免访问 2 时沿用构造参数 1。若省略缓存策略并在同一记录内切换参数，请用绑定属性或更新回调重新装载数据。
- `/blank` 的工厂要返回新实例。委托如果直接返回容器的可释放服务，路由器会把它当作自己拥有的对象。容器对象请走类型或按键注册。
- 控件实例只能有一个可视父级。两条路由可以使用相同的控件类型，不要同时持有同一控件实例。

## 注册时可以访问哪些数据

| RouteFactoryContext 成员 | 在创建期间的含义 |
| --- | --- |
| Router | 发起本次加载的实例，CurrentRoute 仍指向上次提交 |
| Route | 本次最终目标，嵌套页面也能读取整条链的参数 |
| ComponentFactory | 当前配置的对象解析器，返回实例及释放责任 |
| CancellationToken | 创建被取消时观察它，异步 I/O 应传递该令牌 |

需要异步查询可使用 `ControllerAsync`。下例假设仓储方法返回用于创建模型的数据。将控件创建留在 UI 线程，避免在 `Task.Run` 中构建 Avalonia 控件。

```csharp
routes.Map(@"/edit/:id(\d+)")
    .ControllerAsync(async ctx =>
    {
        var id = ctx.Route.GetParam<int>("id");
        var item = await repository.ReadAsync(id, ctx.CancellationToken);
        ctx.CancellationToken.ThrowIfCancellationRequested();
        return new EditorViewModel(item);
    })
    .Component<EditorView>()
    .KeepAlive(CacheMode.ByPath);
```

## 子控制器、子路由和第二个出口如何选择

- 如果两个区域总是随同一个页面出现，只需要各自的参数、命令或守卫，使用 `AssignChildController`。它调用你提供的赋值委托，子对象没有自己的地址。
- 若地址需要从 `/project/7` 变成 `/project/7/tasks`，而外框保留，使用 `Children` 和内层 RouterView。子页有自己的路由记录。
- 若同一地址同时驱动主区和工具栏，两个区域各有 DataContext，使用 `Outlet`。它们共享这层路由记录的进入、离开和缓存时机。

<!-- repository-links -->

---

**对照源码**　[ControllerBuilder.cs](../AvaloniaRouter/Builder/ControllerBuilder.cs) · [ComponentBuilder.cs](../AvaloniaRouter/Builder/ComponentBuilder.cs) · [RouteBuilder.cs](../AvaloniaRouter/Builder/RouteBuilder.cs)

[← 快速开始](start.md)　[文档目录](../README.md)　[特性与源码生成 →](attributes.md)
