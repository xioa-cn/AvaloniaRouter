# 09　路由引用与链接

路由器通过 INotifyPropertyChanged 发布状态。理解 `Core/RouterHooks.cs`、`Core/RouteRef.cs`、`Core/RouteLinkState.cs` 和 `Controls/RouterLink.cs`，可以解释两个容易混淆的现象。构造函数能提前读取目标地址，而父页面显示的路由名称又会随子页面变化。

## 1. 无参 UseRouter 是怎样找到窗口的

LoadAsync 用 `using var scope = RouterHooks.Enter(this, context)` 建立临时作用域。Scope 记录上一个作用域，把当前 RoutePage、Router 和待进入的 RouteContext 放入 AsyncLocal。View、VM、子模型、工厂和 DI 创建回调都在这条异步调用链中执行。

```text
加载窗口 A 的页面 → Active.Value 为 A 的 Scope
  await 异步工厂 → 恢复 A 的执行上下文
  内部建立嵌套作用域 → 暂时保存外层 Scope
  内部释放 → 还原外层 Scope
页面完成加载 → 清空 Creation，恢复旧值
```

独立窗口不会依赖一个静态的“当前路由器”。即使构造函数启动的后台任务继承了执行上下文，Scope.Dispose 也会将共享的 Creation 清空。命令应使用保存好的返回值，不能假定后台任务以后仍能无参取到路由。

## 2. 页面引用与窗口引用的差别

| 获取方式 | 首次读取 | 生命周期 |
| --- | --- | --- |
| `RouterHooks.UseRoute()` | 本层创建时的目标 | RoutePage 持有，释放时 Detach |
| `router.UseRoute()` | 已提交的 CurrentRoute | ConditionalWeakTable 按路由器返回稳定引用 |
| `element.UseRoute()` | 已继承路由器时取窗口引用 | 未继承时尝试创建上下文 |
| `router.CurrentRoute` | 当前快照 | 保存该对象不会跟随替换 |

RoutePage.GetRouteRef 在同一层内延迟创建共享引用。`RouteRef.Current` 的实现为 `_initial ?? _router.CurrentRoute`。预加载用户 1001 时，CurrentRoute 可能仍为首页，构造函数读取页面引用却能拿到 1001。未提交的页面引用暂时不订阅其他导航。

Commit 对新建页调用 Activate，清空 _initial 并订阅路由器。收到 CurrentRoute 变化后，RouteRef 用空属性名发出 PropertyChanged，通知绑定重新求值全部属性，包括索引器。页面进入离屏缓存时不会立刻 Detach，因此活跃过的缓存页面引用仍可能跟随窗口导航。业务对象要保存自己的记录编号时，用绑定属性或保存明确的快照。

## 3. 局部守卫如何跟随实例

`OnBeforeRouteLeave` 和 `OnBeforeRouteUpdate` 在创建上下文中把回调加入当前 RoutePage 的列表。返回的 IDisposable 允许提前移除。接口守卫则从 Targets 中按类型筛选。两类检查同层同时存在时，接口检查在前。页面被缓存后仍保存这些回调，但只有活动链会参与离开或更新检查。

预先由外部 new 出来的实例、窗口根 VM 和某些已经在别处构造好的 DI 单例没有上述创建上下文。需要跨页面复用的服务应显式注入依赖。局部守卫适合跟随具体页面实例。

## 4. 链接为何能自动变亮

`RouteLinkState.Refresh` 先 Resolve 目标，遇到 ArgumentException 或 KeyNotFoundException 令 Route 为空。激活与精确激活条件的源码摘录如下。

```csharp
IsActive = Route is { } link && current.Records.Contains(link.Records[^1]) &&
    link.Params.Keys.All(key => current.GetParams(key).SequenceEqual(link.GetParams(key)));
IsExactActive = IsActive && current.Records.SequenceEqual(Route!.Records) &&
    current.Params.Count == Route.Params.Count;
IsExactLocation = IsExactActive && current.FullPath == Route!.FullPath;
```

父链接只要求自身的末记录仍在当前匹配链上，且链接携带的路径参数与当前值逐项相同。精确激活还要求整个记录链依次相同且路径参数个数相同。这里比较内部 Records，以免注册表重建产生的新快照影响判断。IsExactLocation 进一步要求 FullPath 字符串相等，包括路径别名、查询串顺序和锚点，不比较 State。没有字符串前缀比较。别名可以激活主路径链接，`/user/10` 也不会误激活 `/user/1`。重复参数通过数组比较，保留编码斜杠的边界。

链接监听 CurrentRoute 和 RoutesVersion。动态注册后即使当前页面没改变，也能重新解析菜单。Resolve 不执行重定向，因此指向重定向源的链接不一定在最终页面上变亮。

## 5. 点击和解绑

RouterLink 的 To 或 Replace 改变时重新 Connect，移除旧链接监听，构造新的状态对象。OnClick 调用 NavigateAsync。链接自身忙时返回 Duplicate，并在 finally 恢复可执行状态。`IsNavigating` 在这里表示该链接自身发起的导航，与全局 IRouter.IsNavigating 的范围不同。

控件离开逻辑树时会释放链接。手工调用 `router.UseLink` 的宿主需要 Dispose；构造阶段的静态 UseLink 通过 TrackLink 加入页面释放清单。参照 `RouteHooksExposeTheInitialTargetAndOnlyCommittedUpdates`、`AsyncFactoriesAndControlsUseTheirOwnRouter` 与 `UseLinkReactsToDynamicRecordsAndCanDetach`。

<!-- repository-links -->

---

**对照源码**　[RouteRef.cs](../AvaloniaRouter/Core/RouteRef.cs) · [RouterHooks.cs](../AvaloniaRouter/Core/RouterHooks.cs) · [RouteLinkState.cs](../AvaloniaRouter/Core/RouteLinkState.cs) · [RouterLink.cs](../AvaloniaRouter/Controls/RouterLink.cs)

[← 08　嵌套出口与转场](render.md)　[文档目录](../README.md)　[10　预加载与缓存淘汰 →](cache.md)
