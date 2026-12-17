using System.ComponentModel;
using Avalonia.Controls;

namespace AvaloniaRouter;

/// <summary>设置 RouterView.ContentTemplate 后提供给模板的上下文。页面复用时只更新 Route。</summary>
public sealed class RouteViewContext : INotifyPropertyChanged {
    internal RouteViewContext(Control component, RouteContext route, RouteDefinition record, string outlet, int depth) {
        Component = component;
        Route = route;
        Source = record;
        _recordIndex = route.Records.TakeWhile(r => r != record).Count();
        Outlet = outlet;
        Depth = depth;
    }

    /// <summary>实际页面，在模板中通过 ContentControl 显示。</summary>
    public Control? Component { get; private set; }
    public RouteContext Route { get; private set; }
    private readonly int _recordIndex;
    internal RouteDefinition Source { get; }
    public RouteRecordSnapshot Record => Route.Matched[_recordIndex];
    public string Outlet { get; }
    public int Depth { get; }
    public event PropertyChangedEventHandler? PropertyChanged;

    internal void Update(RouteContext route) {
        if (Route == route) return;
        var previous = Record;
        Route = route;
        PropertyChanged?.Invoke(this, new(nameof(Route)));
        if (Record != previous) PropertyChanged?.Invoke(this, new(nameof(Record)));
    }

    internal void Release() {
        Component = null;
        PropertyChanged?.Invoke(this, new(nameof(Component)));
    }
}
