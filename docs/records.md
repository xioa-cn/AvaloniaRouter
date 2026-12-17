# 02　从 Map 到路由表

入口在 `Builder/RouteBuilder.cs`、`ControllerBuilder.cs` 和 `ComponentBuilder.cs`。先研究一条普通注册，留意每次链式调用返回的类型与写入的位置。

```csharp
var builder = new RouteBuilder();
var route = builder.Map("/home");
var model = route.Controller<HomeViewModel>();
model.Component<HomeView>()
    .AssignChildController<UserShortcutViewModel>((vm, child) => vm.Users = child)
    .AssignChildController<WorkspaceShortcutViewModel>((vm, child) => vm.Projects = child)
    .Name("Home");
var records = builder.Build();
```

这段代码只构建配置。HomeViewModel 有构造依赖，实际加载时还需要 Demo 的服务工厂，或使用接收 ctx 的控制器委托。

## Map 为什么不需要泛型

`Map(path)` 构造 RouteRecord，交给 Add 放进 Records，返回包住同一个记录的 RouteRecordBuilder。此时可以只定义重定向、一个无组件分组，也可以直接声明控件。主模型类型暂时未知。

`Controller<TModel>` 通过 SetController 把 ViewModel、ControllerKey 和 ControllerFactory 写入记录，然后返回 `ModelRouteBuilder<TModel>`。传入实例或委托时仍保留 TModel，后面的参数特性扫描依赖这个类型。再次设置主模型会抛 InvalidOperationException。

两类构建器都继承 `RouteBuilderBase<TSelf>`。共享方法通过 Self 返回当前具体类型，所以调用 Component、Name、Title 等方法之后依然能写强类型的 AssignChildController 或 Props。前面的调用没有重复复制整条记录。

## 一条记录具体存了什么

| 配置 | 存储位置 | 加载时发生什么 |
| --- | --- | --- |
| Component<T>() | Component、ComponentKey | 交给组件工厂解析 |
| Component<T>("tools") | Components["tools"] | 同一层再创建一个控件 |
| Component(instance) 或委托 | ViewFactories[出口名] | 返回带所有权的 RouteInstance |
| Controller<T>() | ViewModel、ControllerKey | 解析主模型并检查公开属性 |
| Controller(instance) 或委托 | ViewModel、ControllerFactory | 委托覆盖普通类型解析 |
| AssignChildController | ChildModels | 解析子模型，执行强类型赋值 |
| Outlet("summary", ...) | Outlets["summary"] | 独立装配控件和主模型 |
| Children(...) | Children 列表 | 创建下一级匹配记录 |
| Props(...) | Props 列表 | 提交前计算新属性值 |

`Outlet` 内部临时建立另一个 RouteRecord，借用相同的构建 API。这条记录由当前 RoutePage 内部处理，不会作为一段新 URL 出现在 Matched 里。Children 在新的 RouteBuilder 中收集记录，RouteMatcher.Add 才实际拼接父子模板。

## 声明式写法如何对应

```csharp
var record = new RouteRecord
{
    Path = @"/user/:id(\d+)",
    Name = "User",
    Component = typeof(UserView),
    ViewModel = typeof(UserViewModel),
    CacheMode = CacheMode.ByPath,
    Meta = { ["Title"] = "用户详情", ["KeepAlive"] = true },
    Components = { ["tools"] = new RouteComponent(typeof(ToolsView), "tools-view") }
};
var options = new RouterOptions { Routes = [record] };
```

假设 ToolsView 按键注册，创建路由器时还要给 options 配置支持该键的 ComponentFactory。手写记录可以描述类型和属性；涉及强类型子模型赋值、Props、独立出口时优先用构建器。`.KeepAlive(mode)` 同时设置记录模式和 Meta.KeepAlive，手写记录要留意这两个字段的含义。

## 构造时的防线

1. `EnsureAvailable` 拒绝空出口名和重复出口。`Outlet("default", ...)` 被拒绝，默认出口在外层直接声明。
2. `Build()` 复制顶层列表。静态创建和动态添加都递归构造 `RouteDefinition`，沿祖先链检查循环。每次创建都复制别名、Meta 字典、子树和命名出口。`RouteViews` 固定页面类型、控制器、各类工厂、子模型和 Props，检查重复出口、无默认视图的控制器及孤立服务键。`RoutePolicy` 固定加载方式、转场和守卫顺序，检查自定义缓存键、重定向冲突。
3. `RouteMatcher.Add` 负责整体约束，包括路由名唯一性和完整路径拼接。`Pattern` 校验动态段并创建带超时的正则。动态注册先验证候选表，失败时恢复原来的成员和顺序，RoutesVersion 保持不变。
4. 每一版匹配器生成一套 `RouteRecordSnapshot`。`GetRoutes()`、`RouteContext.Matched`、`RouteRef.Matched` 和 `RouteViewContext.Record` 对外只提供这些只读描述。子树在发布时固定，动态添加后旧快照仍保留当时的 Children。需要最新内容时重新调用 GetRoutes。内部复用比较的是 RouteDefinition 身份，同一条路由不会因为别处新增了菜单而重新创建页面。

## 复用配置创建两个窗口

```csharp
var options = new RouterOptions { Routes = builder.Build() };
await using var left = Router.Create(options);
await using var right = Router.Create(options);
var old = left.GetRoutes();
await left.RemoveRouteAsync("Home");
// old 仍包含 Home，右窗口的 Home 和历史也不受影响。
```

省略 `History` 时选项中的值为 null，每个路由器独立创建 MemoryHistory。显式赋值会使用传入的历史实例。元数据中的业务对象、服务键、动画、工厂闭包和调用方提供的页面实例保留引用。跨窗口需要可变对象时请使用每窗口作用域或工厂，避免把同一个控件放进两棵可视树。

可在 `RegistrationTests.cs` 中比较 `ExistingInstancesRemainCallerOwned` 和 `FactoriesBuildAndReleaseModelsAndViews`。两条链都能显示页面，决定释放责任的是它们登记的 RouteInstance。

<!-- repository-links -->

---

**对照源码**　[RouteDefinition.cs](../AvaloniaRouter/Core/RouteDefinition.cs) · [RouteRecordSnapshot.cs](../AvaloniaRouter/Core/RouteRecordSnapshot.cs) · [RouteBuilder.cs](../AvaloniaRouter/Builder/RouteBuilder.cs) · [ControllerBuilder.cs](../AvaloniaRouter/Builder/ControllerBuilder.cs) · [ComponentBuilder.cs](../AvaloniaRouter/Builder/ComponentBuilder.cs) · [Routes.cs](../AvaloniaRouter/Core/Routes.cs) · [RegistrationTests.cs](../AvaloniaRouter.Tests/RegistrationTests.cs)

[← 01　一次导航的全貌](architecture.md)　[文档目录](../README.md)　[03　模板编译与匹配排序 →](patterns.md)
