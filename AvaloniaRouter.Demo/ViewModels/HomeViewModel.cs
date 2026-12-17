using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using AvaloniaRouter.Demo.Models;

namespace AvaloniaRouter.Demo.ViewModels;

/// <summary>路由器在首次绑定前通过 AssignChildController 为首页的 Projects 和 Users 属性赋值。</summary>
public partial class HomeViewModel : ViewModelBase {
    private readonly IRouter _router;

    /// <summary>通过构造函数注入窗口路由器。用户详情页另有 UseRouter 的示例。</summary>
    /// <param name="router">解析本页时所在作用域的路由器。</param>
    public HomeViewModel(IRouter router) => _router = router;

    public WorkspaceShortcutViewModel Projects { get; internal set; } = null!;
    public UserShortcutViewModel Users { get; internal set; } = null!;

    public CodeSample Registration { get; } = new("C#", """
        routes.Map(@"/user/:id(\d+)")
            .Controller<UserViewModel>()
            .Component<UserView>()
            .Name("User")
            .KeepAlive(CacheMode.ByPath);
        """);

    [RelayCommand]
    private async Task OpenSettingsAsync() => await _router.PushAsync("/settings");
}
