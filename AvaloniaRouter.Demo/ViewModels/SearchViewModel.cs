using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AvaloniaRouter.Demo.ViewModels;

/// <summary>用同一个查询页面演示追加、替换和跨步回退。</summary>
[Route("/search", Name = "Search")]
[RouteMeta("Title", "查询参数与历史")]
public partial class SearchViewModel : ViewModelBase, IRouteEnter, IRouteUpdate {
    private readonly IRouter _router;

    /// <param name="router">当前窗口的路由器。</param>
    public SearchViewModel(IRouter router) => _router = router;

    /// <summary>由已提交的查询字符串写入，编辑输入框不会直接修改当前地址。</summary>
    [ObservableProperty, RouteQuery("keyword")]
    public partial string Keyword { get; set; } = "";

    [ObservableProperty] public partial string Input { get; set; } = "";

    /// <summary>同名查询参数按出现顺序写入数组。</summary>
    [ObservableProperty, RouteQuery("tag"), NotifyPropertyChangedFor(nameof(TagSummary))]
    public partial string[] Tags { get; set; } = [];

    public string TagSummary => Tags.Length == 0 ? "未选择标签" : string.Join("  ·  ", Tags);

    /// <summary>保留当前搜索记录，再追加一条新记录。</summary>
    [RelayCommand]
    private async Task PushAsync() =>
        await _router.Push(new { Query = new { keyword = Input, tag = Tags } });

    /// <summary>将当前历史项替换成新的搜索地址。</summary>
    [RelayCommand]
    private async Task ReplaceAsync() =>
        await _router.Replace(new { Query = new { keyword = Input, tag = Tags } });

    private bool CanGoBackTwice() => _router.History.Index >= 2;

    /// <summary>跨过上一项，直接回到前两项对应的地址。</summary>
    [RelayCommand(CanExecute = nameof(CanGoBackTwice))]
    private async Task GoBackTwiceAsync() => await _router.Go(-2);

    /// <inheritdoc/>
    public void OnRouteEnter(RouteContext route) => SyncInput();

    /// <inheritdoc/>
    public void OnRouteUpdate(RouteContext route) => SyncInput();

    // 后退和前进也会更新查询参数。提交完成后让输入框跟随实际的历史位置。
    private void SyncInput() {
        Input = Keyword;
        GoBackTwiceCommand.NotifyCanExecuteChanged();
    }
}
