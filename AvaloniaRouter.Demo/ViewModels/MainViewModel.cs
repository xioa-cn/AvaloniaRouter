using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AvaloniaRouter.Demo.Models;
using System.Linq;

namespace AvaloniaRouter.Demo.ViewModels;

public partial class MainViewModel : ViewModelBase {
    private const string ShortcutName = "UserShortcut";
    private RouteContext? _guardTarget;
    public IRouter Router { get; }

    [ObservableProperty] public partial string SearchText { get; set; } = "";
    [ObservableProperty] public partial TopicGroup[] Sections { get; private set; } = GuideBook.Search("");
    [ObservableProperty] public partial bool NoMatches { get; private set; }
    [ObservableProperty] public partial Topic ActiveTopic { get; private set; } = GuideBook.Home;
    [ObservableProperty] public partial bool IsExample { get; private set; }
    [ObservableProperty] public partial bool ShowStatus { get; private set; }

    partial void OnSearchTextChanged(string value) {
        Sections = GuideBook.Search(value);
        NoMatches = Sections.Length == 0;
    }

    /// <summary>回车打开优先匹配标题的结果，未命中标题时使用正文匹配。</summary>
    public async System.Threading.Tasks.Task OpenSearchAsync() {
        var matches = Sections.SelectMany(section => section.Items);
        var item = matches.FirstOrDefault(t => t.Title.Contains(SearchText.Trim(), System.StringComparison.OrdinalIgnoreCase))
                   ?? matches.FirstOrDefault();
        if (item != null) await Router.Push(item.Path);
    }

    [ObservableProperty] public partial bool AllowAdmin { get; set; }
    [ObservableProperty] public partial string Message { get; set; } = "就绪";
    [ObservableProperty] public partial string GuardTrace { get; set; } = "";
    [ObservableProperty] public partial bool HasShortcut { get; set; }
    [ObservableProperty] public partial string RouteSummary { get; set; } = "";

    /// <summary>在首次导航前，为当前窗口注册三个全局钩子。</summary>
    /// <param name="router">由窗口作用域提供的路由器。</param>
    public MainViewModel(IRouter router) {
        Router = router;
        RefreshRoutes();
        Router.BeforeEach((to, _) => {
            _guardTarget = to;
            GuardTrace = "BeforeEach";
            return to.GetMeta<bool>("RequiresAuth") && !AllowAdmin
                ? NavigationGuard.Cancel()
                : NavigationGuard.Allow();
        });
        // 页面和控制器准备就绪后，仍可在此取消或重定向，历史还没有提交。
        Router.BeforeResolve((_, _) => {
            GuardTrace += " → BeforeResolve";
            return NavigationGuard.Allow();
        });
        Router.AfterEach((to, _, failure) => {
            if (failure == null) {
                ActiveTopic = GuideBook.Find(to.Path);
                IsExample = ActiveTopic.Section == GuideBook.Examples;
            }
            if ((failure == null || failure.Status == NavigationStatus.Duplicate) && SearchText.Length > 0)
                SearchText = "";
            ShowStatus = IsExample || failure != null && failure.Status != NavigationStatus.Duplicate;
            // 重复导航会跳过前置守卫，不能沿用上一次的执行记录。
            var ranBeforeEach = to == _guardTarget;
            GuardTrace = ranBeforeEach ? GuardTrace + " → AfterEach" : "AfterEach";
            _guardTarget = null;
            Message = failure?.Status switch {
                NavigationStatus.Cancelled when ranBeforeEach && to.GetMeta<bool>("RequiresAuth") && !AllowAdmin
                    => "访问被拦截，请先开启管理权限",
                NavigationStatus.Cancelled => "页面守卫已取消导航",
                NavigationStatus.Duplicate => "已在此页",
                null => $"历史记录  {Router.History.Index + 1} / {Router.History.Count}",
                _ => failure.Error?.Message ?? failure.Status.ToString()
            };
        });
    }

    /// <summary>在常规设置中动态添加或移除一个跳转到用户详情的快捷地址。</summary>
    [RelayCommand]
    private void ToggleShortcut() {
        if (Router.HasRoute(ShortcutName)) Router.RemoveRoute(ShortcutName);
        else Router.AddRoute(new RouteRecord { Name = ShortcutName, Path = "/quick-user", Redirect = "/user/1001" });
        RefreshRoutes();
    }

    /// <summary>只解析地址和读取路由表，预览不会创建页面或改变当前历史。</summary>
    private void RefreshRoutes() {
        HasShortcut = Router.HasRoute(ShortcutName);
        var count = Router.GetRoutes().Count;
        if (!HasShortcut) {
            RouteSummary = $"共 {count} 条路由，快捷地址尚未注册";
            return;
        }

        var preview = Router.Resolve(new RouteLocation { Name = ShortcutName });
        RouteSummary = $"共 {count} 条路由，{preview.FullPath} → {preview.Matched[^1].Redirect}";
    }

    /// <summary>先进入首页，再准备常用页面。预加载失败时仍可正常访问首页和其他路由。</summary>
    public async System.Threading.Tasks.Task InitializeAsync() {
        if (!(await Router.ReplaceAsync("/")).Succeeded) return;
        try {
            await Router.PreloadAsync();
        }
        catch (System.OperationCanceledException) { }
        catch (System.Exception ex) {
            Message = $"页面预加载失败：{ex.Message}";
        }
    }
}
