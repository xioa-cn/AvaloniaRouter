# 05　导航事务与守卫

导航的主入口是 `Navigation/NavigationPipeline.cs` 的 `NavigateCoreAsync`。`NavigateAsync` 和 `GoAsync` 在创建任务前同步检查是否已释放或正在提交。Push 与 Replace 只改变 replace 标志，Go 先用 History.At 取相对目标，再携带 delta 进入同一条流程。读源码时先找到局部函数 RunAsync，然后展开 PrepareAsync、ApplyParameters、Commit。

## 1. 谁代表一次导航

| 局部变量 | 用途 |
| --- | --- |
| source / token | 联合调用方取消令牌，允许后发请求停止本次准备 |
| from | 开始时已提交的快照，重定向期间保持不变 |
| to | 当前这一轮解析出的候选快照 |
| original / redirects | 最初发生重定向的来源与已访问的末级记录、FullPath 组合 |
| next / shared | 候选页面链和从根开始连续复用的层数 |
| created | 新加载或刚领取的预加载页，失败时需要清理 |
| retired | 成功提交后待回收的离开页或被挤出的缓存页 |

RunAsync 最多尝试 32 轮。每轮先检查取消，再解析目标。`RedirectTracker` 以末级 RouteDefinition 引用和 FullPath 为一组。`/same` 从第一条记录跳到第二条记录可以成功，再跳回第一条记录就返回 RedirectLoop。改变 State 不能绕过循环检测。即使每次都生成新地址，第 32 轮仍需跳转时也返回 RedirectLoop。记录重定向发生在重复导航判断和守卫之前。守卫重定向发生得更晚，此时可能已有新构造的对象，需要先释放 created 并清空清单再开始下一轮。整个外层请求最终只调用一轮后置钩子。

## 2. 重复导航与页面复用是两个判断

| 操作 | 判断依据 |
| --- | --- |
| 重复导航 | FullPath、State 的 Equals 结果、逐层相同的记录引用 |
| 活动页面复用 | 从根开始比较每层记录引用和缓存键，到第一个差异为止 |
| 预加载任务共享 | 最终记录引用、FullPath、State |
| 历史重放 | 原始完整地址、最近具名记录及后续匿名子页模板链。缺少名称时按地址匹配 |
| 重定向循环 | 单次请求内再次遇到相同末级记录引用和 FullPath |

重复导航还要求未设置 Force，且 delta 为空或 0。成立时直接返回 Duplicate，不构建候选页，也不执行前置守卫。非零的历史偏移要允许移动到另一个地址相同的槽位。

没有提前返回时，先为每条匹配记录建立轻量的 RoutePage，再复用共同前缀。以下是 RunAsync 的源码摘录。

```csharp
var shared = 0;
while (shared < Math.Min(next.Length, _active.Length)
       && next[shared].Record == _active[shared].Record && next[shared].Key == _active[shared].Key) {
    next[shared] = _active[shared];
    shared++;
}
```

例如从项目 101 的概览去 101 的任务，shared 等于 2。去项目 102 的任务时，工作台相同，项目键不同，shared 等于 1。即使末层仍然是同一条任务记录，旧任务也不会越过变化的父级继续原地更新。后面如需离屏缓存，还会单独查找。

## 3. PrepareAsync 的精确顺序

```csharp
var guards = _active.Skip(shared).Reverse().SelectMany(page => page.BeforeLeave())
    .Concat(_before)
    .Concat(_active.Take(shared).SelectMany(page => page.BeforeUpdate()))
    .Concat(next.Skip(shared).SelectMany(page => page.Record.Policy.EnterGuards()));
```

1. 旧链中超出共同前缀的部分倒序离开。每层先枚举实现 IBeforeRouteLeave 的对象，再执行构造时订阅的 LeaveGuards。
2. 执行全局 BeforeEach。此时离开检查已通过，新视图通常还没创建。已预加载的视图可能更早就存在。
3. 从根向下检查共同前缀的 IBeforeRouteUpdate 和局部 UpdateGuards。即使本层的参数没变，切换下级也可能进入此步骤。
4. 从浅到深检查新进入记录的 BeforeEnter 及追加的守卫。没有控件的分组记录也参与。
5. 等待同目标的预加载。再逐层尝试普通缓存、未使用预加载和 LoadAsync。共享层不会重复创建。
6. 对新进入层的 Targets 检查 IBeforeRouteEnter，然后对新进入的层执行 BeforePageEnter，最后执行全局 BeforeResolve。此时可使用已构造的服务，但新参数尚未写进属性。

每一组 Check 先用 ToArray 固定该组，然后逐个等待。第一个非允许结果就能结束这一组。异步检查采用 `guard(to, from, token)` 再对返回的任务调用 `WaitAsync(token)`，调用方取消等待并不会强制终止守卫自己发起的 I/O。

## 4. 从候选变成活动页面

在最后一个守卫结束后，路由器重新检查将要使用的普通缓存页是否仍在原位置。如果等待期间 Cache.Clear 把它释放了，请求返回 Cancelled。随后对所有候选层调用 PrepareBindings 并用 ToArray 完成计算，再检查取消令牌。

`_committing = true` 到 finally 复位之间没有 await。ApplyParameters 写属性并调用 History.Commit。Commit 从缓存取走新活动页，填充每层实际路径，发布 CurrentRoute 和 _active，激活新建页的 RouteRef，然后处理离开页。顺序很重要，先把要显示的缓存项拿出去，再存离开页，才能避免容量紧张时淘汰马上要用的控件。

| 对象 | 提交阶段的回调 |
| --- | --- |
| 离开页 | 从深到浅 OnRouteLeave(from)，可缓存时 OnRouteDeactivated(from) |
| 路由器 | 通知 CurrentRoute、前进后退能力和方向，刷新命令 |
| 复用层 | 从浅到深 OnRouteUpdate(to) |
| 新进入层 | OnRouteEnter(to)，若为普通缓存激活再 OnRouteActivated(to) |

`CurrentRoute` 的字段更新早于通知。Leave 收到的是 from，此时再读取 router.CurrentRoute 已经是新目标。生命周期回调同步执行，直接在这些回调里再次发起导航会同步抛出 InvalidOperationException。setter 内未捕获的异常会触发参数回滚，外层结果为 Error，反射包装的异常可通过 GetBaseException 检查。生命周期与属性通知各自受 Report 保护，错误交给 OnError，外层已提交的导航仍为 Success。要改变本次目的地请从守卫返回 Redirect。需要再发起一次导航时可等待当前请求返回，或在 AfterEach 中限定触发条件以防循环。

## 5. 退出和错误边界

本次请求如果仍拥有 _pending，才把它置空并通知 IsNavigating。接着处理首屏等待者、异常观察者、AfterEach，最后释放未移交的 created 与 retired，再返回结果。`IsNavigating == false` 不保证异步清理已经结束。需要等待释放完成时请 await 导航任务本身。

守卫拒绝或准备阶段的异常通常保留旧页面。提交后通知使用 Report 捕获错误并转给 OnError，不能用这些通知撤销已经提交的历史。一次导航能回滚的范围主要是路由状态和记录在案的属性写入，外部数据库操作、已发送的消息等需要业务自己控制。

对照 `RedirectFunctionsAndMultipleGuardsRespectOrder`、`ClearingCacheDuringGuardCannotReviveDisposedView` 和 `FailedNavigationReleasesOnlyUncommittedView`。分别在前置守卫、BeforeResolve 和 AfterEach 处观察 created 的数量。

<!-- repository-links -->

---

**对照源码**　[NavigationPipeline.cs](../AvaloniaRouter/Navigation/NavigationPipeline.cs) · [Contracts.cs](../AvaloniaRouter/Navigation/Contracts.cs) · [ControlTests.cs](../AvaloniaRouter.Tests/ControlTests.cs)

[← 04　地址解析与反向生成](resolve.md)　[文档目录](../README.md)　[06　页面创建与容器 →](activation.md)
