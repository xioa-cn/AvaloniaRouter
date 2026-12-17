using Microsoft.Extensions.DependencyInjection;
using System.Threading.Tasks;
using AvaloniaRouter.Demo.ViewModels;
using AvaloniaRouter.Demo.Views;
using AvaloniaRouter.Generated;

namespace AvaloniaRouter.Demo;

/// <summary>在真正发布的原生程序中验证裁剪后的控件、生成路由和参数绑定。</summary>
internal static class SmokeTest
{
    private readonly record struct ProductCode(string Value);

    public static async Task<int> RunAsync()
    {
        // 在原生程序中覆盖内置时间转换和自定义值类型数组，确认无需动态构造泛型。
        await using (var probe = Router.Create(new RouterOptions {
            Routes = [new RouteRecord { Path = "/report/:day" }],
            Binding = new RouteBindingOptions().AddConverter(text => new ProductCode(text))
        })) {
            var target = probe.Resolve(new { PATH = "/report/2026-12-17", QuErY = new { code = new[] { "A", "B" } } });
            if (target.GetParam<System.DateOnly>("day") != new System.DateOnly(2026, 12, 17) ||
                target.GetQuery<ProductCode[]>("code") is not [{ Value: "A" }, { Value: "B" }] ||
                target.Matched[0] != probe.GetRoutes()[0]) return 37;
        }
        // 验证 AOT 源生成的 JSON 元数据能往返保存匿名子页链，恢复时仍命中同名祖先。
        var historyRoutes = new RouteBuilder();
        historyRoutes.Map("/same").Name("first").Children(c => c.Map("").Children(p => p.Map("/")));
        historyRoutes.Map("/same").Name("second").Children(c => c.Map("").Children(p => p.Map("/")));
        var historyOptions = new RouterOptions { Routes = historyRoutes.Build() };
        await using (var probe = Router.Create(historyOptions)) {
            if (!(await probe.PushAsync(new RouteLocation { Name = "second" })).Succeeded) return 39;
            using var data = new System.IO.MemoryStream();
            await probe.History.SaveAsync(data);
            data.Position = 0;
            historyOptions.History = await MemoryHistory.LoadAsync(data);
        }
        await using (var restored = Router.Create(historyOptions)) {
            var resumed = await restored.ResumeAsync("/");
            if (!resumed.Succeeded || resumed.Route.Name != null || resumed.Route.Matched.Count != 3 ||
                resumed.Route.Matched[0].Name != "second" || resumed.Route.RedirectedFrom != null) return 40;
        }
        // 验证独立区域的键、页面作用域和服务解析均能在裁剪后工作。
        var services = new ServiceCollection();
        services.AddTransient<Avalonia.Controls.Border>();
        services.AddKeyedAvaloniaRouter("probe", b => b.Map("/").Component<Avalonia.Controls.Border>(),
            createPageScope: true);
        await using (var app = services.BuildServiceProvider())
        await using (var region = await app.CreateRouterScopeAsync("probe")) {
            if (!(await region.Router.ResumeAsync("/")).Succeeded || region.Router.GetView() == null) return 38;
        }
        await using var provider = DemoServices.BuildProvider();
        await using var scope = provider.CreateAsyncScope();
        var model = scope.ServiceProvider.GetRequiredService<MainViewModel>();
        var router = model.Router;
        var window = scope.ServiceProvider.GetRequiredService<MainWindow>();
        if (Router.GetInstance(window) != router) return 23;
        await model.InitializeAsync();
        await router.IsReadyAsync();
        if (router.GetView(outlet: "summary")?.DataContext is not HomeSummaryViewModel summary ||
            !summary.Summary.Contains("1001")) return 31;
        if (router.GetView() is not HomeView) return 1;
        if (router.GetView()?.DataContext is not HomeViewModel { Users.UserId: 1001, Projects.ProjectId: 102 }) return 21;
        if (!router.Cache.Contains("/user/1001") || !router.Cache.Contains("/settings") ||
            router.Cache.Contains("/settings/admin") || router.History.Count != 1) return 20;
        if (!(await router.PushAsync(Routes.User(1001))).Succeeded) return 2;
        var user = router.GetView();
        if (user?.DataContext is not UserViewModel { UserId: 1001 }) return 3;
        if (!(await router.Push(new { name = "User", @params = new { id = 1002 }, query = new { tab = "活动" } })).Succeeded) return 4;
        if (router.GetView()?.DataContext is not UserViewModel { UserId: 1002, Tab: "活动" }) return 5;
        if (router.GetView() == user) return 9;
        if (!(await router.PushAsync("/settings")).Succeeded || router.CurrentRoute.Path != "/settings" || router.GetView(1) is not GeneralView) return 6;
        if ((await router.PushAsync("/settings/admin")).Status != NavigationStatus.Cancelled) return 7;
        if (!(await router.Go(-2)).Succeeded || router.GetView() != user) return 8;
        using var stream = new System.IO.MemoryStream();
        await router.History.SaveAsync(stream);
        stream.Position = 0;
        if ((await MemoryHistory.LoadAsync(stream)).Current?.Path != "/user/1001") return 10;
        // 强类型地址从祖先继承 id。切换第三级页面时应保留前两级实例和草稿。
        var userModel = (UserViewModel)user.DataContext!;
        userModel.BlockLeave = true;
        if ((await router.Push("/home")).Status != NavigationStatus.Cancelled) return 29;
        userModel.BlockLeave = false;
        userModel.BlockUpdate = true;
        if ((await router.Push(userModel.ActivityRoute)).Status != NavigationStatus.Cancelled) return 30;
        userModel.BlockUpdate = false;
        userModel.Draft = "待保存";
        if (!(await router.PushAsync(userModel.ActivityRoute)).Succeeded ||
            router.CurrentRoute.Path != "/user/1001/activity/logins" ||
            userModel.Route.Name != "LoginHistory" || userModel.Route.GetParam<int>("id") != 1001 ||
            router.GetView(2)?.DataContext is not LoginHistoryViewModel { UserId: 1001 }) return 11;
        var activity = router.GetView(1);
        if (activity is not UserActivityView || !(await router.PushAsync(Routes.ChangeHistory(1001))).Succeeded ||
            router.GetView(2) is not ActivityHistoryView { DataContext: ChangeHistoryViewModel { UserId: 1001 } } ||
            router.GetView(1) != activity ||
            router.GetView() != user || userModel.Draft != "待保存") return 12;
        if (!(await router.BackAsync()).Succeeded ||
            router.GetView(2) is not ActivityHistoryView { DataContext: LoginHistoryViewModel }) return 13;
        // 工作台入口使用两层 Children，重定向后直接显示第三级项目概览。
        if (!(await router.PushAsync("/workspace")).Succeeded || router.GetView() is not WorkspaceView ||
            router.GetView(1)?.DataContext is not ProjectViewModel { ProjectId: 101 } project ||
            router.CurrentRoute.Path != "/workspace/projects/101" || router.GetView(2) is not ProjectOverviewView) return 14;
        if (!(await router.PushAsync(project.Tasks)).Succeeded || router.GetView(2) is not ProjectTasksView) return 15;
        project.DesignReviewed = true;
        if (!(await router.PushAsync("/workspace/projects/102")).Succeeded ||
            router.GetView(1)?.DataContext is not ProjectViewModel { ProjectId: 102, CompletedCount: 0 }) return 16;
        if (!(await router.BackAsync()).Succeeded || router.GetView(1)?.DataContext != project ||
            project.CompletedCount != 1) return 17;
        if (!(await router.PushAsync(Routes.User(1001))).Succeeded || router.GetView() != user) return 18;
        await userModel.ReplaceHomeCommand.ExecuteAsync(null);
        if (router.CurrentRoute.Path != "/home") return 19;
        if (!(await router.Replace(new { Path = "/home", Query = new { user = 1002, project = 101 } })).Succeeded ||
            router.GetView()?.DataContext is not HomeViewModel { Users.UserId: 1002, Projects.ProjectId: 101 }) return 22;
        model.ToggleShortcutCommand.Execute(null);
        if (!model.HasShortcut || !(await router.Push("/quick-user")).Succeeded || router.GetView() != user) return 24;
        model.ToggleShortcutCommand.Execute(null);
        if (model.HasShortcut || !(await router.Back()).Succeeded || !(await router.Forward()).Succeeded) return 25;
        if (!(await router.Push(new { path = "/search", query = new { keyword = "vue" } })).Succeeded ||
            router.GetView() is not SearchView { DataContext: SearchViewModel { Input: "vue" } search }) return 26;
        search.Input = "router";
        await search.PushCommand.ExecuteAsync(null);
        if (search.Keyword != "router") return 27;
        search.Input = "avalonia";
        await search.ReplaceCommand.ExecuteAsync(null);
        if (search.Keyword != "avalonia" || !(await router.Back()).Succeeded || search.Input != "vue") return 28;
        if (!(await router.Push("/home?user=1002")).Succeeded ||
            router.GetView(outlet: "summary")?.DataContext is not HomeSummaryViewModel footer ||
            !footer.Summary.Contains("1002")) return 32;
        if (!(await footer.Search.NavigateAsync()).Succeeded ||
            router.GetView()?.DataContext is not SearchViewModel { Tags: ["路由", "Avalonia"] } tagged) return 33;
        tagged.Input = "新查询";
        await tagged.PushCommand.ExecuteAsync(null);
        if (tagged.Keyword != "新查询" || tagged.Tags.Length != 2) return 34;
        // 验证打包后的程序能离线读取文档，并通过容器解析每一章的 AXAML 和控制器。
        foreach (var topic in Models.GuideBook.Chapters) {
            if (!(await router.Push(topic.Path)).Succeeded ||
                router.GetView() is not GuideView { DataContext: GuideViewModel chapter } ||
                chapter.Chapter != topic || chapter.Blocks.Length == 0) return 35;
        }
        model.SearchText = "IRouterHistory 进阶用法";
        await model.OpenSearchAsync();
        if (router.CurrentRoute.Path != "/guide/options") return 36;
        window.Close();
        return 0;
    }
}
