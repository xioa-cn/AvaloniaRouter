using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AvaloniaRouter;

/// <summary>桌面增强仅在显式安装的窗口或区域中生效。不同区域各自持有历史与恢复状态。</summary>
public sealed class DesktopNavigationOptions {
    /// <summary>在窗口上使用路由标题。返回 null 时恢复原标题。</summary>
    public Func<RouteContext, string?>? WindowTitle { get; init; } = route => route.Meta.Title;
    /// <summary>选取默认焦点控件，返回 null 时不改变焦点。</summary>
    public Func<Control, Control?>? DefaultFocus { get; init; }
    /// <summary>回退和前进时恢复页面中最后聚焦的具名控件。</summary>
    public bool RestoreFocus { get; init; } = true;
    /// <summary>记录各历史位置的滚动偏移，并处理地址中的锚点。</summary>
    public bool RestoreScroll { get; init; } = true;
    /// <summary>启用 Alt+左右方向键以及鼠标侧键。</summary>
    public bool Shortcuts { get; init; } = true;
    /// <summary>启用 Alt 加左右方向键。</summary>
    public bool KeyboardShortcuts { get; init; } = true;
    /// <summary>启用前进、后退鼠标侧键。</summary>
    public bool MouseShortcuts { get; init; } = true;
    /// <summary>自定义是否接管快捷键，默认跳过文本输入控件及其模板子元素。</summary>
    public Func<RoutedEventArgs, bool>? ShortcutFilter { get; init; }
    /// <summary>布局完成后自定义滚动，提供时替代默认恢复和锚点行为。</summary>
    public Action<RouteContext, ScrollViewer, Vector?>? ScrollBehavior { get; init; }
}

/// <summary>在窗口或区域显式安装可解除的桌面导航行为。</summary>
public static class DesktopNavigation {
    /// <summary>建立路由作用域，绑定桌面交互。释放返回值会解除绑定并恢复先前设置。</summary>
    /// <param name="router">该区域独立的路由器。</param>
    /// <param name="root">窗口或局部控件树根。</param>
    /// <param name="options">按需覆盖默认交互。</param>
    public static IDisposable InstallDesktop(this IRouter router, Control root, DesktopNavigationOptions? options = null) =>
        new Session(router, root, options ?? new());

    private sealed class Session : IDisposable {
        private readonly DesktopHistory _history;
        private RouteContext? _applied;
        private readonly IRouter _router;
        private readonly Control _root;
        private readonly DesktopNavigationOptions _options;
        private readonly string? _originalTitle;
        private readonly object? _previous;
        private readonly IDisposable _before, _after;
        private bool _disposed;

        public Session(IRouter router, Control root, DesktopNavigationOptions options) {
            _router = router;
            _history = DesktopHistory.For(router.History);
            _history.Capture += Capture;
            _root = root;
            _options = options;
            _previous = root.IsSet(Router.InstanceProperty) ? Router.GetInstance(root) : AvaloniaProperty.UnsetValue;
            _originalTitle = (root as Window)?.Title;
            router.Install(root);
            root.AddHandler(InputElement.GotFocusEvent, OnFocus, RoutingStrategies.Bubble, true);
            if (options.Shortcuts) {
                if (options.KeyboardShortcuts) root.AddHandler(InputElement.KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
                if (options.MouseShortcuts) root.AddHandler(InputElement.PointerPressedEvent, OnPointer, RoutingStrategies.Tunnel);
            }
            _before = router.BeforeResolve((_, _) => {
                Capture();
                return NavigationGuard.Allow();
            });
            _after = router.AfterEach((to, _, failure) => {
                if (failure == null) Apply(to);
            });
            if (router.CurrentRoute.Matched.Count > 0) Apply(router.CurrentRoute);
        }

        private DesktopPosition Current {
            get {
                int index = _router.History.Index;
                if (!_history.Positions.TryGetValue(index, out var state) || state == null)
                    _history.Positions[index] = state = new(null, []);
                return state;
            }
        }

        // 从当前区域遍历。到达出口时只进入已提交的组件，跳过退场页、临时反馈以及独立的子路由器。
        private IEnumerable<(string Key, Control Element)> Elements() {
            var counts = new Dictionary<string, int>();
            return Walk(_root, "root", 0);

            IEnumerable<(string, Control)> Walk(Visual node, string prefix, int depth) {
                if (node is Control control) {
                    if (Router.GetInstance(control) != _router) yield break;
                    if (control is RouterView outlet) {
                        var page = _router.GetView(depth, outlet.Outlet);
                        if (page != null && outlet.IsVisualAncestorOf(page))
                            foreach (var child in Walk(page, $"{prefix}/{depth}:{outlet.Outlet}", depth + 1))
                                yield return child;
                        yield break;
                    }
                    if (control is ScrollViewer || !string.IsNullOrEmpty(control.Name)) {
                        string key = $"{prefix}/{control.GetType().Name}/{control.Name}";
                        int index = counts.GetValueOrDefault(key);
                        counts[key] = index + 1;
                        yield return ($"{key}/{index}", control);
                    }
                }
                foreach (var visual in node.GetVisualChildren())
                    foreach (var child in Walk(visual, prefix, depth)) yield return child;
            }
        }

        private void Capture() {
            // 在 Loaded 之前可能已自动保存。此时页面尚未恢复，不应把零偏移写回快照。
            if (!_options.RestoreScroll || _applied != _router.CurrentRoute || _router.History.Index < 0) return;
            foreach (var (key, control) in Elements())
                if (control is ScrollViewer viewer) Current.Offsets[key] = new(viewer.Offset.X, viewer.Offset.Y);
        }

        private void OnFocus(object? sender, FocusChangedEventArgs e) {
            if (!_options.RestoreFocus || _router.History.Index < 0 || _applied != _router.CurrentRoute ||
                e.Source is not Control { Name.Length: > 0 } c) return;
            if (Elements().FirstOrDefault(item => item.Element == c).Key is { } key)
                _history.Positions[_router.History.Index] = Current with { Focus = key };
        }

        private void Apply(RouteContext route) {
            if (_root is Window window && _options.WindowTitle != null)
                window.SetCurrentValue(Window.TitleProperty, _options.WindowTitle(route) ?? _originalTitle);
            // 等待出口套用模板与布局。连续导航时旧请求不得操作新的可视树。
            Dispatcher.UIThread.Post(() => {
                if (_disposed || _router.CurrentRoute != route || Router.GetInstance(_root) != _router) return;
                try {
                    var page = _router.GetView();
                    if (!_root.IsArrangeValid || page is { IsArrangeValid: false }) _root.UpdateLayout();
                    _applied = route;
                    var position = Current;
                    var elements = Elements().ToArray();
                    var focus = _options.RestoreFocus && position.Focus != null
                        ? elements.FirstOrDefault(item => item.Key == position.Focus).Element : null;
                    (focus ?? (page == null ? null : _options.DefaultFocus?.Invoke(page)))?.Focus(NavigationMethod.Tab);
                    if (!_options.RestoreScroll) return;
                    var restored = false;
                    foreach (var (key, control) in elements) {
                        if (control is not ScrollViewer viewer) continue;
                        Vector? saved = position.Offsets.TryGetValue(key, out var offset) ? new Vector(offset.X, offset.Y) : null;
                        if (_options.ScrollBehavior != null) _options.ScrollBehavior(route, viewer, saved);
                        else if (saved.HasValue) { viewer.Offset = saved.Value; restored = true; }
                    }
                    if (_options.ScrollBehavior == null && !restored && route.Hash.Length > 1) {
                        var name = Uri.UnescapeDataString(route.Hash[1..]);
                        elements.FirstOrDefault(item => item.Element.Name == name).Element?.BringIntoView();
                    }
                }
                catch (Exception error) {
                    if (_router is Router owner) owner.ReportError(error);
                    else System.Diagnostics.Trace.TraceError(error.ToString());
                }
            }, DispatcherPriority.Loaded);
        }

        private void OnKey(object? sender, KeyEventArgs e) {
            if (e.KeyModifiers == KeyModifiers.Alt && e.Key is Key.Left or Key.Right) Go(e, e.Key == Key.Left);
        }

        private void OnPointer(object? sender, PointerPressedEventArgs e) {
            var kind = e.GetCurrentPoint(_root).Properties.PointerUpdateKind;
            if (kind is PointerUpdateKind.XButton1Pressed or PointerUpdateKind.XButton2Pressed)
                Go(e, kind == PointerUpdateKind.XButton1Pressed);
        }

        private void Go(RoutedEventArgs args, bool back) {
            if (args.Source is not StyledElement source || Router.GetInstance(source) != _router ||
                !(back ? _router.CanGoBack : _router.CanGoForward)) return;
            bool allowed = _options.ShortcutFilter?.Invoke(args) ??
                (source is not TextBox and not AutoCompleteBox and not NumericUpDown &&
                 (source is not Visual visual || !visual.GetVisualAncestors().Any(v => v is TextBox or AutoCompleteBox or NumericUpDown)));
            if (!allowed) return;
            args.Handled = true;
            _ = Router.ObserveNavigationAsync(_router, () => _router.GoAsync(back ? -1 : 1));
        }

        public void Dispose() {
            if (_disposed) return;
            _disposed = true;
            _before.Dispose();
            _after.Dispose();
            _root.RemoveHandler(InputElement.KeyDownEvent, OnKey);
            _root.RemoveHandler(InputElement.PointerPressedEvent, OnPointer);
            _root.RemoveHandler(InputElement.GotFocusEvent, OnFocus);
            Capture();
            _history.Capture -= Capture;
            if (Router.GetInstance(_root) != _router) return;
            if (_root is Window window && _options.WindowTitle != null)
                window.SetCurrentValue(Window.TitleProperty, _originalTitle);
            if (_previous == AvaloniaProperty.UnsetValue) _root.ClearValue(Router.InstanceProperty);
            else Router.SetInstance(_root, (IRouter?)_previous);
        }
    }
}
