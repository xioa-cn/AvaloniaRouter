# 特性与源码生成

将生成器项目作为分析器引用。

```xml
<ProjectReference Include="../AvaloniaRouter.Generator/AvaloniaRouter.Generator.csproj"
                  OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
```

```csharp
[Route(@"/user/:id(\d+)", Name = "User")]
[KeepAlive(CacheMode.ByPath)]
[RouteMeta("Title", "用户详情")]
public sealed class UserViewModel
{
    [RouteParam("id")] public int UserId { get; set; }
    [RouteQuery("tab")] public string Tab { get; set; } = "基本资料";
}
```

生成器在同一程序集中优先匹配 `Views.UserView`，再查找同命名空间的 `UserView`。不符合命名约定时可指定 `View = typeof(DetailPage)`。纯控件也可以直接标记 `[Route]`。同一个页面只需在一处声明。参数变化需要更新界面时，属性应发送变更通知，见 Demo 的 UserViewModel。

```csharp
using AvaloniaRouter.Generated;

var router = Router.Create(routes => routes.MapGenerated());
var result = await router.PushAsync(Routes.User(id: 42));
await router.PushNamedAsync("User", new { id = 43 }, new { tab = "活动" });
```

单段纯数字约束 `\d+` 生成 int 参数。重复路径参数支持字符串和字符串数组两种重载。重复查询键可以用 `GetQueries` 读取全部值。命名导航的对象参数请保留静态类型，避免在传入前转成 object。

## 接入清单

1. 在声明特性的项目引用核心库和分析器。在属性上写 `RouteParam` 只启用属性绑定。类级 `Route` 才会让生成器收集路由。
2. 按 `Product.ViewModels.OrderViewModel` 和 `Product.Views.OrderView` 的方式命名，或显式给出 `View`。如果标在控件上，可用 `ViewModel = typeof(OrderViewModel)` 指定控制器。
3. 给路由一个唯一且可以用作 C# 方法名的 Name。省略时使用类名，包含 ViewModel 后缀。不要在同一路由器内同时手工注册同名记录和调用生成的注册方法。
4. 在编译这些路由的程序集内调用一次 `MapGenerated()`。使用容器时仍要注册对应的服务。严格模式下缺失的服务会在加载阶段报错。

## 和手工路由一起使用

```csharp
using AvaloniaRouter;
using AvaloniaRouter.Generated;

var router = Router.Create(routes =>
{
    routes.MapGenerated();
    routes.Redirect("/", "/user/42");
    routes.Fallback<MissingView>();
});
var target = Routes.User(42) with { Hash = "bio" };
target.Query["tab"] = "profile";
var preview = router.Resolve(target);
var result = await router.Replace(target);
```

这里假设已声明前文的 User 路由和 MissingView。`Routes.User(42)` 只构造地址，可以传给 RouterLink、Resolve、PreloadAsync 或导航方法。`preview.FullPath` 为 `/user/42?tab=profile#bio`。记录本身可用 `preview.Matched[^1]` 查看。

## 跨项目使用

生成的 `Routes` 是当前程序集的 internal 类型。模块可以在自己的程序集里写一个 public 注册函数，在函数内部调用 `routes.MapGenerated()`，再按需要公开返回 RouteLocation 的方法。宿主只调用模块入口。模块之间要避免重名，Parent 类型必须参与同一次生成。匿名对象导航的分析器还要加在写出匿名对象的调用项目中。

在 IDE 的分析器节点查找 `Routes.g.cs`。找不到页面、生成方法名称冲突或父路由循环时，参照源码解析第 13 章的诊断表。

<!-- repository-links -->

---

**对照源码**　[RouteGenerator.cs](../AvaloniaRouter.Generator/RouteGenerator.cs)

[← 注册页面与控制器](registration.md)　[文档目录](../README.md)　[依赖注入 →](di.md)
