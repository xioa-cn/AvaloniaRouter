# 10　预加载与缓存淘汰

打开 `Navigation/Preloading.cs`、`Caching/RouteCache.cs`、`Core/RoutePage.cs` 与 `Navigation/NavigationPipeline.cs`。这四个文件共同回答三个问题。页面是否还在屏幕上？如果不在，是否以前显示过？尚未显示的页面是为哪个请求创建的？

## 1. 三种复用路径

| 页面状态 | 如何定位 | 命中后的行为 |
| --- | --- | --- |
| 正在显示 | _active 连续前缀，记录和 Key 一致 | 原地 Update |
| 离开后保留 | Cache.Peek，记录和 Key 一致且 PreloadedFor 为空 | 重新 Enter 后 Activated |
| 刚完成预加载 | Cache.Prepared，目标与首次创建条件匹配 | 按首次进入处理，不执行 Activated |

普通缓存与预加载共用链表，但判断条件不同。`Cache.Count` 不含 _active，也不含还在运行的异步任务。

## 2. 先决定每一层的 Key

KeyFor 的实际分支如下。

```csharp
public static string KeyFor(RouteDefinition route, RouteContext target, int depth) => route.EffectiveCache switch {
    CacheMode.ByPath => target.MatchedPaths[depth],
    CacheMode.ByFullPath => target.FullPath,
    CacheMode.Custom => route.Policy.CacheKey!(target),
    _ => ""
};
```

键只在**同一个记录**内比较。None 与 ByRoute 都用空字符串。它们对活动链原地复用的判断相同，区别是离开该层时是否存入离屏缓存。若记录模式为 None 而自身 Meta.KeepAlive 为 true，EffectiveCache 会按 ByRoute 处理。父子各看自己的记录，不会因为合并后的 Meta 出现 KeepAlive 就全链一起缓存。

设用户页按 ByPath，活动页和登录页不缓存。访问 `/user/7/activity/logins?q=x` 时，用户层键为 `/user/7`。只变成 `?q=y`，整条链都可复用。用户层改成 ByFullPath 后，查询变化会使最外层键改变，连带下级不能继续作为活动前缀。

## 3. 一次预加载怎样运行

1. `Router.CreateAsync` 先构造路由器，调用无目标的 PreloadAsync。若失败会释放该路由器。同步 Create 和 DI 只构造路由器。
2. `PreloadTargets` 枚举主模式，跳过未标记的记录。优先使用 PreloadPath；缺省时在空快照上 Build。动态必填参数必须有具体值。批量入口还会检查地址确实命中对应记录。
3. 指定地址的重载先 Resolve 并跟随记录重定向。它不跑导航守卫，因此不能把构造函数当作登录后才能运行的业务入口。
4. `_preloads` 用末记录引用和 FullPath 作为正在进行的任务键。已有任务时等待它。第一个请求的令牌与路由器的预加载生命周期相连，后续等待者取消自身等待不会主动取消创建者。
5. `LoadChainAsync` 逐层跳过无视图记录、同深度同键活动页、普通缓存命中项和已有准备页。剩余层写入 PreloadedFor，调用 LoadAsync。全链准备好并确认匹配器没有被替换后才存入缓存。失败时逆序释放本次创建的页面。
6. 普通导航在前置检查后调用 WaitForPreloadAsync。若仅预加载方取消，当前导航仍可继续按需创建。其他加载异常会传给等待方。

## 4. 为什么第一次领取要检查 State

`Cache.Prepared` 同时检查记录引用、FullPath、最终末记录引用和 `ReferenceEquals(prepared.State, target.State)`。假设预加载工厂读取了目标 State 中的编辑会话，两个值相等但引用不同的对象可能意味着两个会话。这里采用引用比较，和导航查重中的 Equals 不相同。并发任务键不含 State，等待同地址任务完成后仍会重新判断是否可以使用其结果。

准备页一旦被领取，就从链表移出，清空 PreloadedFor，加入 created。之后若页面进入守卫拒绝，将作为未提交的新页释放。普通离屏页则是先 Peek，提交时才 Take。若等待期间它已被外部移除，导航会取消。

## 5. 手算一次容量为 2 的淘汰

假设 A、B、C、D 各自只有一层，都开启 KeepAlive。左边为链表头，右边为尾。活动页不计入容量。

| 操作 | 当前屏幕 | 离屏链表 |
| --- | --- | --- |
| 进入 A | A | 空 |
| 从 A 到 B | B | A |
| 从 B 到 C | C | A，B |
| 从 C 回 A | A | B，C |
| 从 A 到 D | D | C，A，淘汰 B |

Store 追加到尾部，超过容量移除头部。回到 A 时先取走 A，才放入 C。Peek 本身不提升顺序。链表按重新放入的时间体现最近使用，Peek、Prepared 和按路径删除均需要查找。大量离屏控件还会占用内存，容量应按真实页面大小调整。

`Cache.Remove(path)` 匹配 RoutePage.Path，使用该层的 MatchedPaths。它不会按 FullPath、缓存键或路由名称查找。释放页面时还要结合上一章的观察者解绑与第 06 章的所有权判断。

推荐运行 `NavigationJoinsRunningAsyncPreload`、`PreloadedDynamicTargetsAndActivePagesRemainIndependent`、`CancelledOrFailedPreloadIsReleasedAndCanBeRetried`。

## 有效期、配额和事件

```csharp
routes.Map("/orders/:id").Name("Order").Component<OrderView>()
    .Cache(new RouteCacheRule(TimeSpan.FromMinutes(5), Quota: 3, Mode: CacheMode.ByPath));

var options = new RouterOptions {
    Routes = routes.Build(),
    CacheCapacity = 20,
    CachePolicy = entry => entry.Meta.KeepAlive
        ? new RouteCacheRule(TimeSpan.FromMinutes(15), Quota: 4) : null
};
await using var router = Router.Create(options);
router.Cache.Changed += e => Console.WriteLine($"{e.Kind} {e.Name}");
await router.Cache.PruneExpiredAsync();
```

创建 RouteDefinition 时计算一次全局规则，局部 Cache 指定的整条规则优先。没有指定 Mode 时沿用 KeepAlive 规则。Quota 为零时立即淘汰，超过本记录配额先移除该记录最旧的页面，否则检查全局容量。TimeToLive 从每次放入离屏链表时开始计时，预加载页也参与。使用 RouterOptions.TimeProvider 可在测试中模拟时钟。

Count 和 Contains 排除已过期页面。导航及预加载查询缓存前触发清理，没有后台计时器。长期停在一页时可主动等待 PruneExpiredAsync。Changed 的 Hit 和 Miss 对应导航领取候选页的查询，原地复用不计数。淘汰原因包括 Capacity、Quota、Expired 和 Removed。Hits、Misses 是累计次数，计算命中率时先检查总数是否大于零。

<!-- repository-links -->

---

**对照源码**　[RouteCache.cs](../AvaloniaRouter/Caching/RouteCache.cs) · [Preloading.cs](../AvaloniaRouter/Navigation/Preloading.cs) · [RoutePage.cs](../AvaloniaRouter/Core/RoutePage.cs) · [PreloadTests.cs](../AvaloniaRouter.Tests/PreloadTests.cs)

[← 09　路由引用与链接](reactivity.md)　[文档目录](../README.md)　[11　历史游标与持久化 →](history.md)
