# 导航与历史

在窗口构造完成后调用 `router.Install(window)`。窗口下的 RouterView、RouterLink 和 `this.UseRouter()` 都会获取这个实例。需要独立的局部导航时，可以在局部控件上安装路由器。若窗口模型已有 Router 属性，也可在 XAML 中绑定 `r:Router.Instance="{Binding Router}"`。每个根节点选择一种安装方式即可。安装本身不跳转，也不接管路由器的释放。

以下假设已注册 `/home`、`/search` 和名为 User 的 `/user/:id`，并已引用分析器。

```csharp
router.Install(window);
await router.Push("/home");
await router.Push(new { Name = "User", Params = new { id = 100 } });
await router.Push(new { path = "/search", query = new { keyword = "vue" } });
await router.Replace(new { Path = "/search", Query = new { keyword = "avalonia" } });
await router.Back();     // 返回 /user/100，已被替换的搜索记录不会恢复
await router.Forward();  // 前进到 /search?keyword=avalonia
await router.Go(-2);     // 后退两步，回到 /home
```

在 Demo 的「查询参数与历史」中可以直接比较追加和替换。简写与 `PushAsync`、`ReplaceAsync`、`BackAsync`、`ForwardAsync`、`GoAsync` 返回相同的 `Task<NavigationResult>`。越界时返回 `OutOfRange` 并保留游标。替换只覆盖当前项，更早的历史仍可回退。

- 地址字段支持 `Name`、`Params`、`Path`、`Query`、`Hash` 和 `State`。也可使用小写，如 `new { name = "User", @params = new { id = 100 } }`。C# 关键字 `params` 需要加 `@`。路由名和参数键区分大小写。
- **嵌套匿名参数**依赖写出该对象的项目中运行的生成器。使用 NuGet 包时自动启用，直接引用仓库源码时使用下方 ProjectReference。它为编译时可见的匿名参数属性生成注册代码，Native AOT 不需要动态编译。对于泛型方法中的未知类型或私有类型，使用字符串字典或 `await router.PushNamedAsync("User", new { id = 100 })`。普通路径、`RouteLocation` 和 `PushNamedAsync` 无需生成器。

```xml
<ProjectReference Include="..\AvaloniaRouter.Generator\AvaloniaRouter.Generator.csproj"
                  OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
```

## 选择传值位置

| 值 | 推荐位置 | 可见性与生命周期 |
| --- | --- | --- |
| 用户编号 42 | 路径参数 id | 决定资源地址，可参与按路径缓存 |
| 筛选词、当前页码 | Query | 能从链接恢复，可出现多个同名值 |
| 需要定位的区块 | Hash | 随地址保存，页面自行决定是否滚动 |
| 发起方提供的内存对象 | State | 随当前历史项保留，显式指定编码器后可以保存 |
| 权限标记、标题 | 记录的 Meta | 由注册者指定，在匹配链上合并 |

```csharp
var target = new RouteLocation
{
    Name = "User",
    Params = { ["id"] = "42" },
    Query = { ["tab"] = "settings" },
    Hash = "notifications",
    State = new OpenSource("contacts")
};
var resolved = router.Resolve(target);
// resolved.FullPath 为 /user/42?tab=settings#notifications
var result = await router.PushAsync(target);
if (result.Succeeded)
{
    var origin = result.Route.GetState<OpenSource>()?.Section;
}
```

其中 `OpenSource` 是你自己声明的 `public sealed record OpenSource(string Section);`。State 可以是任意对象，历史持有它的引用。避免传入控件、窗口或大对象。可恢复的业务信息应保存在合适的持久化层。

## 跳转前预览，跳转后检查

`Resolve` 适合生成菜单提示、检查参数和预览地址。它不检查权限，不等待异步守卫，也不跟随重定向。真正跳转后以 `result.Status` 判断这一次请求的结果，以 `router.CurrentRoute` 读取现在的界面。

```csharp
var result = await router.PushNamedAsync("User", new { id = 42 });
switch (result.Status)
{
    case NavigationStatus.Success:
    case NavigationStatus.Duplicate:
        break;
    case NavigationStatus.Cancelled:
    case NavigationStatus.Superseded:
        return;
    default:
        Console.WriteLine(result.Error?.Message ?? result.Status.ToString());
        break;
}
```

`Push` 适合用户主动打开新页面。搜索框每次输入都想更新地址时可以在防抖后 `Replace`，保留进入搜索页之前的返回位置。浏览历史时优先用 `Back` 和 `Forward`。手动 Push 旧地址会创建新的历史项。

## 只用 AXAML 发起导航

```xml
<StackPanel xmlns="https://github.com/avaloniaui"
            xmlns:r="using:AvaloniaRouter">
    <r:RouterLink To="/home" Replace="True" Content="返回首页"/>
    <Button r:Router.To="/search?keyword=vue" Content="搜索"/>
    <Button Command="{Binding Router.PushCommand}"
            CommandParameter="/user/42" Content="打开详情"/>
</StackPanel>
```

最后一个按钮假设父级 DataContext 暴露 `IRouter Router` 且已声明相应 x:DataType。附加属性 `Router.To` 处理 Button 和 MenuItem 的点击，只接收字符串。RouterLink.To 和 PushCommand 支持字符串和 RouteLocation。一个按钮选择一种触发方式，避免一次点击发出两次导航。

## 安装桌面行为

```csharp
// 在窗口构造函数中调用，返回的绑定随窗口关闭解除。
var desktop = router.InstallDesktop(this, new DesktopNavigationOptions {
    WindowTitle = route => (route.Meta.Title ?? "首页") + " · 项目管理",
    DefaultFocus = page => page.GetVisualDescendants()
        .OfType<TextBox>().FirstOrDefault(input => input.Name == "SearchBox")
});
Closed += (_, _) => desktop.Dispose();
```

示例需要 Avalonia.VisualTree 与 System.Linq。`InstallDesktop` 内部已经安装路由器。只需要向逻辑树下发实例时可以继续使用 Install。默认启用 Alt+←、Alt+→ 和鼠标前进后退键，只有来源控件属于本区域且历史允许移动时才接管事件。TextBox、NumericUpDown、AutoCompleteBox 及模板后代默认保留编辑快捷键。`KeyboardShortcuts` 和 `MouseShortcuts` 分别控制键盘与鼠标，`Shortcuts = false` 关闭全部。`ShortcutFilter = e => e.Source is Button` 只允许按钮上的快捷键，该委托会替代默认输入控件判断。标题使用 Meta.Title，未提供时恢复原值。WindowTitle 为 null 时不设置标题。

## 滚动、焦点和锚点

将长列表放进 ScrollViewer，给可恢复焦点的输入框和锚点控件设置稳定且唯一的 x:Name。访问 `/report#Totals` 时，在当前页面查找名为 Totals 的已实例化控件，调用 BringIntoView。虚拟化列表尚未生成的项目需要业务代码先加载并调用 ScrollIntoView。

进入新地址后等待 DispatcherPriority.Loaded 再操作控件。新页面用 DefaultFocus 选择默认元素，历史跳转优先恢复具名焦点。临近离开时记录滚动偏移，后退、前进依据历史槽位恢复，同一 URL 的两次访问可以保存不同位置。已有偏移优先于锚点。位置会跟随历史快照保存。加载后按区域、嵌套出口路径、控件类型、名称和同名序号配对。建议给滚动区域和焦点控件设置稳定的 x:Name。动态布局可自定义 ScrollBehavior。

```csharp
var behavior = new DesktopNavigationOptions {
    ScrollBehavior = (route, viewer, saved) =>
    {
        if (viewer.Name == "ListScroll")
            viewer.Offset = saved ?? default;
    }
};
```

ScrollBehavior 会替代默认的偏移恢复和锚点处理。RestoreScroll 为 false 时禁用整套滚动处理，RestoreFocus 为 false 时跳过历史焦点恢复。绑定区域内的菜单、侧栏、嵌套及命名出口均可参与恢复。独立安装了其他路由器的区域和正在退场的旧页会跳过。Demo 主窗口使用这些行为，并保留原有 Ctrl+K 搜索快捷键。

## 普通按钮、相对地址和自定义激活

```csharp
Router.SetTo(openButton, new RouteLocation {
    Name = "User", Params = { ["id"] = "100" }
});
using var tab = router.UseLink("../overview?tab=info",
    (current, target) => current.Path == target.Path &&
        current.GetQuery<string>("tab") == target.GetQuery<string>("tab"));
```

Router.To 接受路径字符串或 RouteLocation，可用编译绑定传入 VM 生成的命名地址。相对路径继续以当前地址所在目录为基准。RouterLink.ActiveRule 可接收同样的委托，覆盖 IsActive，精确匹配与完整地址判断保持独立。

<!-- repository-links -->

---

**对照源码**　[DesktopNavigation.cs](../AvaloniaRouter/Controls/DesktopNavigation.cs) · [NavigationShortcuts.cs](../AvaloniaRouter/Extensions/NavigationShortcuts.cs)

[← 依赖注入](di.md)　[文档目录](../README.md)　[路径匹配 →](matching.md)
