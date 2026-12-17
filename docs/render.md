# 08　嵌套出口与转场

入口位于 `Controls/RouterProperties.cs`、`Controls/RouterView.cs` 和 `Controls/RouteViewContext.cs`。先区分“路由器选中了哪个控件”和“Avalonia 现在把它挂在哪个呈现器上”。前者由 _active 决定，后者由逻辑树、控件模板和转场时间共同决定。

## 1. Install 如何传递同一个路由器

Router.Instance 是继承型附加属性，注册时使用 `inherits: true`。`Install(root)` 调用 SetInstance(root, this)。因此子控件在挂到逻辑树之后可以获取窗口路由器，即使 DataContext 从根 VM 变成了页面 VM。

RouterView 继承 TransitioningContentControl。附加到逻辑树时 Connect 当前实例，订阅 PropertyChanged，立即 Refresh。移出树时 Connect(null)，取消旧订阅并清理 Content。Instance 发生变化且控件已挂载时重新连接。修改 Outlet 或 ContentTemplate 也会刷新内容。

## 2. 为什么第三层的 depth 是 2

```text
MainWindow                            Router.Instance = R
└─ RouterView                         depth 0
   └─ WorkspaceView
      └─ RouterView                   depth 1
         └─ ProjectView
            └─ RouterView             depth 2
               └─ ProjectTasksView
```

Refresh 获取逻辑祖先，从最近的祖先 RouterView 开始，连续计算使用同一个路由器的出口数。遇到另一个路由器就停止。普通 Border、Grid、ScrollViewer 不增加深度；同级命名出口也不会互相增加深度。

`Router.GetView` 先过滤没有视图的记录，再按 depth 选中层，最后在 Views 中按 Outlet 查控件。Refresh 读取路由记录时也使用相同过滤规则。无组件父级参与守卫和 Meta，却不会要求额外的 RouterView。

## 3. 旧父页为什么可能抢到新子页

复现路径是打开项目 101，离开工作台，再返回同一项目。工作台父页按默认策略销毁，项目子页按 ByPath 保留。新工作台会有一个新出口。开启转场时，旧工作台和旧出口在短时间内仍可能挂在逻辑树上。两个出口都能收到 CurrentRoute 的通知，都能算出 depth 为 1。

如果只按深度取 GetView(1)，旧出口也可能尝试显示刚刚恢复的 ProjectView。一个控件同一时刻只能有一个可视父级，这就是遇到 `already has a visual parent ContentPresenter` 时要检查的第一处。

Refresh 的源码摘录如下。

```csharp
if (depth > 0) {
    var owner = _router.GetView(depth - 1, outlets[0].Outlet);
    if (owner == null || owner != this && !ancestors.Contains(owner)) return;
}
```

这里用最近的父出口名查询**当前活动链**上的父页面，再检查该父页面是否真的在当前出口的逻辑祖先里。旧外框即使尚未退出，也不再获得为新父页面准备的内容。

## 4. 为什么还要 ReleasePreviousOutlet

通过父级检查后，缓存控件仍可能被旧模板里的 ContentPresenter 持有。只清旧 RouterView.Content 并不保证同一时刻可视父级已经脱离。因此在把控件赋给新出口前，还要检查旧宿主。

1. RouterView 通过 Avalonia 的 `RegisterContentPresenter` 宿主接口记录基类已接纳的呈现器。列表使用弱引用，重套模板后不会单独保活旧呈现器。
2. `Owners` 以页面为弱键登记上次接收它的出口，值也是弱引用。`ReleasePreviousOutlet` 直接请求旧出口交接，不依赖可视父级的类型、部件名称或祖先层数。
3. 旧出口的 `ReleasePage` 先清理仍绑定该组件的模板上下文。只有 Content 仍是此页时才清空它。若转场仍持有该页，仅清空登记过且实际引用此页的呈现器，保留正在显示的其他内容。自定义模板应绑定 Component，保证收到释放通知后能主动解除子控件。

上述保护针对路由出口之间的交接。它不能替你从任意 Panel.Children 中拆走一个共享单例。业务端也不应让两个长期同时显示的出口共享同一实例。

## 5. 模板、复用与动画

无模板时 Content 直接是 Control。如果引用没变就不重复替换。使用模板时 Content 是 RouteViewContext。当组件、记录和出口仍然相同时，只 Update 新的 Route 并发出通知。替换组件时 Release 旧上下文，模板里的 ContentControl 才能放开旧引用。

记录上的 Transition 可暂时覆盖出口的 PageTransition。出口保存原来的值，切到无覆盖配置的记录时恢复。`IsTransitionReversed` 使用路由器的 IsBackNavigation。导航任务完成不表示动画和下一次布局测量都已结束。

## 6. 定位重复挂载问题

在 `RouterView.Refresh` 观察 depth、Outlet、owner、ancestors 和 page。在 ReleasePreviousOutlet 观察 Owners 登记的旧出口，在 ReleasePage 核对 Content 和 _presenters。再核对容器是否把页面注册成 Singleton 或窗口级 Scoped。每个活动出口都需要自己的控件。

`CachedProjectCanMoveToNewWorkspace` 覆盖等待旧转场结束和不等待两种情况。`ComponentlessParentsDoNotConsumeOutletsAndTemplatesFollowReuse` 检查无组件父层、模板上下文原地更新和组件解绑。

## 缓存父页面返回后，为什么第三级控件存在却看不见

切换项目标签时，Avalonia 会交替使用两个 ContentPresenter。淡出动画会把旧呈现器的本地透明度留在 0。退出再返回时，缓存父页内部的 RouterView 重新挂载，可能直接选择已淡出的呈现器，这一次不一定有入场动画。即使 GetView(2) 正确、控件尺寸正常且 IsEffectivelyVisible 为 true，祖先透明度为 0 时仍会显示空白。

RouterView 在基类重新挂载后只检查当前内容所在的呈现器，清除残留的零透明度。如果旧转场此时才结束，TransitionCompleted 还会修复被旧动画隐藏的当前内容。整个过程不改变业务控件的 Opacity，不重建 VM，也不关掉动画。测试 ThirdLevelRemainsVisibleAfterReturning 使用实际 Demo 窗口，覆盖离场结束后后退、离场期间再次进入和立即后退。

## 7. 离场、共享元素与方向

```csharp
routes.Map("/gallery").Component<GalleryView>()
    .LeaveTransition(new CrossFade(TimeSpan.FromMilliseconds(120)));
routes.Map("/item/:id").Component<ItemView>();
outlet.SelectTransition = context => context.To.Path.StartsWith("/item/")
    ? new SharedElementTransition { ElementName = "Cover" }
    : null;
```

SelectTransition 返回动画时负责整场切换。它可以根据 From、To、Depth、Outlet、To.HistoryDelta 和 To.IsReplace 区分后退两步、前进一步或覆盖当前历史。返回 null 时再使用记录配置。离场动画只收到旧可视对象，进场动画只收到新对象，两者同时运行并共享取消令牌。自定义动画应支持空的另一侧。

SharedElementTransition 查找新旧页面中同名的已挂载控件，将旧元素中心转换到新元素坐标系，动画移动新元素并交叉淡入淡出。缺少任一元素时仅淡入淡出。当前实现处理位置变化，不做图像快照、裁剪形状或尺寸插值。

<!-- repository-links -->

---

**对照源码**　[RouteTransitions.cs](../AvaloniaRouter/Controls/RouteTransitions.cs) · [RouterView.cs](../AvaloniaRouter/Controls/RouterView.cs) · [RouterProperties.cs](../AvaloniaRouter/Controls/RouterProperties.cs) · [RouteViewContext.cs](../AvaloniaRouter/Controls/RouteViewContext.cs) · [ControlTests.cs](../AvaloniaRouter.Tests/ControlTests.cs)

[← 07　参数赋值与回滚](binding.md)　[文档目录](../README.md)　[09　路由引用与链接 →](reactivity.md)
