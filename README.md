# AvaloniaRouter

[GitHub · xioa-cn/AvaloniaRouter](https://github.com/xioa-cn/AvaloniaRouter)

面向 Avalonia 12 的路由库，支持 .NET 8、9、10、11。核心库只引用 Avalonia。每个路由器持有自己的路由表、历史记录、导航守卫和离屏页面缓存。

## 安装

使用路由和内置的 C# 源生成器，安装核心包即可。

```powershell
dotnet add package AvaloniaRouter --version 1.0.0-preview
```

使用 Microsoft.Extensions.DependencyInjection 的项目可以直接安装容器包。NuGet 会自动引入同版本的核心包和生成器。

```powershell
dotnet add package AvaloniaRouter.DependencyInjection --version 1.0.0-preview
```

C# 命名空间仍为 `AvaloniaRouter`，XAML 使用 `xmlns:r="using:AvaloniaRouter"`。带有 `[Route]` 的项目可以通过 `using AvaloniaRouter.Generated;` 使用生成的 `MapGenerated()` 和强类型地址。

## 仓库项目

| 项目 | 用途 |
| --- | --- |
| AvaloniaRouter | 路由匹配、导航、页面缓存、控件、参数绑定 |
| AvaloniaRouter.DependencyInjection | 可选的 Microsoft.Extensions.DependencyInjection 集成 |
| AvaloniaRouter.Generator | 随核心包分发的路由特性与强类型地址生成器 |
| AvaloniaRouter.Demo | .NET 8 至 11 的离线中文文档与交互示例，每个页面对应独立的 .axaml 和 .axaml.cs |
| AvaloniaRouter.Tests | xUnit 和 Avalonia.Headless 测试 |

## 桌面集成与工程验证

- [滚动、焦点、标题和快捷键](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/navigation.md) 与 [独立窗口、区域和页面作用域](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/di.md)
- [异步组件、失败重试和进入实例](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/loading.md) 与 [缓存配额、过期和统计](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/cache.md)
- [持久化业务状态](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/history.md)、[转场与共享元素](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/render.md)、[诊断与指标](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/trace.md)
- [构建、四框架测试、API 基线、性能测试和打包](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/aot.md)

## 从哪里开始

- 第一次接入，跟着 [快速开始](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/start.md) 写出可以前进、后退的双页窗口。
- 想读懂实现，先看 [一次导航的全貌](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/architecture.md)，再按顺序读 13 篇源码解析。最后用 [跟踪三级导航](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/trace.md) 在实际窗口验证自己的理解。
- 有具体问题，直接查 [API 索引](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/api.md)、[故障排查手册](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/troubleshooting.md) 或 [参数到底在哪里赋值](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/binding.md)。

在仓库根目录执行以下命令打开离线文档。按 Ctrl+K 搜索章节标题、方法名、源码文件和示例，Enter 优先打开标题匹配项，Esc 清除搜索。文档应用和仓库共用 [docs](https://github.com/xioa-cn/AvaloniaRouter/tree/master/docs) 下的 Markdown，重新构建即可更新内嵌内容。

```powershell
dotnet run --project AvaloniaRouter.Demo -f net10.0
```

## 先看一条完整的调用链

假设已有 UserView、UserViewModel 和包含 `<r:RouterView/>` 的窗口。VM 用 `[RouteParam("id")]` 标记公开可读写的 UserId 属性。以下代码放在异步初始化方法内，窗口关闭时释放这个自行创建的路由器。

```csharp
var router = Router.Create(routes =>
{
    routes.Map(@"/user/:id(\d+)")
        .Controller<UserViewModel>()
        .Component<UserView>()
        .Name("User")
        .KeepAlive(CacheMode.ByPath);
});
router.Install(window);
var result = await router.PushNamedAsync("User", new { id = 42 }, new { tab = "profile" });
```

成功后地址为 `/user/42?tab=profile`。以下是主流程的简化示意。实际执行还会处理取消、缓存、重定向和错误。

```text
Map → RouteRecord → RouteDefinition → RouteMatcher
PushNamedAsync → RouteLocation → Resolve → RouteContext
    → 计算复用层数 → 离开、全局、更新、记录守卫
    → 查缓存或创建 RoutePage → 页面进入守卫 → BeforeResolve
    → 准备参数 → 写入属性 → 提交历史
    → 发布活动链 → RouterView 刷新 → 生命周期回调 → AfterEach
```

如果从用户 42 切到 43，ByPath 会选中另一份页面。回到 42 可以恢复原来的草稿。如果只修改查询，用户层仍然复用。下面每一章都可以单独打开，源码入口链接指向对应实现。

## 入门指南

| 章节 | 内容 | 源码入口 |
| --- | --- | --- |
| [快速开始](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/start.md) | 从空窗口搭出两页应用，验证参数更新、后退与历史分支 | [MainWindow.axaml.cs](https://github.com/xioa-cn/AvaloniaRouter/blob/master/AvaloniaRouter.Demo/Views/MainWindow.axaml.cs) |
| [注册页面与控制器](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/registration.md) | 实例、工厂、容器、同一 View 对应多种 VM、子控制器 | [ControllerBuilder.cs](https://github.com/xioa-cn/AvaloniaRouter/blob/master/AvaloniaRouter/Builder/ControllerBuilder.cs) |
| [特性与源码生成](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/attributes.md) | 在 VM 标记 Route、按命名约定找 View、生成地址方法 | [RouteGenerator.cs](https://github.com/xioa-cn/AvaloniaRouter/blob/master/AvaloniaRouter.Generator/RouteGenerator.cs) |
| [依赖注入](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/di.md) | 普通和 keyed 服务、严格模式、窗口作用域与对象归属 | [RouterServiceExtensions.cs](https://github.com/xioa-cn/AvaloniaRouter/blob/master/AvaloniaRouter.DependencyInjection/RouterServiceExtensions.cs) |

## 导航基础

| 章节 | 内容 | 源码入口 |
| --- | --- | --- |
| [导航与历史](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/navigation.md) | 字符串、对象、命名跳转，Push、Replace、Back、Forward、Go | [NavigationShortcuts.cs](https://github.com/xioa-cn/AvaloniaRouter/blob/master/AvaloniaRouter/Extensions/NavigationShortcuts.cs) |
| [路径匹配](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/matching.md) | 约束、可选参数、重复段、相对地址、别名与兜底页 | [RouteMatcher.cs](https://github.com/xioa-cn/AvaloniaRouter/blob/master/AvaloniaRouter/Matching/RouteMatcher.cs) |
| [参数与查询](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/parameters.md) | 路径参数、数组、查询、Hash、默认值和转换失败 | [Routes.cs](https://github.com/xioa-cn/AvaloniaRouter/blob/master/AvaloniaRouter/Core/Routes.cs) |
| [嵌套路由](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/nesting.md) | 工作台三级页面、默认子页、无控件分组、父子数据上下文 | [DemoServices.cs](https://github.com/xioa-cn/AvaloniaRouter/blob/master/AvaloniaRouter.Demo/DemoServices.cs) |
| [导航守卫](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/guards.md) | 全局和页面接口守卫、权限、更新、离开、生命周期 | [Contracts.cs](https://github.com/xioa-cn/AvaloniaRouter/blob/master/AvaloniaRouter/Navigation/Contracts.cs) |
| [路由与链接状态](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/hooks.md) | UseRouter、UseRoute、UseLink、RouterLink 激活样式 | [RouterHooks.cs](https://github.com/xioa-cn/AvaloniaRouter/blob/master/AvaloniaRouter/Core/RouterHooks.cs) |

## 进阶用法

| 章节 | 内容 | 源码入口 |
| --- | --- | --- |
| [加载与缓存](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/loading.md) | 懒加载、异步工厂、预加载与 KeepAlive 策略选择 | [Preloading.cs](https://github.com/xioa-cn/AvaloniaRouter/blob/master/AvaloniaRouter/Navigation/Preloading.cs) |
| [动态路由与重定向](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/dynamic.md) | 添加模块、同名替换、卸载句柄、重定向参数继承 | [Router.cs](https://github.com/xioa-cn/AvaloniaRouter/blob/master/AvaloniaRouter/Core/Router.cs) |
| [命名出口与 Props](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/outlets.md) | 同级多个视图、独立控制器和自定义模板 | [RouteViewContext.cs](https://github.com/xioa-cn/AvaloniaRouter/blob/master/AvaloniaRouter/Controls/RouteViewContext.cs) |
| [就绪与错误处理](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/ready.md) | IsReadyAsync、首屏重试、导航结果与异常观察 | [Contracts.cs](https://github.com/xioa-cn/AvaloniaRouter/blob/master/AvaloniaRouter/Navigation/Contracts.cs) |
| [自定义匹配与历史](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/options.md) | Strict、Sensitive、查询编解码、恢复窗口和历史扩展 | [MemoryHistory.cs](https://github.com/xioa-cn/AvaloniaRouter/blob/master/AvaloniaRouter/History/MemoryHistory.cs) |

## 源码解析

| 章节 | 内容 | 源码入口 |
| --- | --- | --- |
| [01　一次导航的全貌](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/architecture.md) | 从点击登录记录到页面显示，串联全部核心类型 | [Router.cs](https://github.com/xioa-cn/AvaloniaRouter/blob/master/AvaloniaRouter/Core/Router.cs) |
| [02　从 Map 到路由表](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/records.md) | 泛型构建器、注册记录、复制和配置校验 | [RouteBuilder.cs](https://github.com/xioa-cn/AvaloniaRouter/blob/master/AvaloniaRouter/Builder/RouteBuilder.cs) |
| [03　模板编译与匹配排序](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/patterns.md) | 正则捕获、逐段打分、别名和父路径切片 | [RouteMatcher.cs](https://github.com/xioa-cn/AvaloniaRouter/blob/master/AvaloniaRouter/Matching/RouteMatcher.cs) |
| [04　地址解析与反向生成](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/resolve.md) | 对象转换、路径编码、查询合并与 RouteContext | [ObjectNavigation.cs](https://github.com/xioa-cn/AvaloniaRouter/blob/master/AvaloniaRouter/Extensions/ObjectNavigation.cs) |
| [05　导航事务与守卫](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/pipeline.md) | 共同前缀、守卫队列、重定向和同步提交 | [NavigationPipeline.cs](https://github.com/xioa-cn/AvaloniaRouter/blob/master/AvaloniaRouter/Navigation/NavigationPipeline.cs) |
| [06　页面创建与容器](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/activation.md) | RoutePage、多个出口、对象工厂和资源释放 | [RoutePage.cs](https://github.com/xioa-cn/AvaloniaRouter/blob/master/AvaloniaRouter/Core/RoutePage.cs) |
| [07　参数赋值与回滚](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/binding.md) | 属性发现、数组转换、初始值与回滚 | [RouteBindings.cs](https://github.com/xioa-cn/AvaloniaRouter/blob/master/AvaloniaRouter/Core/RouteBindings.cs) |
| [08　嵌套出口与转场](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/render.md) | 可视深度、活动父页判断与重复挂载保护 | [RouterView.cs](https://github.com/xioa-cn/AvaloniaRouter/blob/master/AvaloniaRouter/Controls/RouterView.cs) |
| [09　路由引用与链接](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/reactivity.md) | AsyncLocal、动态引用、订阅清理与激活判断 | [RouteRef.cs](https://github.com/xioa-cn/AvaloniaRouter/blob/master/AvaloniaRouter/Core/RouteRef.cs) |
| [10　预加载与缓存淘汰](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/cache.md) | 并发预加载、首次领取、容量与逐层淘汰 | [RouteCache.cs](https://github.com/xioa-cn/AvaloniaRouter/blob/master/AvaloniaRouter/Caching/RouteCache.cs) |
| [11　历史游标与持久化](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/history.md) | 游标提交、前进分支、序列化和恢复边界 | [MemoryHistory.cs](https://github.com/xioa-cn/AvaloniaRouter/blob/master/AvaloniaRouter/History/MemoryHistory.cs) |
| [12　动态路由与并发](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/mutation.md) | 批量变更回滚、后发导航、协作取消和关闭 | [Router.cs](https://github.com/xioa-cn/AvaloniaRouter/blob/master/AvaloniaRouter/Core/Router.cs) |
| [13　生成器与 AOT](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/generator.md) | 读懂两份生成文件，反射保留与 AR001 至 AR006 | [RouteValuesGenerator.cs](https://github.com/xioa-cn/AvaloniaRouter/blob/master/AvaloniaRouter.Generator/RouteValuesGenerator.cs) |

## 调试与实战

| 章节 | 内容 | 源码入口 |
| --- | --- | --- |
| [跟踪三级导航](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/trace.md) | 四个可跟做的实验，含日志、断点和引用断言 | [ControlTests.cs](https://github.com/xioa-cn/AvaloniaRouter/blob/master/AvaloniaRouter.Tests/ControlTests.cs) |
| [故障排查手册](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/troubleshooting.md) | 按现象排查路径、守卫、空白页、参数和容器问题 | [AdvancedControlTests.cs](https://github.com/xioa-cn/AvaloniaRouter/blob/master/AvaloniaRouter.Tests/AdvancedControlTests.cs) |

## 参考手册

| 章节 | 内容 | 源码入口 |
| --- | --- | --- |
| [API 索引](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/api.md) | 按任务查入口、参数、结果、命令及生命周期 | [Contracts.cs](https://github.com/xioa-cn/AvaloniaRouter/blob/master/AvaloniaRouter/Navigation/Contracts.cs) |
| [构建与 Native AOT](https://github.com/xioa-cn/AvaloniaRouter/blob/master/docs/aot.md) | 看生成文件，分层运行测试和原生启动检查 | [SmokeTest.cs](https://github.com/xioa-cn/AvaloniaRouter/blob/master/AvaloniaRouter.Demo/SmokeTest.cs) |

## 维护文档

每章的第一个一级标题作为 Demo 标题，文件名对应稳定的文档地址，例如 `docs/pipeline.md` 对应 `/guide/pipeline`。新增章节时，在 [GuideBook.cs](https://github.com/xioa-cn/AvaloniaRouter/blob/master/AvaloniaRouter.Demo/Models/GuideBook.cs) 登记分组、文件名和可选示例，再更新上面的目录。

内嵌阅读器支持标题、段落、列表、行内代码、强调、代码块与两列或三列表格。用 [GuideTests.cs](https://github.com/xioa-cn/AvaloniaRouter/blob/master/AvaloniaRouter.Tests/GuideTests.cs) 检查页面渲染与搜索，用 [SmokeTest.cs](https://github.com/xioa-cn/AvaloniaRouter/blob/master/AvaloniaRouter.Demo/SmokeTest.cs) 验证原生发布产物。
