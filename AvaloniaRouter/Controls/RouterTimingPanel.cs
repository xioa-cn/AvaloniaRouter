using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;

namespace AvaloniaRouter;

/// <summary>显示当前路由区域最近一次导航状态、耗时和累计缓存命中次数。</summary>
public sealed class RouterTimingPanel : TextBlock {
    private IDisposable? _subscription;
    protected override Type StyleKeyOverride => typeof(TextBlock);

    /// <summary>自定义显示内容，可用于本地化诊断文字。</summary>
    public Func<NavigationTiming, string>? Format { get; set; }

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
    }

    private void Connect(IRouter? router) {
        _subscription?.Dispose();
        Text = null;
        _subscription = router == null ? null : RouterDiagnostics.Observe(router, timing =>
            Text = Format?.Invoke(timing) ??
                RouterMessages.Format(RouterMessage.Timing, timing.Status, timing.Elapsed.TotalMilliseconds, timing.CacheHits, timing.CacheHits + timing.CacheMisses));
    }
}
