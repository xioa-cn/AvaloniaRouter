# 导航守卫

```csharp
// 在首次导航之前注册，作用范围是当前路由器。
router.BeforeEach((to, from) => to.GetMeta<bool>("RequiresAuth") && !allowAdmin
    ? NavigationGuard.Cancel() : NavigationGuard.Allow());
router.BeforeResolve((to, from) => NavigationGuard.Allow());
router.AfterEach((to, from, failure) =>
    Console.WriteLine(failure?.Status.ToString() ?? to.FullPath));

```

页面守卫直接在 ViewModel 上实现接口。路由器自动识别当前页面、主 VM 和子 VM 实现的守卫，无需在构造函数里注册，也无需手动注销。只关心离开或更新时，可以单独实现其中一个接口。

```csharp
public class UserViewModel : ViewModelBase, IBeforeRouteLeave, IBeforeRouteUpdate
{
    public bool BlockLeave { get; set; }
    public bool BlockUpdate { get; set; }

    public Task<NavigationGuardResult> BeforeRouteLeaveAsync(RouteContext to, RouteContext from) =>
        Task.FromResult(BlockLeave ? NavigationGuard.Cancel() : NavigationGuard.Allow());

    public Task<NavigationGuardResult> BeforeRouteUpdateAsync(RouteContext to, RouteContext from) =>
        Task.FromResult(BlockUpdate ? NavigationGuard.Cancel() : NavigationGuard.Allow());
}
```

1. 离开页面先执行 `BeforeRouteLeaveAsync`，从子页到父页。
2. 全局前置守卫 `BeforeEach` 通过后，复用的页面执行 `BeforeRouteUpdateAsync`，可通过 `to` 检查待写入的参数。
3. 执行路由的 `BeforeEnter`，加载新页面并检查页面进入守卫。全局解析守卫 `BeforeResolve` 在写入参数和提交历史前执行。
4. 全局后置钩子 `AfterEach` 接收目标、来源和失败结果。成功时第三个参数为 null，取消时可读取 `failure.Status`。

Demo 的用户详情页按路径缓存。切换用户会检查离开守卫，同一用户切换活动记录或查询参数会检查更新守卫。预加载和离屏缓存中的非活动页面不会拦截导航。需要动态注销守卫时，仍可使用 `RouterHooks.OnBeforeRouteLeave` 或 `RouterHooks.OnBeforeRouteUpdate` 并释放返回的订阅。同一项检查只需选用一种写法。

## 被新导航取代时关闭确认框

`BeforeEach`、`BeforeResolve`、`BeforeEnter` 及局部离开和更新钩子都支持三参异步委托。`IBeforeRouteEnter`、`IBeforeRouteLeave` 和 `IBeforeRouteUpdate` 可任选双参或三参实现。管线调用三参方法，旧实现由接口的默认方法转发。业务有等待操作时优先实现三参版本。

```csharp
public sealed class EditorViewModel(Func<CancellationToken, Task<bool>> confirm)
    : IBeforeRouteLeave
{
    public bool Dirty { get; set; }

    public async Task<NavigationGuardResult> BeforeRouteLeaveAsync(
        RouteContext to, RouteContext from, CancellationToken token)
    {
        if (!Dirty) return NavigationGuard.Allow();
        var confirmed = await confirm(token);
        token.ThrowIfCancellationRequested();
        return confirmed ? NavigationGuard.Allow() : NavigationGuard.Cancel();
    }
}
```

这里由应用提供 confirm。若使用 Avalonia 的 ShowDialog，可给每轮请求创建独立的对话框，在 UI 线程运行以下方法。按钮调用 `dialog.Close(true)` 表示确认。

```csharp
static async Task<bool> ConfirmAsync(Window owner, Window dialog, CancellationToken token)
{
    token.ThrowIfCancellationRequested();
    var answer = dialog.ShowDialog<bool>(owner);
    using var registration = token.Register(() =>
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (!answer.IsCompleted) dialog.Close(false);
        }));
    var accepted = await answer;
    token.ThrowIfCancellationRequested();
    return accepted;
}
```

用户点击拒绝时守卫返回 Cancel。后发导航、路由表变更、外部取消和关闭窗口都会触发令牌。旧请求退出等待后，框架仍观察迟到的异常。忽略令牌的弹窗或网络请求不会自动停止，应将令牌传到真正执行工作的代码。

## 保护一组页面

在 `routes.Map("/account")` 上写 `.Meta("RequiresAuth", true)`，使用全局前置守卫读取最终的合并元信息。父级能保留布局，子级也可以通过同名键明确覆盖。若安全要求为“任一祖先需要登录就应检查”，直接遍历 `to.Matched` 判断每条记录，避免被子级覆盖。

```csharp
using var auth = router.BeforeEach((to, from) =>
{
    if (to.Path == "/login" || !to.GetMeta<bool>("RequiresAuth") || signedIn)
        return NavigationGuard.Allow();

    return NavigationGuard.Redirect(new RouteLocation
    {
        Path = "/login",
        Query = { ["next"] = to.FullPath }
    });
});
```

这里假设 `signedIn` 是应用维护的布尔登录态，且已注册登录页。在窗口有效期内保留 auth。若这段写在初始化方法里，请把句柄存为字段，在窗口关闭时释放。登录成功后只接受符合业务规则的应用内地址，并用 Replace 离开登录页。界面守卫不能代替数据访问层的权限检查。

## 记录级检查和页面级检查

```csharp
routes.Map("/report/:id")
    .BeforeEnter((to, from) => to.GetParam<int>("id") > 0
        ? NavigationGuard.Allow() : NavigationGuard.Cancel())
    .Controller<ReportViewModel>()
    .Component<ReportView>();
```

`BeforeEnter` 只检查新进入的记录层。上述配置从 `/report/1` 切到 `/report/0` 时，如果该层被复用，这条检查不会再次执行。若每次都需要验证，请将条件放在 BeforeEach 或同时实现复用守卫。`IBeforeRouteEnter` 可使用已构造对象的依赖，但路径属性尚未写入，仍然要从 to 读取。

## 生命周期中何时加载业务数据

- `OnRouteEnter(to)` 在这个页面进入新链后触发，重新进入普通缓存页也会执行。`OnRouteUpdate(to)` 适合已复用的对象检查业务键变化。
- `OnRouteLeave(from)` 收到旧快照。可缓存的离开页还会收到 `OnRouteDeactivated(from)`，再次激活时先 Enter 再 Activated。注意不要在两个回调里重复请求同一份数据。
- 这些回调返回 void，不能取消导航。需要等待结果的检查写成异步守卫。对于提交后启动的后台加载，业务层应处理异常、取消旧请求并检查结果是否仍属于当前用户。
- 离开页面与对象释放发生在不同阶段。暂停订阅可用 Leave 或 Deactivated，最终清理还要实现 IDisposable 或 IAsyncDisposable。

## 在提交前访问已创建的实例

```csharp
routes.Map("/edit/:id").Controller<EditorViewModel>().Component<EditorView>()
    .BeforePageEnter(ctx =>
    {
        var model = ctx.Controller<EditorViewModel>();
        var id = ctx.To.GetParam<int>("id");
        return Task.FromResult(model != null && id > 0
            ? NavigationGuard.Allow() : NavigationGuard.Cancel());
    });
```

BeforePageEnter 位于页面接口进入守卫之后、全局 BeforeResolve 之前。`ctx.Views` 提供实际控件，`ctx.Controller<T>("tools")` 可读取指定出口的控制器。参数仍未写入，请从 To 取本次目标值。新建、从缓存重新进入和首次领取预加载页都可以触发，原地复用请使用更新守卫。守卫中的业务副作用不会随参数绑定回滚。

## 直接调用接口时选择重载

IBeforeRouteLeave、IBeforeRouteUpdate 和 IBeforeRouteEnter 都由路由器调用三参版本，传入本次导航的 CancellationToken。三参默认实现会转发到旧的双参实现。若模型只实现了三参方法，直接调用双参接口方法会抛出 NotSupportedException。编写测试或手动调用时使用 `await guard.BeforeRouteLeaveAsync(to, from, CancellationToken.None)`。异步对话框也应在收到令牌取消时主动关闭。

<!-- repository-links -->

---

**对照源码**　[Contracts.cs](../AvaloniaRouter/Navigation/Contracts.cs) · [UserViewModel.cs](../AvaloniaRouter.Demo/ViewModels/UserViewModel.cs)

[← 嵌套路由](nesting.md)　[文档目录](../README.md)　[路由与链接状态 →](hooks.md)
