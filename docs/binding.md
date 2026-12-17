# 07　参数赋值与回滚

**UserId 在提交阶段写入。** 打开 `Core/RouteBindings.cs` 的 `ApplyParameters` 方法，找到 `change.Property.SetValue(change.Model, change.NewValue)`。这行代码调用模型的属性 setter。`RouteParam` 本身只提供键名。构造、发现属性、转换和写入分属不同阶段。

## 1. 发现属性时读取初始值

以 Demo 的 UserViewModel 为例。忽略其他属性之后，参与自动绑定的是下面两项。

```csharp
[RouteParam("id"), ObservableProperty, NotifyPropertyChangedFor(nameof(ActivityRoute))]
public partial int UserId { get; set; }

[RouteQuery("tab"), ObservableProperty]
public partial string Tab { get; set; } = "基本资料";
```

`RoutePage.LoadAsync → LoadOutlet → RouteBindings.BindModel` 使用声明的模型类型，枚举其公开实例属性。已经按引用登记过的模型不再重复处理。Props 显式映射的属性优先，后面不会再按特性登记。剩下的属性如果有 RouteParam 或 RouteQuery，必须公开可读写，且不是索引器。

| _bindings 中的字段 | 第一个绑定 | 第二个绑定 |
| --- | --- | --- |
| Model | 当前 UserViewModel | 同一对象 |
| Property | UserId 的 PropertyInfo | Tab 的 PropertyInfo |
| Name | id | tab |
| Query | false | true |
| Initial | 0 | 基本资料 |

Initial 读取的是 BindModel 当时的属性值。外部传进来的实例可能已被初始化，初始值可以和 C# 类型默认值不同。`AssignChildController` 在创建期执行一次对象装配。赋值委托返回后，子模型也在本层 RouteBindings 中登记。每次导航只重新计算特性和 Props，子模型引用的装配不会参与参数回滚。这里还没有把任何 URL 值写入属性。

## 2. 准备阶段只生成变化清单

`NavigateCoreAsync.RunAsync` 在所有守卫通过并复核缓存之后执行如下语句。

```csharp
var bindings = next.SelectMany(page => page.Bindings.PrepareBindings(to)).ToArray();
```

这个 ToArray 决定了关键边界。PrepareBindings 是延迟枚举，先把每一层、每一个模型的目标值全部算完，才进入写入循环。某个 Guid 非法、一个数组元素溢出、Props 计算抛错，都能在本轮第一项自动写入之前终止导航。它并不会替有副作用的 getter 或业务委托撤销操作。

`PrepareBindings` 根据 Query 标记从 Params 或 Query 选数据源。找到键时，数组属性调用 GetParams 或 GetQueries，单值属性直接取字符串，再交给 `RouteBindingOptions.ConvertTo`。缺失键直接取 Initial。每项还会现场读取当前值作为 OldValue。最后再枚举本层的 Props 映射，计算映射值。

## 3. 区分 Initial、OldValue、NewValue

先进入 `/user/1001?tab=activity`，再进入同一匹配记录的 `/user/1001`。按路径复用，因此第二次使用原来的 UserViewModel。

| 变更项 | 第一次进入 | 第二次进入 |
| --- | --- | --- |
| UserId | 0 → 1001 | 1001 → 1001 |
| Tab | 基本资料 → activity | activity → 基本资料 |
| Draft | 无记录，保持原值 | 无记录，保持输入内容 |

第二次 Tab 的 Initial 是“基本资料”，OldValue 是“activity”。缺少键时恢复 Initial，提交失败时恢复 OldValue。即便值相等，ApplyParameters 也会调用 setter，是否发出通知由属性实现决定。使用 CommunityToolkit.Mvvm 时，UserId 变化还会触发 ActivityRoute 的关联通知，使三级链接使用新编号。

## 4. 写入和历史提交使用同一个回滚区间

以下为 ApplyParameters 的核心源码摘录。

```csharp
int index = 0;
try {
    foreach (var change in bindings) {
        index++;
        change.Property.SetValue(change.Model, change.NewValue);
    }
    // 自定义历史提交失败时也要回滚模型，缓存尚未取出。
    commitHistory();
}
catch {
    while (index > 0) {
        var change = bindings[--index];
        try { change.Property.SetValue(change.Model, change.OldValue); }
        catch (Exception error) { reportError(error); }
    }
    throw;
}
```

为什么先加 index？setter 可能先修改字段再抛异常，失败的那一项本身也必须尝试恢复。回滚从最后尝试过的属性往前走。导航管线把 History.Commit 作为 commitHistory 传入，reportError 记录恢复失败并尝试其余项。若 setter 连旧值也拒绝，框架无法保证该属性一定还原。历史实现也必须保证 Commit 失败时历史未被修改。

假设自定义历史拒绝第二次请求。Tab 先被设为“基本资料”，随后又写回“activity”。界面绑定可能观察到两次变化。不要在 setter 内直接提交订单、调用远程写接口或发起下一次导航。

## 5. 转换和读取的边界

- `GetParam<T>`、`GetQuery<T>` 和 `GetMeta<T>` 缺失时返回 fallback。`RouteBindingOptions.IsConversionError` 将 ArgumentException、FormatException、OverflowException 和 InvalidCastException 归为输入错误。手动读取返回 fallback，特性绑定默认抛出，开启容错时回到 Initial。
- `ConvertTo` 先解开可空类型，字符串输入优先使用当前路由器的自定义转换，再查内置规则。已兼容的类型直接返回，枚举解析忽略大小写，其余标量交给 InvariantCulture 下的 Convert.ChangeType。`GetState<T>` 只判断类型。
- `AddConverter<T>` 在编译时就能确定 T 和 T[]。数组按顺序逐项调用相同委托，无需运行时 MakeGenericType。内置 int、long、Guid、DateOnly、TimeOnly、TimeSpan、decimal 和 Uri。字符串数组由 GetParams 或 GetQueries 复制。
- 同一属性上的 Props 优先于特性。没有 Props 时同时标注 RouteParam 和 RouteQuery 会报错。Props 返回最终值，由应用自己处理缺失键或格式错误。
- AOT 使用 `DynamicallyAccessedMembers` 保留声明类型的公开属性。若注册的是接口，具体实现上额外声明的特性不会因为对象运行时类型不同就自动被扫描。

## 6. 实际断点

在 BindModel 查看 b.Initial 的来源，在 PrepareBindings 观察 to.Query，在 ApplyParameters 的 SetValue 处设置条件 `change.Property.Name == "Tab"`。最后在 `Commit` 观察 CurrentRoute 更新时间。直接运行 `RejectedParametersRestoreExistingModel` 和 `CustomHistoryFailureRollsBackPropsAndKeepsCurrentPage`，分别模拟 setter 失败和历史拒绝。

<!-- repository-links -->

---

**对照源码**　[RouteBindings.cs](../AvaloniaRouter/Core/RouteBindings.cs) · [RouteBindingOptions.cs](../AvaloniaRouter/Core/RouteBindingOptions.cs) · [NavigationPipeline.cs](../AvaloniaRouter/Navigation/NavigationPipeline.cs) · [RoutePage.cs](../AvaloniaRouter/Core/RoutePage.cs) · [Routes.cs](../AvaloniaRouter/Core/Routes.cs) · [UserViewModel.cs](../AvaloniaRouter.Demo/ViewModels/UserViewModel.cs) · [AdvancedControlTests.cs](../AvaloniaRouter.Tests/AdvancedControlTests.cs)

[← 06　页面创建与容器](activation.md)　[文档目录](../README.md)　[08　嵌套出口与转场 →](render.md)
