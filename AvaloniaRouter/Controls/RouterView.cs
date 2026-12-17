using System.ComponentModel;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.LogicalTree;
using System.Runtime.CompilerServices;

namespace AvaloniaRouter;

/// <summary>根据同一路由作用域中的祖先出口数量确定深度，显示对应层的页面。</summary>
public sealed class RouterView : TransitioningContentControl {
    public static readonly StyledProperty<string> OutletProperty =
        AvaloniaProperty.Register<RouterView, string>(nameof(Outlet), "default");

    /// <summary>命名视图的名称，独立于 XAML 的 x:Name。</summary>
    public string Outlet {
        get => GetValue(OutletProperty);
        set => SetValue(OutletProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(TransitioningContentControl);
    // 页面的缓存生命周期可能长于其出口，双方都不能靠登记表延长对方的寿命。
    private static readonly ConditionalWeakTable<Control, WeakReference<RouterView>> Owners = new();
    private readonly List<WeakReference<ContentPresenter>> _presenters = [];
    private IRouter? _router;
    private IPageTransition? _fallback;
    private bool _overridden;
    private RouteContext _lastRoute = RouteContext.Empty;
    private IPageTransition? _leave;
    /// <summary>根据导航方向、步数和实际出口选择整场转场，返回 null 时沿用路由配置。</summary>
    public Func<RouteTransitionContext, IPageTransition?>? SelectTransition { get; set; }

    private bool _wasDetached;

    public RouterView() {
        TransitionCompleted += OnOutletTransitionCompleted;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) {
        _wasDetached = true;
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) {
        base.OnAttachedToVisualTree(e);
        // 缓存的父页重新挂载时，Avalonia 会交换呈现器且不执行入场动画。
        // 上次淡出留下的本地透明度为 0，必须在基类选好本次呈现器后清除。
        if (_wasDetached) RestoreActivePresenter();
    }

    // 旧转场可能在出口重新挂载后才结束，把已重新启用的呈现器设为不可见。
    private void OnOutletTransitionCompleted(object? sender, TransitionCompletedEventArgs e) {
        if (_wasDetached && e.Source == this && e.HasRunToCompletion)
            RestoreActivePresenter(onlyIfHidden: ReferenceEquals(e.To, Content));
    }

    /// <summary>只恢复当前出口接管的转场容器。</summary>
    /// <param name="onlyIfHidden">正常转场结束时只处理被旧退场动画意外隐藏的容器。</param>
    private void RestoreActivePresenter(bool onlyIfHidden = false) {
        if (Content == null) return;
        foreach (var entry in _presenters) {
            if (!entry.TryGetTarget(out var presenter) || !ReferenceEquals(presenter.Content, Content)) continue;
            if (onlyIfHidden && presenter.IsVisible) continue;
            // 仅修复承载当前内容的呈现器，保留页面自身的可见性、透明度和模板样式。
            if (!presenter.IsVisible) presenter.SetCurrentValue(IsVisibleProperty, true);
            if (presenter.Opacity == 0) presenter.ClearValue(OpacityProperty);
        }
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
        if (change.Property == OutletProperty || change.Property == ContentTemplateProperty) Refresh();
    }

    private void Connect(IRouter? router) {
        if (_router != null) _router.PropertyChanged -= RouteChanged;
        _router = router;
        if (router != null) router.PropertyChanged += RouteChanged;
        Refresh();
    }

    private void RouteChanged(object? sender, PropertyChangedEventArgs e) {
        if (sender == _router && e.PropertyName is nameof(IRouter.CurrentRoute) or nameof(IRouter.NavigationFeedback)) Refresh();
    }

    private void Refresh() {
        if (_router == null) {
            if (Content is RouteViewContext previous) previous.Release();
            Content = null;
            _leave = null;
            _lastRoute = RouteContext.Empty;
            return;
        }

        var ancestors = this.GetLogicalAncestors().ToArray();
        var outlets = ancestors.OfType<RouterView>()
            .TakeWhile(parent => Router.GetInstance(parent) == _router).ToArray();
        int depth = outlets.Length;
        // 切换动画可能让旧父页暂时留在逻辑树内。只有新匹配链上的父页能接收子控件，
        // 否则同一个子控件会被新旧两个出口同时挂载。
        if (depth > 0) {
            var owner = _router.GetView(depth - 1, outlets[0].Outlet);
            // 父记录可以直接使用 RouterView 作为其页面，此时出口自身就是父层的活动控件。
            if (owner == null || owner != this && !ancestors.Contains(owner)) return;
        }
        if (depth == 0 && Outlet == "default" && _router.NavigationFeedback is { } feedback) {
            if (Content is RouteViewContext template) template.Release();
            Content = feedback;
            return;
        }
        var page = _router.GetView(depth, Outlet);
        // 无组件父级参与匹配和守卫，但不占用可视出口。
        var route = _router.CurrentRoute;
        var previousRoute = _lastRoute;
        _lastRoute = route;
        var record = route.Records.Where(r => r.HasViews).ElementAtOrDefault(depth);
        if (Content is RouteViewContext context) {
            if (ContentTemplate != null && page == context.Component && context.Source == record && context.Outlet == Outlet) {
                context.Update(route);
                return;
            }
            // 解除模板中的 Content 绑定，允许缓存页面由另一个模板接管。
            context.Release();
        }
        else if (ContentTemplate == null && ReferenceEquals(page, Content)) return;
        if (!_overridden) _fallback = PageTransition;
        var transition = SelectTransition?.Invoke(new(previousRoute, route, depth, Outlet));
        transition ??= _leave == null ? record?.Policy.Transition :
            new SplitTransition(_leave, record?.Policy.Transition ?? _fallback);
        _leave = record?.Policy.LeaveTransition;
        if (transition != null || _overridden) SetCurrentValue(PageTransitionProperty, transition ?? _fallback);
        _overridden = transition != null;
        IsTransitionReversed = _router.IsBackNavigation;
        if (page != null) ReleasePreviousOutlet(page);
        Content = ContentTemplate != null && page != null && record != null
            ? new RouteViewContext(page, route, record, Outlet, depth) : page;
    }

    /// <summary>只记录由宿主接纳的呈现器，兼容转场中的双呈现器及重新应用模板。</summary>
    /// <param name="presenter">由 Avalonia 模板通过公开的宿主协议登记的呈现器。</param>
    protected override bool RegisterContentPresenter(ContentPresenter presenter) {
        if (!base.RegisterContentPresenter(presenter)) return false;
        _presenters.RemoveAll(entry => !entry.TryGetTarget(out var target) || target == presenter);
        _presenters.Add(new(presenter));
        return true;
    }

    /// <summary>从上一次登记的出口接管缓存页，无需推断页面的可视父级或模板部件名称。</summary>
    /// <param name="page">即将在本出口显示的控件。</param>
    private void ReleasePreviousOutlet(Control page) {
        if (Owners.TryGetValue(page, out var owner) && owner.TryGetTarget(out var previous) && previous != this)
            previous.ReleasePage(page);
        Owners.AddOrUpdate(page, new(this));
    }

    /// <summary>仅解绑属于当前出口的指定页面，保留已进入的新页面和其他呈现器。</summary>
    /// <param name="page">正在交接给新出口的页面。</param>
    private void ReleasePage(Control page) {
        if (Content is RouteViewContext context && context.Component == page) context.Release();
        if (ReferenceEquals(Content, page)) Content = null;
        // 退场动画可能仍保留旧页。只处理本出口登记且仍直接持有该页的呈现器。
        foreach (var entry in _presenters.ToArray())
            if (entry.TryGetTarget(out var presenter) && ReferenceEquals(presenter.Content, page))
                presenter.SetCurrentValue(ContentPresenter.ContentProperty, null);
    }
}
