using System.ComponentModel;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaRouter.Demo.Models;
using AvaloniaRouter.Demo.ViewModels;

namespace AvaloniaRouter.Demo.Views;

public partial class MainWindow : Window {
    public MainWindow() {
        InitializeComponent();
        AddHandler(KeyDownEvent, HandleShortcut, RoutingStrategies.Tunnel);
    }

    /// <summary>窗口使用独立的文档目录、导航历史和示例数据。</summary>
    /// <param name="model">当前窗口的主视图模型。</param>
    public MainWindow(MainViewModel model) : this() {
        DataContext = model;
        var desktop = model.Router.InstallDesktop(this, new DesktopNavigationOptions {
            WindowTitle = route => (route.Meta.Title ?? "开发文档") + " · AvaloniaRouter"
        });
        model.PropertyChanged += OnDocumentChanged;
        Closed += (_, _) => {
            model.PropertyChanged -= OnDocumentChanged;
            desktop.Dispose();
        };
    }

    private void HandleShortcut(object? sender, KeyEventArgs e) {
        if (e.Key != Key.K || !e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
        GuideSearch.Focus();
        GuideSearch.SelectAll();
        e.Handled = true;
    }

    private async void SearchKeyDown(object? sender, KeyEventArgs e) {
        if (DataContext is not MainViewModel model) return;
        if (e.Key == Key.Escape) {
            model.SearchText = "";
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && !model.NoMatches) {
            e.Handled = true;
            await model.OpenSearchAsync();
        }
    }

    // 目录还原或历史跳转后，确保当前章节出现在侧栏的可视区域。
    private void OnDocumentChanged(object? sender, PropertyChangedEventArgs e) {
        if (sender is not MainViewModel model) return;
        if (e.PropertyName == nameof(model.Sections) || model.ActiveTopic == GuideBook.Home) Contents.ScrollToHome();
        if (e.PropertyName is not (nameof(model.ActiveTopic) or nameof(model.Sections)) || model.SearchText.Length != 0) return;
        Dispatcher.UIThread.Post(() => Contents.GetVisualDescendants().OfType<RouterLink>()
            .FirstOrDefault(link => link.DataContext is Topic topic && topic == model.ActiveTopic)?.BringIntoView(),
            DispatcherPriority.Loaded);
    }
}
