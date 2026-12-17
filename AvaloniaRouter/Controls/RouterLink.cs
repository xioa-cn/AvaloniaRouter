using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.LogicalTree;

namespace AvaloniaRouter;

/// <summary>可绑定路径字符串或 RouteLocation 的导航按钮，通过伪类表示匹配状态。</summary>
[PseudoClasses(":active", ":exact-active", ":exact-location", ":navigating")]
public sealed class RouterLink : Button {
    public static readonly StyledProperty<object?> ToProperty =
        AvaloniaProperty.Register<RouterLink, object?>(nameof(To));

    public static readonly StyledProperty<Func<RouteContext, RouteContext, bool>?> ActiveRuleProperty =
        AvaloniaProperty.Register<RouterLink, Func<RouteContext, RouteContext, bool>?>(nameof(ActiveRule));

    /// <summary>按当前路由和目标路由自定义激活状态。</summary>
    public Func<RouteContext, RouteContext, bool>? ActiveRule {
        get => GetValue(ActiveRuleProperty);
        set => SetValue(ActiveRuleProperty, value);
    }

    public static readonly StyledProperty<bool> ReplaceProperty =
        AvaloniaProperty.Register<RouterLink, bool>(nameof(Replace));

    public static readonly StyledProperty<string?> ActiveClassProperty =
        AvaloniaProperty.Register<RouterLink, string?>(nameof(ActiveClass));

    public static readonly StyledProperty<string?> ExactActiveClassProperty =
        AvaloniaProperty.Register<RouterLink, string?>(nameof(ExactActiveClass));

    public static readonly DirectProperty<RouterLink, bool> IsActiveProperty =
        AvaloniaProperty.RegisterDirect<RouterLink, bool>(nameof(IsActive), link => link.IsActive);

    public static readonly DirectProperty<RouterLink, bool> IsExactActiveProperty =
        AvaloniaProperty.RegisterDirect<RouterLink, bool>(nameof(IsExactActive), link => link.IsExactActive);

    public static readonly DirectProperty<RouterLink, bool> IsExactLocationProperty =
        AvaloniaProperty.RegisterDirect<RouterLink, bool>(nameof(IsExactLocation), link => link.IsExactLocation);

    public static readonly DirectProperty<RouterLink, bool> IsNavigatingProperty =
        AvaloniaProperty.RegisterDirect<RouterLink, bool>(nameof(IsNavigating), link => link.IsNavigating);

    private bool _active, _exact, _location, _navigating;
    private IRouter? _router;
    private RouteLinkState? _link;

    public object? To {
        get => GetValue(ToProperty);
        set => SetValue(ToProperty, value);
    }

    public bool Replace {
        get => GetValue(ReplaceProperty);
        set => SetValue(ReplaceProperty, value);
    }

    public string? ActiveClass {
        get => GetValue(ActiveClassProperty);
        set => SetValue(ActiveClassProperty, value);
    }

    public string? ExactActiveClass {
        get => GetValue(ExactActiveClassProperty);
        set => SetValue(ExactActiveClassProperty, value);
    }

    public bool IsActive => _active;
    public bool IsExactActive => _exact;
    public bool IsExactLocation => _location;
    public bool IsNavigating => _navigating;
    protected override Type StyleKeyOverride => typeof(Button);

    private RouteLocation? Target =>
        To switch { string path => new() { Path = path }, RouteLocation route => route, _ => null };

    protected override void OnClick() {
        base.OnClick();
        if (_link is { } link && _router != null) _ = Router.ObserveNavigationAsync(_router, () => link.NavigateAsync());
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
        if (change.Property == ActiveClassProperty || change.Property == ExactActiveClassProperty) {
            if (change.OldValue is string old) Classes.Remove(old);
            Refresh();
        }

        if (change.Property == ToProperty || change.Property == ReplaceProperty || change.Property == ActiveRuleProperty) Connect(_router);
    }

    private void Connect(IRouter? router) {
        if (_link != null) {
            _link.PropertyChanged -= RouteChanged;
            _link.Dispose();
        }
        _router = router;
        _link = router != null && Target is { } target ? new RouteLinkState(router, target, Replace, ActiveRule) : null;
        if (_link != null) _link.PropertyChanged += RouteChanged;
        Refresh();
    }

    private void RouteChanged(object? sender, PropertyChangedEventArgs e) => Refresh();

    private void Refresh() {
        bool active = _link?.IsActive == true;
        bool exact = _link?.IsExactActive == true;
        SetAndRaise(IsNavigatingProperty, ref _navigating, _link?.IsNavigating == true);
        PseudoClasses.Set(":navigating", _navigating);
        SetAndRaise(IsActiveProperty, ref _active, active);
        SetAndRaise(IsExactActiveProperty, ref _exact, exact);
        PseudoClasses.Set(":active", active);
        PseudoClasses.Set(":exact-active", exact);
        SetAndRaise(IsExactLocationProperty, ref _location, _link?.IsExactLocation == true);
        PseudoClasses.Set(":exact-location", _location);
        if (ActiveClass is { } a) Classes.Set(a, active);
        if (ExactActiveClass is { } b) Classes.Set(b, exact);
    }
}
