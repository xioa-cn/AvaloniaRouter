# 路由与链接状态

路由器创建页面或视图模型时，可以在字段初始化器、构造函数和异步页面工厂中获取这两个对象。把返回值保存在实例上，按钮命令或其他事件稍后直接使用。无参方法只在创建期间可用，调用范围之外会抛出明确的异常。

```csharp
using System.Threading.Tasks;
using AvaloniaRouter;
using static AvaloniaRouter.RouterHooks;

public sealed class DetailViewModel
{
    private readonly IRouter _router = UseRouter();
    public RouteRef Route { get; } = UseRoute();

    public int ReadId() => Route.GetParam<int>("id");
    public Task<NavigationResult> GoHomeAsync() => _router.PushAsync("/home");
}
```

- `UseRouter()` 获取负责创建当前页面的路由器。多个窗口并发加载时各自独立。
- `UseRoute()` 返回可绑定的路由引用，创建时可读取本次目标。成功导航后，`Route.Path`、`Route.Name`、`Route.Params` 和 `Route.Query` 随当前路由更新。需要保存某一次的只读快照时读取 `Route.Current`。
- `[RouteParam]` 和 `[RouteQuery]` 对应的 VM 属性在守卫通过后、提交前赋值。守卫中可直接查看目标参数 `to.GetParam<int>("id")`。
- 在已挂载的 Avalonia 控件中调用 `this.UseRouter()` 和 `this.UseRoute()`，从逻辑树继承的 `Router.Instance` 获取当前窗口的路由。手动构造的根 VM 或从 DI 获得路由器的代码可以用 `router.UseRoute()`。

参见 `AvaloniaRouter.Demo/ViewModels/UserViewModel.cs` 和 `Views/UserView.axaml`。从「用户 1001」打开活动记录，观察父页面中绑定的 `Route.Name` 随三级页面切换。

```csharp
using var link = router.UseLink("/users/100", replace: true);
await link.NavigateAsync();
```

将 `NavigateCommand` 绑定到按钮或菜单项，也可绑定 `Route`、`IsActive`、`IsExactActive`、`IsNavigating`。IsActive 和 IsExactActive 遵循 Vue Router 的规则，忽略查询和锚点。需要区分同页不同标签时绑定 `IsExactLocation` 或使用 `RouterLink:exact-location`。例如链接指向 `/p/1?tab=a`，当前为 `/p/1?tab=b` 时，前两项为 true，完整地址匹配为 false。独立链接由调用者释放。页面或 VM 构造时使用 `RouterHooks.UseLink(target)`，链接会随页面释放。Demo 首页底部使用独立的摘要出口和 UseLink，点击「查看多值查询」可以验证数组参数。

## 让菜单显示激活状态

在声明 `xmlns:r="using:AvaloniaRouter"` 的窗口中放入以下样式和菜单项。RouterLink 使用 Button 的样式键，因此可以复用按钮主题。

```xml
<Window.Styles>
    <Style Selector="Button.tab:active">
        <Setter Property="Background" Value="#E9E8FF"/>
    </Style>
    <Style Selector="Button.tab:exact-active">
        <Setter Property="FontWeight" Value="Bold"/>
    </Style>
    <Style Selector="Button.tab:navigating">
        <Setter Property="Opacity" Value="0.65"/>
    </Style>
</Window.Styles>
```

```xml
<r:RouterLink Classes="tab" To="/user/1001" Content="用户 1001"
              ActiveClass="selected" ExactActiveClass="current"/>
```

当前在 `/user/1001/activity/logins` 时，父链接是 active，登录记录链接是 exact-active。改成 1002 后，指向 1001 的链接不再激活。只改查询串时两个指向同一记录、同一组路径参数的链接可能同时精确激活。要区分筛选条件，请在 VM 中另行比较 `Route.GetQuery<string>("tab")`。

## 选择合适的引用

- 需要保存发起操作时的地址，先读取 `var origin = Route.Current;`。随后 await 期间即使当前地址变化，也可以用 origin 比较旧值。
- 需要在父页显示当前子页标题，绑定 `Route.Meta.Title`。在窗口 VM 中可从注入的 IRouter 取 `router.UseRoute()`。
- 需要从命令发起导航，使用构造期间保存的 IRouter。不要在点击事件里临时调用无参 UseRouter。
- `router.UseLink(target)` 创建的独立链接要在宿主释放时 Dispose。`RouterHooks.UseLink(target)` 在创建阶段自动跟随本层页面。缓存期间页面仍存在，链接也可能继续收到通知。

<!-- repository-links -->

---

**对照源码**　[RouterHooks.cs](../AvaloniaRouter/Core/RouterHooks.cs) · [RouterLink.cs](../AvaloniaRouter/Controls/RouterLink.cs)

[← 导航守卫](guards.md)　[文档目录](../README.md)　[加载与缓存 →](loading.md)
