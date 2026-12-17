# 04　地址解析与反向生成

本章沿 `Extensions/NavigationShortcuts.cs`、`Extensions/ObjectNavigation.cs`、`Extensions/NavigationExtensions.cs`、`Matching/RouteMatcher.cs` 和 `Core/Routes.cs` 追踪一个复合地址。下面假设名为 Files 的记录路径是 `/files/:parts+`。

```csharp
var to = router.Resolve(new
{
    name = "Files",
    @params = new { parts = new[] { "a/b", "c" } },
    query = new { tag = new[] { "C#", "A B" }, page = 2 },
    hash = "line-8"
});
```

## 1. 将调用形式归一到 RouteLocation

路径字符串可以隐式转换成 RouteLocation。Push、Replace 简写和对象扩展调用 ToLocation。若输入已是 RouteLocation 就直接返回。对于匿名对象，读取静态类型 T 的公开实例属性，`AddressFields.Normalize` 按 OrdinalIgnoreCase 统一字段名。每种外层类型只缓存属性描述，不保存输入实例。出现未知字段或大小写重复的名称会抛 ArgumentException。引用生成器时，常用匿名地址的外层字段错误可提前通过 AR006 发现。

`ReadValues` 优先处理字典和字符串键值对，再查生成器登记的读取器。`Values.Set` 把非字符串 IEnumerable 拆成数组，标量使用 InvariantCulture 转换。字典与匿名属性中的 null 项被跳过。这里得到的中间值大致如下。

```text
Name                   Files
ParamArrays["parts"]   ["a/b", "c"]
QueryArrays["tag"]     ["C#", "A B"]
Query["page"]          "2"
Hash                   line-8
```

数组和标量分开保存，后续合并查询时先写标量再写数组。调用代码里 tag 在 page 之前，本例生成的查询仍会先出现 page。若外部系统要求特定顺序，请提供成对的 ParseQuery 与 StringifyQuery。

## 2. 按名称反向生成路径

`Resolve` 先判断 Name，存在时选择该名称对应的主 Pattern 并调用 Build。普通导航即使同时设置 Path，命名结果仍有优先权。通过 RouteLocation.FromHistory 创建的历史项使用完整地址匹配，并按保存的最近具名记录及其后匿名子页的模板链筛选候选。默认子页每层都参与比较，具体示例见[历史游标与持久化](history.md)。如果显式传入非空 Path 且没有 Name，Params 不会替你替换字符串中的占位符。

`Pattern.Build` 按模板段读取 ParamArrays 或 Params。非重复参数不能接收数组。重复参数如果传入字符串就先按斜杠拆分，传入数组则直接保留边界。每个元素分别调用 `Uri.EscapeDataString`，然后用真正的斜杠连接。

```text
输入 ["a/b", "c"]   → /files/a%2Fb/c   → GetParams("parts") = ["a/b", "c"]
输入 "a/b/c"        → /files/a/b/c     → GetParams("parts") = ["a", "b", "c"]
两者 Params["parts"] 都会得到 "a/b/c"
```

缺少必填参数时，Build 会尝试从当前快照按同名键继承。仍然缺失就抛 ArgumentException。可选参数在显式命名新目标时通常省略，属于父模板的可选段允许继承。只传 Params 更新当前记录时，会根据当前记录找到主模板，并对其余参数尝试沿用当前值。

## 3. 合并路径、查询和片段

先按第一个 `#` 分片段，再按第一个 `?` 分路径与查询。Hash 属性优先于原地址中的片段，非空值缺少井号会自动补上。ParseQuery 接收不带问号的查询。默认编解码器按 `&` 拆项，只在第一个等号分开键和值；先把加号换成空格再 URI 解码，字面加号应写 `%2B`。

| 当前 /list?q=one#old 下的新输入 | 结果 | 原因 |
| --- | --- | --- |
| `new { Hash = "top" }` | /list?q=one#top | 保留当前路径和查询 |
| `new { Query = new { p = 2 } }` | /list?p=2 | 替换整组查询，原锚点丢弃 |
| `new RouteLocation { Query = new() }` | /list | 显式标记查询为空 |
| `"/list?q=two&q=three"` | /list?q=two&q=three | 单值读取取 three |
| `new { Path = "/list?a=1", Query = new { b = 2 } }` | /list?a=1&b=2 | 先解析路径内查询，再覆盖显式键 |

`Query` 的 init 访问器会记录“传入了查询”。集合初始化器 `Query = { ... }` 直接写字典，非空也会被识别。要主动清空，赋一个新空字典。普通部分更新不会自动继承 State。只改查询和片段且原记录仍在表中时，会优先保留原来选中的末层记录。

## 4. 匹配和输出快照

候选模式匹配成功后才解码路径参数。重复参数在解码前按斜杠拆开。RouteContext 把参数以只读字典暴露，把多值查询投影到最后一个值，并在内部保存完整数组。GetParams 和 GetQueries 返回副本。Meta 从父到子覆盖同名键，保存的是一次合并结果，嵌套对象没有深复制。

```text
Path      /files/a%2Fb/c
FullPath  /files/a%2Fb/c?page=2&tag=C%23&tag=A%20B#line-8
Hash      #line-8
Query     page → "2", tag → "A B"
```

`Resolve` 到此返回。实际导航和预加载还会调用 `RouteMatcher.Redirect`。只检查末层记录，同一记录只允许配置一种目标。字符串模板中的参数会逐项编码替换；命名重定向会继承未明确覆盖的参数。相对重定向按来源的目录处理。未覆盖的查询、Hash 和 State 有专门的继承逻辑。

## 5. 确认错误分支

未知名称和无匹配路径抛 KeyNotFoundException。必填参数不存在或标量位置传入数组抛 ArgumentException。若生成的路径违反了命名模板的约束，不会回退到兜底页。进入导航事务后，Resolve 的 KeyNotFoundException 会被映射成 NotFound。匿名对象转换可能更早失败。

可对照 `AdvancedNavigationTests.RepeatedParametersPreserveBoundariesAndRoundTripThroughHistory`、`PartialTargetsKeepNamedMatchAndForceSurvivesRedirect` 与 `NavigationApiTests.cs` 中的对象导航测试。

<!-- repository-links -->

---

**对照源码**　[ObjectNavigation.cs](../AvaloniaRouter/Extensions/ObjectNavigation.cs) · [RouteMatcher.cs](../AvaloniaRouter/Matching/RouteMatcher.cs) · [RouteQueryCodec.cs](../AvaloniaRouter/Matching/RouteQueryCodec.cs) · [Routes.cs](../AvaloniaRouter/Core/Routes.cs) · [AdvancedNavigationTests.cs](../AvaloniaRouter.Tests/AdvancedNavigationTests.cs)

[← 03　模板编译与匹配排序](patterns.md)　[文档目录](../README.md)　[05　导航事务与守卫 →](pipeline.md)
