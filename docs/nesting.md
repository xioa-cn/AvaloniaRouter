# 嵌套路由

## 在 Demo 中体验三级工作台

从侧栏「多级路由」进入工作台，或在首页点击「直达第三级」打开移动端项目的任务页。路由表在 `DemoServices.RegisterWorkspace` 中通过两次 `Children` 注册。

| 层级 | 页面 | 示例路径 |
| --- | --- | --- |
| 一级 | WorkspaceView 选择项目 | /workspace |
| 二级 | ProjectView 选择标签 | /workspace/projects/101 |
| 三级 | ProjectOverviewView 编辑备注 | /workspace/projects/101 |
| 三级 | ProjectTasksView 勾选任务 | /workspace/projects/101/tasks |

在「网站改版」里填入备注，打开「任务」勾选一项，再回到「概览」查看进度。两个三级页面共用二级页面的 ProjectViewModel。切换到「移动端发布」后会看到独立的状态，后退即可取回原项目的备注和进度。这些数据只保留在当前运行实例的页面缓存中。

## 使用 ViewModel 特性声明父子关系

在子级的 `Route` 特性中指定 `Parent`，填写父级声明特性的类型。每个父页面在自己的 AXAML 中放一个 `<router:RouterView />`。生成器会把父子关系编译成嵌套的 `Children` 调用，文件顺序不影响注册。

```csharp
[Route(@"/user/:id(\d+)", Name = "User")]
[KeepAlive(CacheMode.ByPath)]
public partial class UserViewModel : ViewModelBase { }

[Route("activity", Name = "UserActivity", Parent = typeof(UserViewModel))]
public partial class UserActivityViewModel : ViewModelBase { }

[Route("logins", Name = "LoginHistory", Parent = typeof(UserActivityViewModel))]
public partial class LoginHistoryViewModel : ViewModelBase
{
    [RouteParam("id")] public int UserId { get; set; }
}
```

调用 `await router.PushAsync(Routes.LoginHistory(id: 1001))` 或直接访问 `/user/1001/activity/logins`，会依次挂载三个页面。

| 路由出口所在位置 | 显示的页面 | 当前层实际路径 |
| --- | --- | --- |
| MainWindow | UserView | /user/1001 |
| UserView | UserActivityView | /user/1001/activity |
| UserActivityView | LoginHistoryView | /user/1001/activity/logins |

子路径使用相对模板会继承父级参数。子级 `/` 和 `""` 都表示本级首页。其他以斜杠开头的绝对路径保留嵌套关系，但不拼接父路径。父级必须在同一项目内标注 `Route`，找不到父级或存在循环时生成器会报错。手工注册也可以继续递归使用 `.Children(...)`。

`CurrentRoute.Matched` 和 `CurrentRoute.MatchedPaths` 分别列出从父到子的记录和实际路径。`ByPath` 按当前层路径缓存，例如在登录记录和操作记录间切换时保留用户草稿。需要按整个地址区分状态时可使用 `ByFullPath`。

在 Demo 打开「用户 1001」，输入草稿并点击「查看活动记录」，再切换「登录记录」和「操作记录」。点击「收起记录」可回到用户详情。

## 手写三级路由

这是 Demo 工作台的核心配置。访问 /workspace 先选择项目 101。访问具体项目时直接显示该项目的概览，地址中不需要 overview 段。原有 /overview 链接仍可使用。

```csharp
routes.Map("/workspace").Component<WorkspaceView>()
    .Redirect("/workspace/projects/101")
    .Children(workspace =>
    {
        workspace.Map(@"projects/:projectId(\d+)")
            .Name("Project")
            .Controller<ProjectViewModel>()
            .Component<ProjectView>()
            .KeepAlive(CacheMode.ByPath)
            .Children(project =>
            {
                project.Map("/").Component<ProjectOverviewView>().Alias("overview");
                project.Map("tasks").Component<ProjectTasksView>();
            });
    });
```

`MainWindow` 放第一个出口。`WorkspaceView` 在项目选择区下方放第二个出口。`ProjectView` 在标签下方放第三个出口。每个父页的布局可以采用下面的结构，具体链接取决于当前项目。

```xml
<Grid RowDefinitions="Auto,*" xmlns="https://github.com/avaloniaui"
      xmlns:r="using:AvaloniaRouter">
    <StackPanel Orientation="Horizontal">
        <r:RouterLink To="/workspace/projects/101" Content="概览"/>
        <r:RouterLink To="/workspace/projects/101/tasks" Content="任务"/>
    </StackPanel>
    <r:RouterView Grid.Row="1"/>
</Grid>
```

这两个链接固定打开 101。实际项目请像 Demo 的 ProjectView 一样从模型绑定地址，以免切到项目 102 后又跳回 101。两个叶子页没有 Controller，挂到 ProjectView 后可以继承其 DataContext。给叶子加上 Controller 时，它会获得独立的 DataContext。

## 每一层都有自己的首页

顶层 `routes.Map("/")` 是应用首页。子级 `children.Map("/")` 与 `children.Map("")` 等价，直接使用父级的完整模板，不增加 URL 段，也不为默认子页增加一次历史。每一层只能声明一个默认子页。同一层同时使用两种写法会在构建或动态注册时抛出 ArgumentException。

```csharp
routes.Map("/").Component<HomeView>();
routes.Map("/team/:id").Name("Team").Component<TeamView>()
    .Children(second =>
    {
        second.Map("/").Component<DashboardView>().Children(third =>
        {
            third.Map("/").Name("Summary").Component<SummaryView>();
            third.Map("tasks").Component<TaskListView>();
        });
    });
```

打开 `/team/7` 时依次挂载 TeamView、DashboardView 和 SummaryView。三个 MatchedPaths 都是 `/team/7`，参数 id 为 7。切换到 `/team/7/tasks` 只替换最后一级，后退恢复 SummaryView。同样的规则可以递归到第四级和更深。按名称进入 Team 也会展开默认子页，CurrentRoute.Name 指向最终一层 Summary。

特性写法为 `[Route("/", Parent = typeof(TeamViewModel))]`。生成器和运行时共用 RoutePath.Combine，生成的强类型地址仍包含父模板参数。注意只有注册子记录时单独的 `/` 有此含义。直接调用 `router.PushAsync("/")` 始终前往应用根地址。

## 默认子页和无组件分组

```csharp
routes.Map("/account").Component<AccountView>()
    .Children(children =>
    {
        children.Map("").Component<SummaryView>();
        children.Map("security").Component<SecurityView>();
    });
routes.Map("/staff").Meta("RequiresAuth", true)
    .Children(children => children.Map("users").Component<UserListView>());
```

`/account` 同时匹配外框和空路径子页，地址保持原样。用 `Redirect("/account/summary")` 的做法会改变地址，并要求存在对应的子记录。`/staff/users` 的 Matched 有两项，但只有一个控件，`GetView(0)` 就是 UserListView。

调试空白页时先比较 `Matched.Count`、`MatchedPaths` 与各层 `GetView(depth)`。如果子控件已创建而界面没有它，检查父页是否真的放置了出口，以及内层是否意外 Install 了别的路由器。

<!-- repository-links -->

---

**对照源码**　[DemoServices.cs](../AvaloniaRouter.Demo/DemoServices.cs) · [ProjectView.axaml](../AvaloniaRouter.Demo/Views/ProjectView.axaml) · [UserActivityViewModel.cs](../AvaloniaRouter.Demo/ViewModels/UserActivityViewModel.cs)

[← 参数与查询](parameters.md)　[文档目录](../README.md)　[导航守卫 →](guards.md)
