# 参数与查询

路径中的 id、问号后的 tab 和锚点分别对应 Params、Query 和 Hash。下面的地址演示三者如何一起传入。

```csharp
await router.Push("/user/1002?tab=活动#logins");
var route = router.CurrentRoute;
int id = route.GetParam<int>("id");
var tab = route.GetQuery<string>("tab");
var anchor = route.Hash;
```

## 让属性随导航更新

把特性写在主控制器或子控制器上。导航守卫通过后，路由器在提交前将参数转换为属性类型。属性要公开可读写。复用时缺少某个参数，会恢复该属性的初始值。

```csharp
[RouteParam("id"), ObservableProperty]
public partial int UserId { get; set; }

[RouteQuery("tab"), ObservableProperty]
public partial string Tab { get; set; } = "基本资料";
```

## 部分更新、数组与强制导航

```csharp
await router.Push("/teams/7/users/100");
await router.Push(new { Query = new { tag = new[] { "开发", "测试" } } });
await router.Replace(new { Hash = "details" });
var tags = router.CurrentRoute.GetQueries("tag");
await router.Push(new { Path = "../settings", Force = true });
```

仅传 Query 会替换当前路径的查询，传空对象可清空查询。仅传 Hash 会保留已有查询。相对地址以当前路径所在目录为基准。上例最后一步到达 `/teams/7/settings`。`Force` 允许对同一地址再次导航，仍会执行守卫并遵循原有复用和缓存规则。需要覆盖历史时配合 Replace 使用。

```csharp
// 假设已注册 /files/:parts+，名称为 Files。
await router.Push(new { Name = "Files", Params = new { parts = new[] { "a/b", "c" } } });
var parts = router.CurrentRoute.GetParams("parts");  // ["a/b", "c"]
var target = new RouteLocation
{
    Name = "Files",
    ParamArrays = { ["parts"] = ["a/b", "c"] },
    QueryArrays = { ["id"] = ["1", "2"] }
};
```

命名导航缺少必填参数时按同名键从当前路由继承，也可单独传 Params 更新当前记录。重复段 `+` 至少需要一个值，`*` 可以为空。生成的强类型地址工厂同时支持原来的斜杠分隔字符串和字符串数组。参数逐段编码，`a/b` 作为一个元素会生成 `a%2Fb`。

重复查询键按顺序保留。`GetParams` 和 `GetQueries` 返回字符串数组副本。也可以使用 `GetQuery<int[]>("id")`、`GetParam<string[]>("parts")` 或在 `[RouteQuery]`、`[RouteParam]` 属性上声明 `string[]`、`int[]`、`long[]`、`Guid[]`。原有单值读取继续返回最后一个查询值或用斜杠连接的路径段。

## 四种读取方式各用在什么地方

| 使用位置 | 代码 | 适合的时间 |
| --- | --- | --- |
| 守卫 | `to.GetParam<int>("id")` | 决定是否允许目标 |
| 异步工厂 | `ctx.Route.GetQueries("tag")` | 准备新对象时 |
| ViewModel | `[RouteParam("id")]` | 成功导航的属性绑定 |
| 活动页面 | `router.UseRoute().Current` | 观察整个窗口当前快照 |

## 手动读取和自动绑定的失败语义

`GetQuery<int>("page", 1)` 在键缺失或常见转换失败时返回 1。若可选输入可能来自用户编辑，读取时指定明确的回退值。自动绑定到 `[RouteQuery("page")] public int Page { get; set; } = 1;` 的规则更严格。

| 目标 | 绑定结果 | 手动读取结果 |
| --- | --- | --- |
| /list?page=3 | Page 变为 3 | 3 |
| /list | 恢复最初记录的 1 | 1 |
| /list?page=abc | 转换失败，导航为 Error | GetQuery 返回 1 |
| /list?page=2&page=4 | 单值属性收到 4 | GetQueries 返回两个值 |

常用值类型有整数、布尔、Guid、枚举及其可空形式。布尔请传 `true` 或 `false`。空字符串仍然是一个存在的值，不能依赖 `?page=` 自动变成 null。若要容忍非法输入，可以通过 `Props(vm => vm.Page, to => to.GetQuery("page", 1))` 自行决定回退。

## 自定义转换和容错

内置的 string、int、long、Guid、DateOnly、TimeOnly、TimeSpan、decimal 和 Uri 均支持数组。重复参数按元素转换，某个元素格式错误时整个数组按失败处理。Uri 接受相对或绝对地址，打开外部链接前应自行检查协议和主机名。数值和时间解析使用 InvariantCulture。

```csharp
// 假设业务类型声明为 public readonly record struct ProductCode(string Value);
var binding = new RouteBindingOptions { UseInitialValueOnConversionError = true }
    .AddConverter<ProductCode>(text => string.IsNullOrWhiteSpace(text)
        ? throw new FormatException("编码不能为空")
        : new ProductCode(text.ToUpperInvariant()));

await using var router = Router.Create(new RouterOptions {
    Routes = [new RouteRecord { Path = "/report/:day" }],
    Binding = binding
});
var target = router.Resolve("/report/2026-12-17?code=ab&code=cd");
var day = target.GetParam<DateOnly>("day");
var codes = target.GetQuery<ProductCode[]>("code"); // AB、CD
```

接入容器时可在构建服务提供者之前调用 `services.AddSingleton(binding)` 和 `services.AddAvaloniaRouter(...)`。创建路由器时复制转换规则，后续修改原选项不影响已打开的窗口。主模型、子模型、命名出口、手动读取和预加载后首次提交使用同一套规则。

`UseInitialValueOnConversionError` 默认为 false。开启后，假设 Page 的初始值是 1，先访问 `?page=3`，再访问 `?page=abc`，复用的模型会恢复为 1。setter、Props 或转换器中的业务异常仍会中止提交。若仅有一个属性需要忽略格式错误，优先给它配置 Props。

## 验证复用时的行为

打开 Demo 的用户 1002，带上 `?tab=活动`。在 `UserViewModel.Tab` 的属性通知处下断点，再导航到同一个用户且去掉查询。因为当前记录使用 ByPath，路径没有改变，原对象仍在，Tab 恢复为“基本资料”。Draft 没有绑定路由参数，会保留用户输入。

`[RouteParam]` 省略名称时使用属性名本身，`UserId` 不会自动变成 `id`。同一个属性只选一种绑定来源。属性必须有公开 getter、setter，建议使用变更通知。具体写入位置在 `Core/RouteBindings.cs` 的 `ApplyParameters`，源码解析第 07 章逐步展示调用过程。

<!-- repository-links -->

---

**对照源码**　[RouteBindingOptions.cs](../AvaloniaRouter/Core/RouteBindingOptions.cs) · [RouteBindings.cs](../AvaloniaRouter/Core/RouteBindings.cs) · [Routes.cs](../AvaloniaRouter/Core/Routes.cs) · [RoutePage.cs](../AvaloniaRouter/Core/RoutePage.cs)

[← 路径匹配](matching.md)　[文档目录](../README.md)　[嵌套路由 →](nesting.md)
