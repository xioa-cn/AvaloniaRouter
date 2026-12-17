# 13　生成器与 AOT

`AvaloniaRouter.Generator` 有两个独立的增量生成器。一个把特性变成路由表和地址方法，另一个为匿名对象内层参数提供可静态追踪的读取入口。此外，历史 JSON 依赖 System.Text.Json 自己的源生成器。三者分别解决不同的裁剪问题。

## 1. RouteGenerator 如何建立树

`Initialize` 使用 ForAttributeWithMetadataName 查找标有 AvaloniaRouter.RouteAttribute 的类声明。处理目标符号时读取构造参数 path 和具名属性。若目标派生自 Avalonia.Controls.Control，它就是页面，可由 ViewModel 指定模型。否则使用目标类型作为模型，优先读取 ComponentModule，否则读取 View 或调用 FindView。

`FindView` 去掉 XxxViewModel 末尾的 Model，再尝试把命名空间中的 ViewModels 替换成 Views，找不到再按原命名空间查找。查询限定在当前程序集。找到的类型必须能作为 Avalonia 控件使用。

所有节点先进入以符号为键的字典，再根据 Parent 连接。文件先后顺序无关。WriteTree 从根递归写 Children，用原相对路径注册子记录，同时构造完整模板给 WriteFactory。遇到缺少父节点的声明先报告 AR003 并继续构建其他分支。对于不可达节点，沿 Parent 链记录访问顺序，只有重复出现的节点到当前链尾的成员才报告 AR004。依赖坏分支的普通后代不会误报循环，合法根节点仍输出注册和工厂。

## 2. 一条特性如何变成调用

以 Demo 中的 LoginHistoryViewModel 为例。下面是省略限定名、其他兄弟路由和部分元信息的生成结果示意。

```csharp
routes.Map(@"/user/:id(\d+)")
    .Controller<UserViewModel>().Component<UserView>().Name("User")
    .Preload("/user/1001").KeepAlive(CacheMode.ByPath)
    .Children(level1 =>
    {
        level1.Map("activity")
            .Controller<UserActivityViewModel>()
            .Component<UserActivityView>().Name("UserActivity")
            .Children(level2 =>
            {
                level2.Map("logins")
                    .Controller<LoginHistoryViewModel>(key: "login-history")
                    .KeyedComponent<ActivityHistoryView>("login-list")
                    .Name("LoginHistory");
            });
    });
```

Controller 的字符串键使用命名参数 key，控件键使用 KeyedComponent。生成器只生成注册描述，解析时走相同的组件工厂，必须另外注册对应服务。

`WriteFactory` 读取完整模板，生成方法的逻辑如下。父层的 id 会出现在叶子方法参数里。

```csharp
internal static RouteLocation LoginHistory(int id)
{
    var target = new RouteLocation { Name = "LoginHistory" };
    target.Params["id"] = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
    return target;
}
```

必填参数排列在可选参数前。单段约束恰好写为 `\d+` 时使用 int，其他普通段使用 string。可选参数用可空类型和默认 null。存在重复段时还会生成数组重载，数组形式的星号段可传空数组。重复段需要保留元素内部的斜杠时选数组重载。

## 3. 为什么匿名对象还需要另一个生成器

```csharp
await router.Push(new
{
    name = "User",
    @params = new { id = 42 },
    query = new { tab = "activity" }
});
```

泛型 T 能保留外层匿名类型的公开属性。但用 PropertyInfo.GetValue 取出内层对象时，静态类型已变成 object。单靠外层标注无法让裁剪器知道内层实际有哪些属性。

`RouteValuesGenerator.Samples` 使用与运行时共享的 AddressFields.Normalize 识别匿名对象的 Params 和 Query，支持任意大小写组合，提取内部匿名类型的属性名称、类型与顺序。对于可在程序集顶层引用的类型，生成默认值样本并去重。以下是 `RouteValues.g.cs` 中模块初始化逻辑的示意。

```csharp
NavigationExtensions.RegisterRouteValues(new { id = default(int) });
NavigationExtensions.RegisterRouteValues(new { tab = default(string)! });
```

同一程序集内，属性名称、类型和顺序一致的匿名对象共享类型。样本不用执行业务表达式。泛型 RegisterRouteValues 保存 Type 到读取委托的映射；运行时 ReadValues 根据实际类型选择读取器。缓存保存读取方式，避免长期持有目标实例或窗口。

内外层属性读取器都使用弱类型键，允许插件卸载后回收这些类型。私有嵌套类型、方法泛型参数或文件局部类型无法从生成文件安全引用时，使用 RouteLocation 的字典，或用 PushNamedAsync 直接传带静态类型的参数。不要先把匿名目标转成 object。

## 4. 运行时仍然使用哪些反射

| 位置 | 运行时行为 | 如何保留需要的成员 |
| --- | --- | --- |
| DefaultComponentFactory | 按 Type 调用构造函数 | PublicConstructors 标注沿构建器和记录传递 |
| RouteBindings.BindModel | 读取公开属性及特性 | Controller 和子模型保留 PublicProperties |
| ApplyParameters | PropertyInfo.SetValue | 使用登记时捕获的属性描述 |
| Props | 分析直接属性访问表达式 | 提取 MemberExpression，不调用 Compile |
| MemoryHistory | 序列化 HistorySnapshot | HistoryJsonContext.Default.HistorySnapshot |

Native AOT 仍允许满足裁剪要求的反射。额外容器、转换器和自定义工厂也必须能在发布后工作。仅通过 Debug 构建不能证明所有反射目标都保留。最终用原生程序跑 SmokeTest。

## 5. 编译诊断表

| 编号 | 原因 | 优先检查 |
| --- | --- | --- |
| AR001 | 名称重复、无效或与生成成员冲突 | Name 是否唯一，避开 Routes 和 MapGenerated |
| AR002 | 视图与模型配对无效 | 命名空间、Control 继承关系、View 或 ViewModel 所在位置 |
| AR003 | 找不到 Parent 对应记录 | 父类型是否在同一项目标记 Route |
| AR004 | 父级循环 | 从子到父逐个检查是否回到自身 |
| AR005 | 无模型的控件指定 ControllerKey | 指定 ViewModel 或移动特性到模型 |
| AR006 | 匿名导航地址外层出现未知或重复字段 | 检查 Name、Path、Params、Query、Hash、State、Force 的拼写 |

`CheckAddress` 通过 Roslyn 语义模型确认调用绑定到了本库的 Push、Replace、PushAsync、ReplaceAsync 或 Resolve 扩展方法，再读取匿名类型的属性。`new { Path = "/list", Querry = 1 }` 在编译时直接报错。只检查外层协议，内部业务参数名仍由具体路由决定。需要编译期检查必填参数时使用生成的 Routes 方法。

若编译成功却没有地址方法，检查分析器引用、命名空间和程序集边界。`Routes.g.cs` 与 `RouteValues.g.cs` 只在有对应输入时生成。参照 `GeneratedRoutesSupportConventionExplicitAndViewOnly`、`GeneratedAndNestedPreloadsRespectParametersAndGuards` 与 Demo 的原生启动检查。

<!-- repository-links -->

---

**对照源码**　[RouteValuesGenerator.cs](../AvaloniaRouter.Generator/RouteValuesGenerator.cs) · [RouteGenerator.cs](../AvaloniaRouter.Generator/RouteGenerator.cs) · [ObjectNavigation.cs](../AvaloniaRouter/Extensions/ObjectNavigation.cs) · [GeneratedRoutes.cs](../AvaloniaRouter.Tests/GeneratedRoutes.cs)

[← 12　动态路由与并发](mutation.md)　[文档目录](../README.md)　[跟踪三级导航 →](trace.md)
