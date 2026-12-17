# 动态路由与重定向

```csharp
router.AddRoute(new RouteRecord { Name = "QuickUser", Path = "/quick-user", Redirect = "/user/100" });
var exists = router.HasRoute("QuickUser");
var records = router.GetRoutes();
var preview = router.Resolve(new { Name = "User", Params = new { id = 100 } });
var removed = router.RemoveRoute("QuickUser");
```

`Resolve` 只匹配目标，不执行重定向、守卫或构造页面。可读取 `FullPath`、`Params`、`Query` 和 `Matched`。`GetRoutes()` 返回按匹配优先级排列的记录，子路由也在其中，同一记录的别名只计一次。`RemoveRoute` 按名称移除整棵子树，找不到时返回 false。当前页面会保留到下次导航。Demo 的「常规设置」可以添加、访问和移除快捷地址。

```csharp
var module = router.AddRoute(routes =>
{
    routes.Map("/reports").Name("Reports").Meta("RequiresAuth", true)
        .Children(children => children.Map("list").Name("ReportList").Component<ReportListView>());
    routes.Redirect("/latest", route => new RouteLocation { Name = "ReportList" });
});
var detail = router.AddRoute("Reports", children =>
    children.Map(":id").Name("Report").Controller<ReportViewModel>().Component<ReportView>());
detail.Dispose();
module.Dispose();
router.ClearRoutes();
```

- 没有组件的父路由依旧参与匹配、守卫和 Meta 合并。上例的列表页直接显示在第一个出口。可视深度从零开始，`GetView(0)` 取第一个有组件的层，`CurrentRoute.Matched` 则包括全部层级。
- 动态注册与旧记录同名时会替换旧记录及其子树。旧句柄不能误删新记录，卸载新记录也不会恢复旧记录。同一批次内重名或校验失败时整个批次回滚。静态路由表仍拒绝重复名称。
- `ClearRoutes()` 清空注册表并淘汰相关离屏缓存，历史和当前显示的页面保留到下一次导航。注册表变更会让链接重新解析目标。
- 路由的 `Redirect` 可传路径、`RouteLocation` 或返回地址的函数。命名重定向会带上来源参数，默认保留查询、锚点和 State。预加载也会执行重定向函数。连续调用 `.BeforeEnter(...).BeforeEnter(...)` 时按顺序检查，第一个取消或重定向的守卫会终止本轮检查。

## 等待模块清理

```csharp
var handle = await router.AddRouteAsync(b =>
    b.Map("/reports").Name("Reports").Component<ReportView>());
await router.PreloadAsync("/reports");
var removed = await router.RemoveRouteAsync("Reports");
handle.Dispose(); // 句柄按身份工作，不影响后来重新注册的同名页面。
await router.WaitForRouteCleanupAsync();
```

同步 AddRoute、AddRoutes、RemoveRoute 和 ClearRoutes 在发布新索引后即可返回。需要等待被替换或移除的离屏页时，调用对应 Async 扩展。批量加载插件使用 `await router.AddRoutesAsync(records, parentName)`，清空使用 `await router.ClearRoutesAsync()`。也可在同步操作或句柄注销之后统一等待。清理异常交给 OnError 或 Trace，不撤销已发布的表。

若卸载目标仍在活动链，先导航到保留的页面并确认成功。清理等待只覆盖离屏页，正在显示的页面由下一次成功离开或关闭流程负责。历史项也不会随卸载自动删除。

## 动态菜单的完整操作

```csharp
using var link = router.UseLink(new RouteLocation { Name = "Today" });
// 假设当前还没有 Today，link.Route 此时为空。
var registration = router.AddRoute(routes =>
    routes.Map("/today").Name("Today").Component<ReportView>());
if (link.Route != null)
    await link.NavigateAsync();

registration.Dispose();
var registered = router.HasRoute("Today"); // false
// 此时旧页面可能仍然显示。主动选择接下来的落点。
var result = await router.Replace("/home");
```

要求有已注册的首页和可创建的 ReportView。使用 Name 预览尚未加载的菜单项可以避开兜底路径的干扰。`RoutesVersion` 改变时，链接重新解析目标。若卸载命令会导致用户失去当前页面，先检查离开导航的结果，确认成功后再卸载模块。

## 重定向与守卫返回值

```csharp
routes.Redirect("/old/:id", "/users/:id");
routes.Redirect("/current/:id", source => new RouteLocation
{
    Name = "User", Query = { ["tab"] = "activity" }
});
```

假设 User 的主路径为 `/users/:id`。访问 `/old/7?src=menu#name` 时会到达 `/users/7?src=menu#name`。第二条规则把查询替换为 tab，继承 id。若要明确清空继承查询，指定 `Query = new Dictionary<string,string>()`。守卫返回 `NavigationGuard.Redirect` 时请自行在返回地址里携带要保留的字段。通过 `CurrentRoute.RedirectedFrom` 可检查最初触发跳转的地址。

<!-- repository-links -->

---

**对照源码**　[RouteTableExtensions.cs](../AvaloniaRouter/Extensions/RouteTableExtensions.cs) · [Router.cs](../AvaloniaRouter/Core/Router.cs)

[← 加载与缓存](loading.md)　[文档目录](../README.md)　[命名出口与 Props →](outlets.md)
