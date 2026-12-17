# 12　动态路由与并发

`Core/Router.cs` 管理路由表与订阅，`Navigation/NavigationPipeline.cs` 管理当前导航请求，`Navigation/Preloading.cs` 管理正在运行的预加载。它们通过匹配器实例、记录身份、取消令牌和版本号协调。所有涉及控件和路由表的操作应从 UI 线程发起。这里讨论的是一次 await 期间发生的交错调用，路由器没有为任意后台线程的并行修改加锁。

## 1. 动态添加怎样避免半张新表

`AddRoute` 的单条重载和构建器扩展最终都交给 AddRoutes。它先递归构造 RouteDefinition，找出挂载目标，收集新树里所有 Name。空批次、缺失父路由或同一批次中重名会在发布前失败。

1. 比较当前记录和新增名称，找出需要替换的旧记录。名称比较区分大小写。
2. `Lists()` 返回根列表和每个记录的 Children。只为受影响的列表保存旧数组。删除要替换的记录，向目标追加新增记录。
3. 用临时结构创建新 RouteMatcher，在构建时检查重复名称与模板，复用未变节点的旧 Pattern。若挂载父级被这次替换从新匹配器中移除，也判为失败。
4. 检查通过才赋值给 _matcher。catch 恢复每个快照中的成员和顺序，保留原来的匹配器。
5. 成功后执行 RoutesChanged，增加 RoutesVersion、取消进行中的导航、通知订阅者，并清理失效离屏页。

## 2. 卸载句柄为什么按身份删除

```csharp
var old = router.AddRoute(b => b.Map("/v1").Name("Editor"));
var current = router.AddRoute(b => b.Map("/v2").Name("Editor"));
old.Dispose();
var path = router.Resolve(new RouteLocation { Name = "Editor" }).Path;
// path 仍是 /v2
current.Dispose();
// 现在 Editor 不存在，也不会自动恢复 /v1。
```

句柄闭包持有当时新增的记录对象。旧句柄按引用找不到已被替换的记录，因此不会误删同名新对象。按名称调用 RemoveRoute 则始终作用于当前匹配器找到的记录。Subscription.Dispose 用 Interlocked.Exchange 取出回调，同一个句柄反复释放只执行一次。

删除活动记录时保留当前页面直到下一次成功导航。离开时 Commit 会检查记录仍然存在，失效页面不会再作为普通缓存保存。清理预加载时，哪怕父记录仍在，若当初预加载的目标末记录已移除，旧父级准备页也要淘汰。`RoutesChanged` 在取消旧请求和发布版本通知之前先登记清理操作。即使监听者在通知中调用 `WaitForRouteCleanupAsync`，也能等到 `ReleaseRemovedPagesAsync` 完成。Cache.Evict 先摘除所有失效节点，随后逐页释放。单个对象抛错会继续处理其他对象，最终汇总 AggregateException 并通知 OnError。同步 RemoveRoute 不等待释放，异步 RemoveRouteAsync 会等待。

## 3. 后发导航如何取代前一个请求

```text
t0  已提交 /home
t1  请求 A 进入 /slow，_pending = A，异步守卫等待
t2  请求 B 进入 /fast，_pending = B，取消 A
t3  A 在可取消等待处退出，返回 Superseded
t4  B 通过守卫，提交 /fast 和历史
```

上面是可能的执行次序。B 可能在 A 的收尾之前完成。A 的 finally 必须判断 `_pending == source` 才能清空字段，避免旧任务把新请求的忙碌状态提前清除。后发请求即使随后被拒绝，已取消的旧请求也不会自动恢复。

`OperationCanceledException` 仅在本次 token 确实取消时按取消处理。外部 CancellationToken 已取消时返回 Cancelled，由后发请求或路由表变更使内部令牌取消时通常返回 Superseded。业务代码自行抛出的取消异常若与该令牌无关，可能作为 Error 返回。

## 4. 取消等待和取消工作是两件事

三参守卫拿到与导航相同的令牌。`Check` 使用 WaitAsync 让不协作的旧守卫无法阻塞新请求，`ObserveCancelledGuardAsync` 继续观察旧任务的异常。页面工厂通过 RouteFactoryContext.CancellationToken 接收令牌。把令牌传给数据库和网络 API，长步骤后再次调用 ThrowIfCancellationRequested。

`_committing` 期间的重入同步抛出 InvalidOperationException。此处没有 await，避免在一半属性已写入、一半界面仍是旧值时启动下一轮提交。不要在 setter、同步生命周期或属性通知里直接请求重定向。业务跳转优先由守卫决定。

预加载使用独立的任务字典和生存期令牌。LoadChainAsync 在开始时保存 matcher，加载完成后复核它仍是当前实例。如果期间路由表变化，停止把旧链存入缓存并释放本次创建的页。

## 5. 首屏等待与关闭

`IsReadyAsync` 在已有匹配记录时立即完成，否则创建共享的 TaskCompletionSource。每个调用方通过 WaitAsync 取消自己的等待。首次请求被取代时保留等待者。其他结果会完成、取消或以异常结束这批等待，之后可重新等待。

每个导航和预加载入口在执行用户委托前调用 `_operations.Begin()`。using 退出时归还计数，最后一个操作结束会完成这一批的 WhenIdle 任务。`_cleanup` 单独跟踪路由表清理，允许模块卸载只等清理。计数覆盖异步释放阶段，因此不能仅检查 IsNavigating。

`DisposeAsync` 多次调用共享同一关闭任务。它先禁止新请求，取消首屏等待、当前导航和预加载，等待两组操作结束。随后同时清空活动链、CurrentRoute 和后退方向，通知出口，从深到浅释放活动页，再清空缓存与订阅。历史实例不会被抹掉。外部守卫被取消后可能继续工作，关闭不强行等待它们。尚未返回的页面工厂和页面异步释放会延迟关闭。请勿在这些操作内部等待所属路由器的 DisposeAsync，否则双方会互相等待。

可在 `RouterSafetyTests.cs` 运行 `DisposalJoinsNavigationPreloadAndRemovedPageCleanup`，按顺序放开已移除页面、待导航页面和预加载页面的清理任务，观察关闭任务何时完成。

验证入口为 `DynamicBatchReplacesByIdentityAndRollsBackInvalidUpdates`、`ReplacingPreloadedChildReleasesEntireUnusedChain`、`NewNavigationSupersedesPendingGuard` 和 `ReadinessCanRetryAndErrorSubscriptionIsRemovable`。

<!-- repository-links -->

---

**对照源码**　[RouterSafetyTests.cs](../AvaloniaRouter.Tests/RouterSafetyTests.cs) · [Router.cs](../AvaloniaRouter/Core/Router.cs) · [NavigationPipeline.cs](../AvaloniaRouter/Navigation/NavigationPipeline.cs) · [AdvancedNavigationTests.cs](../AvaloniaRouter.Tests/AdvancedNavigationTests.cs)

[← 11　历史游标与持久化](history.md)　[文档目录](../README.md)　[13　生成器与 AOT →](generator.md)
