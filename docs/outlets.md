# 命名出口与 Props

下面用 Demo 已注册的服务配置首页。两个出口放在同一个父布局里，摘要可以单独拥有 ViewModel。

```csharp
routes.Map("/home").Controller<HomeViewModel>().Component<HomeView>()
    .AssignChildController<WorkspaceShortcutViewModel>((vm, child) => vm.Projects = child)
    .AssignChildController<UserShortcutViewModel>((vm, child) => vm.Users = child)
    .Outlet("summary", side => side.Controller<HomeSummaryViewModel>(key: "summary-model")
        .KeyedComponent<HomeSummaryView>("summary-card")
        .Props(vm => vm.Summary, route => $"用户 {route.GetQuery("user", 1001)}"));
```

`Outlet` 配置独立的 DataContext。页面和控制器均可使用容器、实例或工厂，也能配置子控制器。多个出口共享同一层的缓存与守卫。Props 的第一个表达式直接选择主控制器上公开可读写的属性，第二个函数从目标快照计算值。显式映射优先于同一属性上的参数特性，并在提交前计算、失败时回滚。映射不编译表达式，适用于 Native AOT。

```xml
<r:RouterView Outlet="summary">
    <r:RouterView.ContentTemplate>
        <DataTemplate x:DataType="r:RouteViewContext">
            <ContentControl Content="{Binding Component}"/>
        </DataTemplate>
    </r:RouterView.ContentTemplate>
</r:RouterView>
```

设置 ContentTemplate 后模板可使用 Component、Route、Record、Outlet、Depth。页面复用时 Route 会更新。未匹配出口时内容为空，用 C# 写模板工厂时应处理空上下文。默认出口不设置模板时仍直接显示控件。

## 同级出口的实际布局

```xml
<Grid ColumnDefinitions="*,280" xmlns="https://github.com/avaloniaui"
      xmlns:r="using:AvaloniaRouter">
    <r:RouterView/>
    <r:RouterView Grid.Column="1" Outlet="summary"/>
</Grid>
```

`router.GetView(0)` 返回主控件，`router.GetView(0, "summary")` 返回摘要。两者都处于深度 0。若把第二个出口放在 HomeView 内，它就会寻找下一层的 summary。`x:Name` 只用于在 AXAML 里引用控件，匹配命名出口使用 Outlet 属性。

## 只需要一个辅助控件

```csharp
routes.Map("/dashboard").Component<DashboardView>()
    .Component<ToolsView>("tools");
```

`.View<ToolsView>("tools")` 也可表达相同配置。此种注册不会自动把 DashboardView 的控制器复制给 ToolsView。需要独立模型时改用 Outlet。要共享一个模型，可以通过已有的父级数据上下文、显式绑定或作用域服务实现。

## Props 的读写约束

第一个表达式要直接选中主模型的公开属性，不支持 `vm => vm.User.Name`、字段、索引器或方法调用。一个属性不要重复配置。第二个委托在每次准备提交时根据 to 求值，包含复用和缓存命中的页面。把它写成纯函数，避免依赖同轮将要写入的另一个属性。

`Outlet` 的回调只配置这个出口的页面、模型、赋值和属性映射。Name、Children、Alias、重定向、BeforeEnter、预加载和缓存等路由级策略应当写在外层记录。默认出口直接使用 Component。

<!-- repository-links -->

---

**对照源码**　[RouteViewContext.cs](../AvaloniaRouter/Controls/RouteViewContext.cs) · [MainWindow.axaml](../AvaloniaRouter.Demo/Views/MainWindow.axaml)

[← 动态路由与重定向](dynamic.md)　[文档目录](../README.md)　[就绪与错误处理 →](ready.md)
