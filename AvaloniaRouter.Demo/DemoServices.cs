using AvaloniaRouter.Demo.ViewModels;
using AvaloniaRouter.Demo.Models;
using AvaloniaRouter.Demo.Views;
using AvaloniaRouter.Generated;
using Microsoft.Extensions.DependencyInjection;

namespace AvaloniaRouter.Demo;

/// <summary>集中注册应用服务和路由，桌面入口、无界面测试和原生发布共用这套配置。</summary>
public static class DemoServices {
    /// <summary>构建根容器。每个窗口应从独立的异步作用域解析 MainWindow。</summary>
    public static ServiceProvider BuildProvider() {
        var services = new ServiceCollection();
        services.AddScoped<MainWindow>();
        services.AddScoped<MainViewModel>();
        services.AddTransient<GuideView>();
        services.AddTransient<GuideViewModel>();
        services.AddAvaloniaRouter(ConfigureRoutes, requireRegistration: true);

        // 每次创建页面都向容器取新实例。同一路径是否复用由路由缓存决定。
        services.AddTransient<HomeView>();
        services.AddTransient<HomeViewModel>();
        // 出口名和服务键各自独立。主页面仍使用普通注册，摘要出口按键解析。
        services.AddKeyedTransient<HomeSummaryView>("summary-card");
        services.AddKeyedTransient<HomeSummaryViewModel>("summary-model");
        services.AddTransient<WorkspaceShortcutViewModel>();
        services.AddTransient<UserShortcutViewModel>();

        // 源生成器负责生成路由表，页面及控制器的构造仍交给容器。
        services.AddTransient<SearchView>();
        services.AddTransient<SearchViewModel>();
        services.AddTransient<UserView>();
        services.AddTransient<UserViewModel>();
        services.AddTransient<UserActivityView>();
        services.AddTransient<UserActivityViewModel>();
        services.AddTransient<ActivityHistoryView>();
        // 登录记录按键解析，操作记录使用同一种页面的无键注册。
        services.AddKeyedTransient<ActivityHistoryView>("login-list");
        services.AddKeyedTransient<LoginHistoryViewModel>("login-history");
        services.AddTransient<ChangeHistoryViewModel>();

        services.AddTransient<WorkspaceView>();
        services.AddTransient<ProjectView>();
        services.AddTransient<ProjectViewModel>();
        services.AddTransient<ProjectOverviewView>();
        services.AddTransient<ProjectTasksView>();
        services.AddTransient<SettingsView>();
        services.AddTransient<GeneralView>();
        services.AddTransient<AdminView>();
        services.AddTransient<MissingView>();
        return services.BuildServiceProvider(new ServiceProviderOptions
            { ValidateScopes = true, ValidateOnBuild = true });
    }

    /// <summary>每个窗口单独构建路由表，动态增删路由不会影响其他窗口。</summary>
    /// <param name="routes">当前窗口的路由表构建器。</param>
    private static void ConfigureRoutes(RouteBuilder routes) {
        routes.Redirect("/", "/home");
        // 每章独享一条路由，后退、前进及当前链接状态与交互示例共用同一个路由器。
        foreach (var topic in GuideBook.Chapters)
            routes.Map(topic.Path).Controller<GuideViewModel>().Component<GuideView>()
                .Name("Guide_" + topic.Slug).Title(topic.Title);
        // 一个页面同时组合多个 VM。首页的两个功能区分别接收查询参数和命令。
        routes.Map("/home").Controller<HomeViewModel>().Component<HomeView>()
            .AssignChildController<WorkspaceShortcutViewModel>((home, projects) => home.Projects = projects)
            .AssignChildController<UserShortcutViewModel>((home, users) => home.Users = users)
            .Outlet("summary", outlet => outlet.Controller<HomeSummaryViewModel>(key: "summary-model")
                .KeyedComponent<HomeSummaryView>("summary-card")
                .Props(vm => vm.Summary, route =>
                    $"当前入口   用户 {route.GetQuery("user", 1001)}  ·  项目 {route.GetQuery("project", 102)}"))
            .Name("Home").Title("路由概览").Alias("/start");
        routes.MapGenerated();
        RegisterWorkspace(routes);
        // 沿用窗口的 MainViewModel，设置页与侧栏共享 AllowAdmin。
        routes.Map("/settings").Component<SettingsView>().Title("设置").Children(children => {
            children.Redirect("", "/settings/general");
            children.Map("general").Component<GeneralView>().Title("常规设置").Preload();
            children.Map("admin").Component<AdminView>().Title("权限管理").Lazy().Meta("RequiresAuth", true);
        });
        routes.Map("/:pathMatch(.*)*").Component<MissingView>().Title("找不到页面");
    }

    /// <summary>演示三级路由。工作台和项目详情各有一个 RouterView，最内层显示概览或任务。</summary>
    /// <param name="routes">主窗口共用的路由表构建器。</param>
    private static void RegisterWorkspace(RouteBuilder routes) {
        // 一级入口默认打开第一个项目。只有地址恰好匹配本层时才会重定向。
        routes.Map("/workspace").Component<WorkspaceView>().Redirect("/workspace/projects/101/overview")
            .Name("Workspace").Title("多级路由").Children(workspace => {
                // 二级页面按项目缓存。更换项目时，草稿和任务状态相互独立。
                workspace.Map(@"projects/:projectId(\d+)").Controller<ProjectViewModel>().Component<ProjectView>()
                    .Redirect("/workspace/projects/:projectId/overview")
                    .Name("Project").Title("项目详情").KeepAlive(CacheMode.ByPath).Children(project => {
                        // 三级页面沿用二级页面的 ProjectViewModel，切换时仅替换内层出口。
                        project.Map("overview").Component<ProjectOverviewView>().Name("ProjectOverview").Title("项目概览");
                        project.Map("tasks").Component<ProjectTasksView>().Name("ProjectTasks").Title("项目任务");
                    });
            });
    }
}
