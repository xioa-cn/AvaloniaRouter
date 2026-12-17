using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;

namespace AvaloniaRouter;

/// <summary>跟随所在区域路由器的加载条。短于 Delay 的导航不会显示。</summary>
public sealed class RouterProgress : ProgressBar {
    public static readonly StyledProperty<TimeSpan> DelayProperty =
        AvaloniaProperty.Register<RouterProgress, TimeSpan>(nameof(Delay), TimeSpan.FromMilliseconds(150),
            validate: value => value >= TimeSpan.Zero && value.TotalMilliseconds <= int.MaxValue);

    /// <summary>从导航开始到显示的等待时间，零表示立即显示。</summary>
    public TimeSpan Delay {
        get => GetValue(DelayProperty);
        set => SetValue(DelayProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(ProgressBar);
    private IRouter? _router;
    private DispatcherTimer? _timer;

    public RouterProgress() {
        IsIndeterminate = true;
        IsVisible = false;
        IsHitTestVisible = false;
    }

    protected override void OnAttachedToLogicalTree(LogicalTreeAttachmentEventArgs e) {
        base.OnAttachedToLogicalTree(e);
        Connect(Router.GetInstance(this));
    }

    protected override void OnDetachedFromLogicalTree(LogicalTreeAttachmentEventArgs e) {
        Connect(null);
        base.OnDetachedFromLogicalTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change) {
        base.OnPropertyChanged(change);
        if (change.Property == Router.InstanceProperty && ((ILogical)this).IsAttachedToLogicalTree)
            Connect(Router.GetInstance(this));
        if (change.Property == DelayProperty && _router != null) Refresh();
    }

    private void Connect(IRouter? router) {
        if (_router != null) _router.PropertyChanged -= OnNavigation;
        _router = router;
        IsVisible = false;
        if (router != null) router.PropertyChanged += OnNavigation;
        Refresh();
    }

    private void OnNavigation(object? sender, PropertyChangedEventArgs args) {
        if (args.PropertyName == nameof(IRouter.IsNavigating)) Refresh();
    }

    private void Refresh() {
        _timer?.Stop();
        if (_router?.IsNavigating != true) { IsVisible = false; return; }
        if (Delay == TimeSpan.Zero || IsVisible) { IsVisible = true; return; }
        if (_timer == null) {
            _timer = new DispatcherTimer();
            _timer.Tick += (_, _) => {
                _timer.Stop();
                IsVisible = _router?.IsNavigating == true;
            };
        }
        _timer.Interval = Delay;
        _timer.Start();
    }
}
