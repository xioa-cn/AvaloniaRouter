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
        private sealed class Position {
            public string? FocusName;
            public Dictionary<string, Vector> Offsets { get; } = [];
        }
        private readonly IRouter _router;
        private readonly Control _root;
        private readonly DesktopNavigationOptions _options;
        private readonly string? _originalTitle;
        private readonly object? _previous;
        private readonly IDisposable _before, _after;
        private readonly Dictionary<int, Position> _positions = [];
        private bool _disposed;

        public Session(IRouter router, Control root, DesktopNavigationOptions options) {
            _router = router;
            _root = root;
            _options = options;
            _previous = root.IsSet(Router.InstanceProperty) ? Router.GetInstance(root) : AvaloniaProperty.UnsetValue;
            _originalTitle = (root as Window)?.Title;
            router.Install(root);
            root.AddHandler(InputElement.GotFocusEvent, OnFocus, RoutingStrategies.Bubble, true);
            if (options.Shortcuts) {
                root.AddHandler(InputElement.KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
                root.AddHandler(InputElement.PointerPressedEvent, OnPointer, RoutingStrategies.Tunnel);
            }
            _before = router.BeforeResolve((_, _) => {
                if (options.RestoreScroll && router.History.Index >= 0)
                    foreach (var (key, viewer) in Viewers()) Current.Offsets[key] = viewer.Offset;
                return NavigationGuard.Allow();
            });
            _after = router.AfterEach((to, _, failure) => {
                if (failure != null) return;
                var index = router.History.Index;
                if (!to.HistoryDelta.HasValue) {
                    // Replace 只替换当前槽位，Push 会截断前进分支。
                    foreach (var i in _positions.Keys.Where(i => i == index || !to.IsReplace && i > index).ToArray())
                        _positions.Remove(i);
                }
                Apply(to);
            });
            if (router.CurrentRoute.Matched.Count > 0) Apply(router.CurrentRoute);
        }

        private Position Current {
            get {
                int index = _router.History.Index;
                if (!_positions.TryGetValue(index, out var state)) _positions[index] = state = new();
                return state;
            }
        }

        // 只考虑当前活动页，排除同一窗口中的侧栏、独立子路由和正在退场的旧页面。
        private IEnumerable<Control> Elements() {
            var page = _router.GetView();
            if (page == null || Router.GetInstance(page) != _router) return [];
            return page.GetVisualDescendants().OfType<Control>().Prepend(page)
                .Where(c => Router.GetInstance(c) == _router);
        }

        private IEnumerable<(string, ScrollViewer)> Viewers() {
            var index = 0;
            foreach (var viewer in Elements().OfType<ScrollViewer>())
                yield return ($"{index++}/{viewer.Name}", viewer);
        }

        private void OnFocus(object? sender, FocusChangedEventArgs e) {
            if (_options.RestoreFocus && e.Source is Control { Name: { Length: > 0 } name } c &&
                Elements().Contains(c)) Current.FocusName = name;
        }

        private void Apply(RouteContext route) {
            if (_root is Window window && _options.WindowTitle != null)
                window.SetCurrentValue(Window.TitleProperty, _options.WindowTitle(route) ?? _originalTitle);
            // 等待出口套用模板与布局。连续导航时旧请求不得操作新的可视树。
            Dispatcher.UIThread.Post(() => {
                if (_disposed || _router.CurrentRoute != route || Router.GetInstance(_root) != _router) return;
                try {
                    _root.UpdateLayout();
                    var page = _router.GetView();
                    if (page == null) return;
                    var position = Current;
                    var focus = _options.RestoreFocus && position.FocusName != null
                        ? Elements().FirstOrDefault(c => c.Name == position.FocusName) : null;
                    (focus ?? _options.DefaultFocus?.Invoke(page))?.Focus(NavigationMethod.Tab);
                    if (!_options.RestoreScroll) return;
                    var restored = false;
                    foreach (var (key, viewer) in Viewers()) {
                        Vector? saved = position.Offsets.TryGetValue(key, out var offset) ? offset : null;
                        if (_options.ScrollBehavior != null) _options.ScrollBehavior(route, viewer, saved);
                        else if (saved.HasValue) { viewer.Offset = saved.Value; restored = true; }
                    }
                    if (_options.ScrollBehavior == null && !restored && route.Hash.Length > 1) {
                        var name = Uri.UnescapeDataString(route.Hash[1..]);
                        Elements().FirstOrDefault(c => c.Name == name)?.BringIntoView();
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
            _positions.Clear();
            if (Router.GetInstance(_root) != _router) return;
            if (_root is Window window && _options.WindowTitle != null)
                window.SetCurrentValue(Window.TitleProperty, _originalTitle);
            if (_previous == AvaloniaProperty.UnsetValue) _root.ClearValue(Router.InstanceProperty);
            else Router.SetInstance(_root, (IRouter?)_previous);
        }
    }
}
