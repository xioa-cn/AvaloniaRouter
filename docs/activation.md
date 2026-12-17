# 06　页面创建与容器

`Core/RoutePage.cs` 的 LoadAsync 根据 RouteDefinition.Views 中的创建规则生成实际对象。一个 RoutePage 对应匹配链的一层，可以同时持有默认出口和多个命名出口。每个出口的页面可以不同，整层一起复用、离开和缓存。

## 1. 区分三类清单

- `Views` 用出口名查找 Control。GetView 和 RouterView.Refresh 最终从这里取页面。
- `RouteBindings.Models` 记录已参与参数绑定的模型，`Targets` 将它们和各视图、显式 DataContext 合并，按引用去重后用于守卫和生命周期回调。
- `_owned` 只跟踪路由器负责清理的对象。一个 VM 可以参与参数和守卫，但由 DI 拥有，它就不应该进这张清单。

## 2. 默认出口先于独立命名出口

以 `/home?user=1002&project=101` 为例。先进入 RouterHooks.Enter 创建的临时上下文，接着按以下顺序运行。

```text
LoadOutlet("default", 首页记录)
  创建 HomeView
  创建 HomeViewModel，构造注入当前 IRouter
  BindModel 记录主模型属性
  创建 WorkspaceShortcutViewModel → home.Projects → BindModel
  创建 UserShortcutViewModel      → home.Users    → BindModel
  HomeView.DataContext = home
LoadOutlet("summary", 摘要记录)
  按 summary-card 创建 HomeSummaryView
  按 summary-model 创建 HomeSummaryViewModel
  记录 Summary 的 Props 映射，设置摘要 DataContext
退出临时上下文
```

LoadOutlet 先处理默认视图的 Factory 或 Component，再创建 Components 中的附加视图和 ViewFactories 中的委托视图，然后才判断该出口是否有 ViewModel。普通 `.Component<T>("tools")` 创建的控件不会自动拿到主出口的 DataContext。若没有独立控制器，控件可保留自己的设置或从所在逻辑树继承。

`AssignChildController` 的委托确实是赋值操作。额外价值在于路由器负责创建、登记子对象及其参数、识别守卫并按归属管理释放。执行 `home.Users = users` 时 users.UserId 仍可能是默认值 1001，后续提交才写 1002。

## 3. 解析工厂怎样选择

源码摘录如下。Track 会拒绝 null，并把 OwnedByRouter 为 true 的对象按引用去重加入清单。

```csharp
object Create([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type type,
    object? serviceKey) => Track(serviceKey is null
        ? context.ComponentFactory.Create(type)
        : context.ComponentFactory.CreateKeyed(type, serviceKey));
```

| 来源 | 解析路径 | 释放责任 |
| --- | --- | --- |
| 无容器的普通类型 | DefaultComponentFactory 调用 Activator.CreateInstance | 路由器 |
| 普通 DI 注册 | ServiceComponentFactory 请求当前作用域 | 容器按注册约定处理 |
| 显式服务键 | GetRequiredKeyedService(type, key) | 容器按注册约定处理 |
| DI 兼容模式且未注册 | ActivatorUtilities.CreateInstance 注入参数 | 新对象归路由器，注入依赖仍按容器规则 |
| 传入已有实例 | 工厂包装为 OwnedByRouter=false | 调用方 |
| 同步或异步委托 | 委托结果包装为默认 RouteInstance | 路由器 |

严格模式下未注册的普通类型直接失败。显式 key 即使在兼容模式也不会回退。没有实现 CreateKeyed 的自定义工厂会使用接口的默认实现并抛 NotSupportedException。核心项目只知道这个工厂契约，Microsoft DI 的服务注册位于 `RouterServiceExtensions.cs`，具体解析位于 `ServiceComponentFactory.cs`，页面作用域由 `PageScopeFactory.cs` 管理。

## 4. 用已有容器做一个最小适配器

下面的委托形如“从当前作用域解析一个对象”，约定所有返回值都由外部容器托管。两个接口实现都保留了与契约一致的裁剪标注。

```csharp
using System;
using System.Diagnostics.CodeAnalysis;
using AvaloniaRouter;

public sealed class WindowFactory(Func<Type, object?, object> resolve)
    : IRouteComponentFactory
{
    /// <param name="type">路由注册时给出的服务类型。</param>
    public RouteInstance Create(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type type)
        => new(resolve(type, null), OwnedByRouter: false);

    /// <param name="type">路由注册时给出的服务类型。</param>
    /// <param name="key">保持注册时的类型和值。</param>
    public RouteInstance CreateKeyed(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type type,
        object key) => new(resolve(type, key), OwnedByRouter: false);
}
```

将它赋给 `RouterOptions.ComponentFactory`。如果使用 AddAvaloniaRouter，就在解析路由器前把自己的工厂按 Scoped 注册为 IRouteComponentFactory。`TryAddScoped` 会尊重先前的注册。工厂应在当前窗口作用域取对象，避免在工厂构造函数里再请求正在创建的 IRouter。

## 5. 失败时谁来清理

LoadPageAsync 持有当前正在装配的 RoutePage。装配成功才加入 created。失败时先释放本次尝试，再根据 RetryLoad 决定是否重新创建。假设第一个控件创建成功，第二个子模型构造失败，已登记的对象仍可随该页清理。DisposeAsync 先解除 RouteRef 订阅，清空局部守卫，再按 _owned 的反向顺序释放，优先使用 IAsyncDisposable。释放异常先收集，全部尝试后抛出 AggregateException。尚未从构造函数或委托返回的内部资源需由创建者自行处理异常。

验证入口为 `KeyedServicesKeepTheirKeysAndScopeAcrossPreloadAndNavigation`。它同时检查字符串与整数键、同类型的普通服务、两个出口、参数写入以及作用域关闭前后的释放次数。

<!-- repository-links -->

---

**对照源码**　[PageScopeFactory.cs](../AvaloniaRouter.DependencyInjection/PageScopeFactory.cs) · [ServiceComponentFactory.cs](../AvaloniaRouter.DependencyInjection/ServiceComponentFactory.cs) · [RoutePage.cs](../AvaloniaRouter/Core/RoutePage.cs) · [IRouteComponentFactory.cs](../AvaloniaRouter/Core/IRouteComponentFactory.cs) · [RouterServiceExtensions.cs](../AvaloniaRouter.DependencyInjection/RouterServiceExtensions.cs) · [RegistrationTests.cs](../AvaloniaRouter.Tests/RegistrationTests.cs)

[← 05　导航事务与守卫](pipeline.md)　[文档目录](../README.md)　[07　参数赋值与回滚 →](binding.md)
