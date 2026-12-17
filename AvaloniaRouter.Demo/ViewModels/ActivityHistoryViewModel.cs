using CommunityToolkit.Mvvm.ComponentModel;

namespace AvaloniaRouter.Demo.ViewModels;

/// <summary>两个独立路由的公共绑定契约，共用 ActivityHistoryView 的编译绑定模板。</summary>
public abstract partial class ActivityHistoryViewModel : ViewModelBase {
    [RouteParam("id"), ObservableProperty, NotifyPropertyChangedFor(nameof(EmptyMessage))]
    public partial int UserId { get; set; }

    public abstract string EmptyMessage { get; }
}
