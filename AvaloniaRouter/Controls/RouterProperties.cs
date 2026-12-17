using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AvaloniaRouter;

public sealed partial class Router {
    /// <summary>向逻辑树下发当前作用域的路由器。子窗口可以覆盖此属性。</summary>
    public static readonly AttachedProperty<IRouter?> InstanceProperty =
        AvaloniaProperty.RegisterAttached<Router, StyledElement, IRouter?>("Instance", inherits: true);

    /// <summary>读取控件当前继承的路由器。</summary>
    /// <param name="element">读取属性的元素。</param>
    public static IRouter? GetInstance(StyledElement element) => element.GetValue(InstanceProperty);
    /// <summary>为逻辑树建立独立路由作用域。</summary>
    /// <param name="element">作为作用域根的元素。</param>
    /// <param name="value">路由器实例。</param>
    public static void SetInstance(StyledElement element, IRouter? value) => element.SetValue(InstanceProperty, value);

    /// <inheritdoc/>
    public void Install(StyledElement root) {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(root);
        // 复用 XAML 的可继承附加属性，嵌套区域可安装独立路由器。
        SetInstance(root, this);
    }

    /// <summary>为普通按钮或菜单项指定点击后跳转的路径。</summary>
    public static readonly AttachedProperty<object?> ToProperty =
        AvaloniaProperty.RegisterAttached<Router, Control, object?>("To");

    /// <summary>读取普通按钮或菜单项的导航地址。</summary>
    /// <param name="control">导航源控件。</param>
    public static object? GetTo(Control control) => control.GetValue(ToProperty);
    /// <summary>设置点击时的路径或 RouteLocation，传入 null 可移除事件处理。</summary>
    /// <param name="control">按钮或菜单项。</param>
    /// <param name="value">目标路径。</param>
    public static void SetTo(Control control, object? value) => control.SetValue(ToProperty, value);

    static Router() {
        ToProperty.Changed.AddClassHandler<Control>((control, _) => {
            if (control is Button button) {
                button.Click -= NavigateOnClick;
                if (GetTo(control) != null) button.Click += NavigateOnClick;
            }
            else if (control is MenuItem item) {
                item.Click -= NavigateOnClick;
                if (GetTo(control) != null) item.Click += NavigateOnClick;
            }
        });
    }

    private static void NavigateOnClick(object? sender, RoutedEventArgs args) {
        if (sender is Control source && args.Source == source &&
            GetInstance(source) is { } router && GetTo(source) is { } target)
            _ = ObserveNavigationAsync(router, () => router.PushAsync(target switch {
                string path => new RouteLocation { Path = path },
                RouteLocation location => location,
                _ => throw new ArgumentException(RouterMessages.Format(RouterMessage.UnsupportedTarget))
            }));
    }
}
