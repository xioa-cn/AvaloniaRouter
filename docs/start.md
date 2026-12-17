# 快速开始

完成本章后，你会有一个可运行的双页窗口。点“用户 42”进入详情，切到用户 43 后界面跟着更新，再后退回到 42。这个例子只依赖核心库，不需要生成器、DI 或额外的 MVVM 包。

## 1. 准备一个 Avalonia 12 桌面应用

在本仓库根目录旁的现有桌面应用中使用时，按实际位置修改引用路径。下文假定在仓库根目录中有一个名为 `Reader` 的应用目录，它和 `AvaloniaRouter` 目录同级。用 Avalonia 12.1.6 的普通桌面模板，目标选 `net10.0`，保留模板的 Program、App 和主题。若模板把窗口放在 Views 下，请同步调整命名空间和 App 创建窗口的代码。

在 Reader.csproj 的 Project 节点里加入以下引用。所有示例文件使用 `Reader` 命名空间，使用编译绑定。

```xml
<ItemGroup>
    <ProjectReference Include="../AvaloniaRouter/AvaloniaRouter.csproj" />
</ItemGroup>
```

## 2. 创建首页 HomeView

先写 `HomeView.axaml`。页面只发起导航，直接使用继承到的路由器。

```xml
<UserControl xmlns="https://github.com/avaloniaui"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
             xmlns:r="using:AvaloniaRouter"
             x:Class="Reader.HomeView">
    <StackPanel Spacing="12">
        <TextBlock Text="首页" FontSize="24"/>
        <r:RouterLink To="/user/42?tab=activity" Content="用户 42"/>
    </StackPanel>
</UserControl>
```

`HomeView.axaml.cs` 只负责加载视图。不要在构造函数里再创建一个 Router。

```csharp
using Avalonia.Controls;

namespace Reader;

public partial class HomeView : UserControl
{
    public HomeView() => InitializeComponent();
}
```

## 3. 创建接收参数的 UserViewModel.cs

`id` 来自路径，`tab` 来自查询串。使用显式属性通知可以看清数据从哪一步进入界面。没有 tab 时应显示“资料”。

```csharp
using System.ComponentModel;
using AvaloniaRouter;

namespace Reader;

public sealed class UserViewModel : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    private int _id;
    private string _tab = "资料";

    [RouteParam("id")]
    public int UserId
    {
        get => _id;
        set
        {
            if (_id == value) return;
            _id = value;
            PropertyChanged?.Invoke(this, new(nameof(UserId)));
        }
    }

    [RouteQuery("tab")]
    public string Tab
    {
        get => _tab;
        set
        {
            if (_tab == value) return;
            _tab = value;
            PropertyChanged?.Invoke(this, new(nameof(Tab)));
        }
    }
}
```

## 4. 创建详情页

在 `UserView.axaml` 声明编译绑定所需的类型。`x:DataType` 告诉编译器检查哪些成员。运行时的 `DataContext` 由路由器设为本次解析出的 UserViewModel。

```xml
<UserControl xmlns="https://github.com/avaloniaui"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
             xmlns:r="using:AvaloniaRouter"
             xmlns:vm="using:Reader"
             x:Class="Reader.UserView" x:DataType="vm:UserViewModel"
             x:CompileBindings="True">
    <StackPanel Spacing="10">
        <TextBlock Text="{Binding UserId, StringFormat='用户 {0}'}"/>
        <TextBlock Text="{Binding Tab}"/>
        <r:RouterLink To="/user/43" Content="切到用户 43"/>
    </StackPanel>
</UserControl>
```

新建 `UserView.axaml.cs`。不要在这里覆盖 DataContext。

```csharp
using Avalonia.Controls;

namespace Reader;

public partial class UserView : UserControl
{
    public UserView() => InitializeComponent();
}
```

## 5. 放置出口和历史按钮

`MainWindow.axaml` 的工具栏始终存在，只有第二行的 `RouterView` 内容会变化。后退和前进按钮绑定到窗口的 IRouter。页面有自己的 DataContext，两者互不覆盖。

```xml
<Window xmlns="https://github.com/avaloniaui"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        xmlns:r="using:AvaloniaRouter"
        x:Class="Reader.MainWindow" x:DataType="r:IRouter"
        x:CompileBindings="True" Width="560" Height="360">
    <Grid RowDefinitions="Auto,*" Margin="24" RowSpacing="24">
        <StackPanel Orientation="Horizontal" Spacing="12">
            <r:RouterLink To="/home" Content="首页"/>
            <Button Command="{Binding BackCommand}" Content="后退"/>
            <Button Command="{Binding ForwardCommand}" Content="前进"/>
        </StackPanel>
        <r:RouterView Grid.Row="1"/>
    </Grid>
</Window>
```

## 6. 在 MainWindow.axaml.cs 配置并启动

```csharp
using Avalonia.Controls;
using AvaloniaRouter;

namespace Reader;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        var router = Router.Create(routes =>
        {
            routes.Map("/home").Component<HomeView>();
            routes.Map(@"/user/:id(\d+)")
                .Controller<UserViewModel>()
                .Component<UserView>()
                .Name("User");
        });

        DataContext = router;
        router.Install(this);
        Opened += async (_, _) =>
        {
            var result = await router.Replace("/home");
            if (!result.Succeeded)
                Title = result.Error?.Message ?? result.Status.ToString();
        };
        Closed += async (_, _) => await router.DisposeAsync();
    }
}
```

`DataContext = router` 只用来绑定示例工具栏。已有 MainViewModel 时保留它并绑定 `Router.BackCommand` 等属性即可。`Install` 设置可继承的附加属性。`Replace` 发起首次导航。三个操作各有独立用途。

## 7. 按顺序验证

在仓库根目录执行 `dotnet run --project Reader`。在 MainWindow 构造函数和 UserId 的 setter 下断点，按这个顺序操作。

| 动作 | 应当看到 | 原因 |
| --- | --- | --- |
| 窗口打开 | 首页，后退不可用 | 首次 Replace 在空历史中插入第一项 |
| 点击用户 42 | 用户 42，activity | 解析出 id 和 tab，首次创建详情页 |
| 切到用户 43 | 用户 43，资料 | 对同一记录原地更新，缺失的 tab 回到初始值 |
| 点击后退 | 用户 42，activity | 历史向前一个位置移动并重新绑定 |
| 点击首页 | 首页，前进不可用 | Push 截断原来的前进分支 |

第一次收到 UserId 时，VM 已构造并交给 View，但当前路由仍可能是上一页。需要在提交完成后加载详情，可实现 `IRouteEnter` 和 `IRouteUpdate`。把注册末尾改成 `.KeepAlive(CacheMode.ByPath)` 再试，42 和 43 将各有自己的实例。对比两次的构造函数命中次数，就能理解缓存键如何决定复用。

<!-- repository-links -->

---

**对照源码**　[MainWindow.axaml.cs](../AvaloniaRouter.Demo/Views/MainWindow.axaml.cs) · [MainWindow.axaml](../AvaloniaRouter.Demo/Views/MainWindow.axaml)

[文档目录](../README.md)　[注册页面与控制器 →](registration.md)
