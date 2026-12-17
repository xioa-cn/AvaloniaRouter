# 01　一次导航的全貌

先在 Demo 中打开「用户 1001」，输入一段草稿，再点「查看活动记录」。地址从 `/user/1001` 变成 `/user/1001/activity/logins`。用户详情没有消失，草稿仍在，页面多出两层内容，左上角的后退按钮也能回到用户页。跟踪这一次请求，就能看懂路由器最重要的职责。

本篇及后续各章中的 `Core/`、`Navigation/` 等相对路径以核心项目 `AvaloniaRouter/` 为根。标注为“源码摘录”的片段省去了外围代码。标注为“示意”的流程帮助阅读，不能独立编译。要运行完整案例，请使用 Demo 和对应的测试。

## 先分清七种对象

| 类型 | 当前例子里的值 | 谁创建或更新 |
| --- | --- | --- |
| RouteRecord | Path 为 logins 的注册记录 | 构建器，生成器也调用构建器 |
| RouteLocation | Name 为 LoginHistory，Params 中 id 为 "1001" | Routes.LoginHistory 或调用者 |
| RouteDefinition | 匹配信息和固定的 RouteViews、RoutePolicy | 注册或动态添加时 |
| RouteRecordSnapshot | 对外提供的只读记录描述 | 每一版匹配器 |
| RouteContext | 已解析的完整地址、参数、Meta、匹配链 | RouteMatcher.Resolve |
| RoutePage | 用户层的实例集合，持有控件、模型、绑定和释放清单 | 导航或预加载流程 |
| RouteRef | 详情 VM 上可供绑定的动态引用 | RouterHooks.UseRoute |

记录描述“怎么创建”，地址描述“想去哪”，快照描述“匹配到了什么”。页面保存对象，引用把新快照通知给已有的对象。把这几种职责拆开后，Resolve 可以只计算地址，预加载可以只构造对象，守卫也可以在界面不变时检查目标。

## 从启动读到第一次显示

1. `AvaloniaRouter.Demo/App.axaml.cs` 建根容器和窗口作用域。解析 MainWindow 会连带解析 MainViewModel 和 IRouter。
2. `DemoServices.ConfigureRoutes` 把首页、文档、生成的特性路由和手工工作台加入 RouteBuilder。`RouterServiceExtensions.AddAvaloniaRouter` 组装 RouterOptions。此时不会逐一创建所有页面。
3. `Core/Router.cs` 的私有构造函数复制记录树，创建匹配器、缓存和历史命令。`CurrentRoute` 为 Empty，`_active` 为空，默认历史 Index 为 -1。
4. 窗口设置 DataContext 并 Install。Opened 调用 `MainViewModel.InitializeAsync`，先 Replace 到 `/`，静态重定向到 `/home`。历史只有一个首页地址。
5. 首页提交后执行 PreloadAsync。`/user/1001` 的对象可能已经在缓存中。第一次访问它仍要通过守卫、绑定和提交。之后再点活动记录，才是本章追踪的请求。

## 调用链

```text
UserViewModel.ActivityRoute
  → Routes.LoginHistory(UserId)                 生成 RouteLocation
  → RouterLink.OnClick / RouteLinkState.NavigateAsync
  → Router.PushAsync / NavigateAsync / NavigateCoreAsync
      → RunAsync / Resolve / RouteMatcher.Resolve
      → KeyFor / 计算 shared
      → PrepareAsync
          → 检查守卫 / 等待已有预加载
          → 查缓存 / RoutePage.LoadAsync
          → 页面进入守卫 / BeforeResolve
      → PrepareBindings / ApplyParameters / History.Commit
      → Commit
          → CurrentRoute 与 _active 切换
          → PropertyChanged / RouterView.Refresh
          → 更新与进入回调
  → AfterEach / ReleaseAsync / 返回 NavigationResult
```

## 逐阶段观察同一条链

假定从首页进入用户 1001 后没有其他导航，旧历史有两项。这里用 U 表示 User，A 表示 UserActivity，L 表示 LoginHistory。`U1` 表示已经在屏幕上的那一份用户页实例。

| 断点 | 变量值 | 界面与历史 |
| --- | --- | --- |
| NavigateCoreAsync 入口 | from.Matched 为 [U] | U1，Index 为 1 |
| Resolve 返回 | to.Matched 为 [U,A,L] | 仍是 U1 |
| 复用循环结束 | shared 为 1，next[0] 就是 U1 | 草稿仍在原对象上 |
| PrepareAsync 返回 | A 和 L 已准备，进入守卫通过 | CurrentRoute 仍是 User |
| ApplyParameters 返回 | 用户编号已写入，历史已提交 | 仍在同步提交区间 |
| Commit 发布通知 | _active 为 [U1,A1,L1] | 根出口保留 U1，子出口展示 A1 和 L1 |
| AfterEach | failure 为 null | Index 为 2，后退可用 |

为何 UserViewModel 的 Route.Name 会变成 LoginHistory？RouteRef 跟随的是窗口当前的完整目标。要找用户层自己的记录，看 `Matched[0]`。为何草稿不变？该层记录与按层计算的键都没变，而且 Draft 不在参数写入清单里。

## 阅读源码时用这四个问题定位

- “路径怎么选中页面？”读第 02 至 04 章，观察记录、评分、匹配和反向生成。
- “哪一步可能取消，什么时候会改变 VM？”读第 05 至 07 章，观察准备、装配、参数写入和回滚。
- “怎样把页面挂到正确的控件上，旧实例去哪了？”读第 08 至 10 章，区分逻辑树、可视树、观察者与缓存。
- “历史、动态变更、并发和 AOT 怎样保持一致？”读第 11 至 13 章，再用「跟踪三级导航」走一遍自己的断点。

可验证的测试是 `ControlTests.DeepLinksReuseAncestorsAndRestoreHistory` 和 `ControlTests.DemoHookBindingUpdatesWhenTheChildRouteChanges`。先确认父实例引用相同，再验证子页面类型和路由名称。只看地址字符串会遗漏错误的实例复用。

<!-- repository-links -->

---

**对照源码**　[Router.cs](../AvaloniaRouter/Core/Router.cs) · [NavigationPipeline.cs](../AvaloniaRouter/Navigation/NavigationPipeline.cs) · [MainViewModel.cs](../AvaloniaRouter.Demo/ViewModels/MainViewModel.cs) · [ControlTests.cs](../AvaloniaRouter.Tests/ControlTests.cs)

[← 自定义匹配与历史](options.md)　[文档目录](../README.md)　[02　从 Map 到路由表 →](records.md)
