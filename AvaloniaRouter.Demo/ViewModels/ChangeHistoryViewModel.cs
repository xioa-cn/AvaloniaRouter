using AvaloniaRouter.Demo.Views;

namespace AvaloniaRouter.Demo.ViewModels;

/// <summary>操作记录继承用户详情路径中的 id 参数。</summary>
[Route("changes", Name = "ChangeHistory", Parent = typeof(UserActivityViewModel), View = typeof(ActivityHistoryView))]
[RouteMeta("Title", "操作记录")]
public partial class ChangeHistoryViewModel : ActivityHistoryViewModel {
    public override string EmptyMessage => $"用户 {UserId} 暂无操作记录。";

    public ChangeHistoryViewModel() {
        
    }
}
