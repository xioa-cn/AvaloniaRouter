# 跟踪三级导航

本章把前面的实现放回真实窗口。建议先运行 Demo，打开源码并在下文给出的函数里设断点。把窗口调到能同时看到目录和工作台内容的宽度。准备一个 Watch 窗口观察对象引用，避免只靠画面猜测是否重新创建。

## 实验一　项目 101 的备注为什么保留

在 Demo 打开本章的交互示例，进入 `/workspace`。路由表来自 `AvaloniaRouter.Demo/DemoServices.cs` 的 RegisterWorkspace。先观察第一次重定向。

```text
Resolve("/workspace") → Matched = [Workspace]
Redirect              → /workspace/projects/101
Resolve(最终地址)      → Matched = [Workspace, Project, ProjectOverview]
MatchedPaths          → [/workspace, /workspace/projects/101,
                         /workspace/projects/101]
```

Workspace 是一级记录的名称。概览使用默认子页，后两层的实际路径相同。可用 `Matched[0].Path` 查看它。`/workspace` 没有占用一个独立的历史槽位。以下用 W、P101、P102 指代三份实际控件对象。

| 操作 | 应观察到的对象 | 对应分支 |
| --- | --- | --- |
| 在概览写入“周五验收” | P101.DataContext.Note 更新 | View 的双向绑定 |
| 点任务并勾一项 | W、P101 相同，最内层变更 | shared = 2 |
| 回到概览 | CompletedCount 为 1 | 两个叶子继承同一项目 VM |
| 点移动端发布 | W 不变，P102 为新对象 | shared = 1，P101 离屏 |
| 后退 | P101 恢复，备注仍在 | Cache.Peek，再 Take |

在 `ProjectViewModel` 中检查 Note、DesignReviewed、CompletedCount。页面切换时恢复数据并没有重新读取历史 JSON。数据仍在项目 VM 上。关闭整个应用后重新启动，本例不会保留这些草稿。

## 实验二　在代码里证明引用关系

下面的方法针对已经启动并安装 Demo 路由器的 UI 线程，假设所有阻止离开的选项都关闭。可以临时从窗口的调试命令调用。示例会产生真实历史记录并修改示例项目备注。正式的自动测试见 `ControlTests.DemoWorkspaceNavigatesThreeLevelsAndKeepsProjectState`。

```csharp
using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using AvaloniaRouter;
using AvaloniaRouter.Demo.ViewModels;

static async Task VerifyProjectAsync(IRouter router, Window window)
{
    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    Check((await router.Replace("/workspace")).Succeeded, "工作台未打开");
    window.UpdateLayout();
    var workspace = router.GetView(0);
    var first = router.GetView(1)!;
    var project = (ProjectViewModel)first.DataContext!;
    project.Note = "周五验收";

    Check((await router.Push(project.Tasks)).Succeeded, "任务跳转失败");
    Check(ReferenceEquals(first, router.GetView(1)), "切换标签重建了父页");
    // 等出口模板完成布局，子控件接入逻辑树后才继承父级 DataContext。
    window.UpdateLayout();
    Check(ReferenceEquals(project, router.GetView(2)?.DataContext), "未继承项目模型");

    Check((await router.Push("/workspace/projects/102")).Succeeded, "切换项目失败");
    Check(ReferenceEquals(workspace, router.GetView()), "工作台没有复用");
    Check(!ReferenceEquals(first, router.GetView(1)), "项目实例未隔离");
    Check(router.Cache.Contains("/workspace/projects/101"), "未找到 101 离屏页");

    Check((await router.Back()).Succeeded, "后退失败");
    Check(ReferenceEquals(first, router.GetView(1)), "原项目未恢复");
    Check(project.Note == "周五验收", "草稿被覆盖");
}
```

这段代码假设入口为文档页，首次 Replace 有效。若已经处在完全相同的目标，请先回到首页，以免收到 Duplicate。请传入安装了当前路由器且已经显示的窗口。导航任务完成时，内层出口可能还没完成布局，因此示例在检查继承值前主动更新布局。直接使用没有窗口的路由器时，可以验证 GetView 返回的控件，但无法依赖 Avalonia 逻辑树继承 DataContext。

## 实验三　故意取消一次导航

1. 打开用户 1001，勾选“禁止切换子页或查询参数”。点击“查看活动记录”。在 BeforeRouteUpdateAsync 观察 to.Name 为 LoginHistory，from.Name 为 User。用户页记录和 ByPath 键都相同。
2. 这次请求返回 Cancelled。前置守卫已执行，BeforeResolve 未执行，History.Index 不变，用户页没有变成登录记录页。
3. 取消该选项，进入活动记录。打开操作记录，观察前两层控件保持相同，第三层虽然同为 ActivityHistoryView，但关联的 VM 改为 ChangeHistoryViewModel。
4. 勾选“禁止离开当前用户”，尝试通过目录切换用户。在 BeforeRouteLeaveAsync 观察 to 和 from 的 id。此次拒绝发生在全局 BeforeEach 之前。取消选项后再试。

## 实验四　记录导航顺序

将下列日志放在一次或几次待测导航的同一作用域。若要持续记录，保存返回的订阅并在窗口关闭时释放。开发机器上才输出含完整查询的日志。

```csharp
using var before = router.BeforeEach((to, from) =>
{
    Console.WriteLine($"before {from.FullPath} → {to.FullPath}");
    return NavigationGuard.Allow();
});
using var resolve = router.BeforeResolve((to, from) =>
{
    Console.WriteLine($"resolve {to.Name} / old = {router.CurrentRoute.Name}");
    return NavigationGuard.Allow();
});
using var after = router.AfterEach((to, from, failure) =>
{
    var status = failure?.Status ?? NavigationStatus.Success;
    Console.WriteLine($"{status} index={router.History.Index} active={router.CurrentRoute.FullPath}");
});
using var errors = router.OnError(ex => Console.WriteLine(ex));
await router.Push("/user/1001");
await router.Push("/user/1001/activity/logins");
await router.Push("/user/1001/activity/logins");
```

从首页发起时会有两次成功和一次 Duplicate。第三次仍会出现 AfterEach，但没有本轮 BeforeEach 和 BeforeResolve。若先注册的其他守卫拒绝，后面的检查不会继续。日志中请区分 to 和当前活动地址。

## 推荐断点顺序

| 文件 | 方法 | 检查值 |
| --- | --- | --- |
| RouteMatcher.cs | Resolve、Match | raw、candidate、pattern.Chain、paths |
| NavigationPipeline.cs | RunAsync、PrepareAsync | shared、created、guard、token |
| RoutePage.cs | LoadOutlet | outletName、Views、_owned |
| RouteBindings.cs | BindModel、PrepareBindings、ApplyParameters | _models、_bindings、bindings |
| NavigationPipeline.cs | NavigateCoreAsync、Commit | bindings、_active、leaving、retired |
| RouterView.cs | Refresh | depth、owner、page、Content |
| RouteCache.cs | Store、Take | _pages 顺序、PreloadedFor、Key |

## ActivitySource 和指标

在 OpenTelemetry 跟踪配置中使用 `AddSource(RouterDiagnostics.Name)`，指标配置中使用 `AddMeter(RouterDiagnostics.Name)`。两者名称均为 AvaloniaRouter，核心库直接使用 .NET 的 ActivitySource 与 Meter。也可用 ActivityListener 和 MeterListener，参考 DesktopFeaturesTests.cs。

| 名称 | 含义 |
| --- | --- |
| router.navigate | 单次导航活动，包含重定向和清理，router.status 为最终结果 |
| router.guard | 每个异步或同步守卫的等待区间 |
| router.navigation.duration | 导航耗时直方图，毫秒，按 status 区分 |
| router.guard.duration | 守卫耗时直方图，毫秒 |
| router.cache.events | 按 event 区分命中、未命中和淘汰的计数器 |

默认指标没有完整地址和业务参数，便于限制标签数量。应用可使用 AfterEach 记录业务路由名，用 OnError 连接自己的日志提供者。

## 窗口级耗时面板与日志

在当前路由器覆盖的 AXAML 中加入 `<r:RouterTimingPanel />`。面板显示最近一次导航状态、耗时、累计命中数与查询总数。也可以通过 Format 自定义文字。以下示例在应用层接入 Microsoft.Extensions.Logging，核心包不依赖日志容器。

```csharp
using var observer = RouterDiagnostics.Observe(router, sample =>
    logger.LogInformation("导航 {Status}，耗时 {ElapsedMs} ms，命中 {Hits}，未命中 {Misses}",
        sample.Status, sample.Elapsed.TotalMilliseconds, sample.CacheHits, sample.CacheMisses));
```

Observe 按历史实例区分窗口。回调在导航清理结束时同步触发，耗时包括匹配、守卫、页面创建、提交、后置钩子与清理。耗时不包含随后 UI 线程完成的布局和转场。导出到磁盘或网络时建议只在回调中入队，后台消费。订阅本身不包含地址、参数或状态。

<!-- repository-links -->

---

**对照源码**　[ControlTests.cs](../AvaloniaRouter.Tests/ControlTests.cs) · [DemoServices.cs](../AvaloniaRouter.Demo/DemoServices.cs) · [ProjectView.axaml](../AvaloniaRouter.Demo/Views/ProjectView.axaml) · [ProjectViewModel.cs](../AvaloniaRouter.Demo/ViewModels/ProjectViewModel.cs)

[← 13　生成器与 AOT](generator.md)　[文档目录](../README.md)　[故障排查手册 →](troubleshooting.md)
