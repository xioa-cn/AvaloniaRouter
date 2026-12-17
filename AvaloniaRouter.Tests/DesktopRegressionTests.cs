using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Layout;
using Avalonia.Threading;
using Xunit;

namespace AvaloniaRouter.Tests;

public sealed partial class ControlTests {
    private static Task LoadedAsync(Window window) {
        window.UpdateLayout();
        return Dispatcher.UIThread.InvokeAsync(() => window.UpdateLayout(), DispatcherPriority.Background).GetTask();
    }

    [Fact]
    public Task DesktopHistoryRestoresNestedAndNamedOutletsAcrossSessions() => Run(async () => {
        var codec = new HistoryStateCodec(value => (string)value, text => text);
        static ScrollViewer ListPage() => new() {
            Name = "List", Content = new StackPanel { Children = {
                new Button { Name = "Pick" }, new Border { Height = 1400 }
            } }
        };
        var routes = new RouteBuilder();
        routes.Map("/p/:id").Title("父级").Component(() => new RouterView { PageTransition = null })
            .Component(ListPage, "side").Children(b => b.Map("child").Title("子级").Component(ListPage));
        routes.Map("/home").Component<Button>();
        var options = new RouterOptions { Routes = routes.Build() };
        static Window Open() => new() {
            Height = 240, Width = 480,
            Content = new UniformGridWithOutlets()
        };
        using var stream = new MemoryStream();
        await using (var router = Router.Create(options)) {
            var window = Open();
            using var desktop = router.InstallDesktop(window);
            window.Show();
            try {
                await router.PushAsync(new RouteLocation { Path = "/p/8/child", State = "草稿" });
                await LoadedAsync(window);
                Assert.Equal("父级", router.CurrentRoute.ParentTitle);
                Assert.Equal(["/p/8", "/p/8/child"], router.CurrentRoute.Breadcrumbs.Select(x => x.Path));
                var side = Assert.IsType<ScrollViewer>(router.GetView(outlet: "side"));
                var child = Assert.IsType<ScrollViewer>(router.GetView(1));
                Assert.True(Assert.IsType<StackPanel>(side.Content).Children[0].Focus());
                side.Offset = new Vector(0, 120);
                await using (router.AutoSaveHistory(snapshot => snapshot.SaveAsync(stream), codec)) {
                    // 最后一次滚动之后即关闭窗口，没有后续导航来触发 AfterEach。
                    child.Offset = new Vector(0, 320);
                }
            }
            finally { window.Close(); }
        }

        stream.Position = 0;
        var snapshot = await HistoryPersistence.LoadAsync(stream);
        Assert.NotNull(snapshot.Positions?[0]?.Focus);
        options.History = MemoryHistory.Restore(snapshot, codec);
        await using var next = Router.Create(options);
        var restoredWindow = Open();
        using var session = next.InstallDesktop(restoredWindow);
        restoredWindow.Show();
        try {
            Assert.Equal("草稿", (await next.ResumeAsync("/home")).Route.State);
            await LoadedAsync(restoredWindow);
            var side = Assert.IsType<ScrollViewer>(next.GetView(outlet: "side"));
            Assert.True(Assert.IsType<StackPanel>(side.Content).Children[0].IsFocused);
            Assert.Equal(120, side.Offset.Y);
            Assert.Equal(320, Assert.IsType<ScrollViewer>(next.GetView(1)).Offset.Y);
            await next.ReplaceAsync("/home");
            Assert.Null(next.History.Export().Positions![0]);
        }
        finally { restoredWindow.Close(); }
    });

    private sealed class UniformGridWithOutlets : Grid {
        public UniformGridWithOutlets() {
            ColumnDefinitions = new ColumnDefinitions("*,*");
            var side = new RouterView { Outlet = "side", PageTransition = null };
            SetColumn(side, 1);
            Children.Add(new RouterView { PageTransition = null });
            Children.Add(side);
        }
    }

    [Fact]
    public Task ShortcutFilterProgressAndTimingsRespectWindowScope() => Run(async () => {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var router = Router.Create(b => {
            b.Map("/").Component<Button>();
            b.Map("/slow").ComponentAsync(async _ => { await gate.Task; return new TextBox(); })
                .Pending(_ => new Border());
        });
        var bar = new RouterProgress { Delay = TimeSpan.FromMilliseconds(30) };
        var timing = new RouterTimingPanel();
        var window = new Window { Content = new StackPanel { Children = {
            bar, timing, new RouterView { PageTransition = null }
        } } };
        using var desktop = router.InstallDesktop(window);
        window.Show();
        try {
            await router.PushAsync("/");
            Assert.False(bar.IsVisible);
            var loading = router.PushAsync("/slow");
            Assert.False(bar.IsVisible);
            Assert.IsType<Border>(((IRouteNavigator)router).NavigationFeedback);
            await Task.Delay(100);
            Assert.True(bar.IsVisible);
            gate.SetResult();
            await loading;
            Assert.False(bar.IsVisible);
            Assert.Contains("Success", timing.Text);
            await LoadedAsync(window);
            Assert.True(router.GetView()!.Focus());
            window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.Alt);
            window.KeyReleaseQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.Alt);
            Assert.Equal("/slow", router.CurrentRoute.Path);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task RenderedFrameReturnsToOriginalAfterSharedElementAndBack() => Run(async () => {
        static Control Cover(IBrush brush, HorizontalAlignment alignment) => new Border {
            Background = Brushes.White, Child = new Border {
                Width = 40, Height = 40, HorizontalAlignment = alignment, Background = brush, Name = "Cover"
            }
        };
        var transition = new SharedElementTransition { ElementName = "Cover", Duration = TimeSpan.FromMilliseconds(40) };
        await using var router = Router.Create(b => {
            b.Map("/a").Component(() => Cover(Brushes.Blue, HorizontalAlignment.Left)).Transition(transition);
            b.Map("/b").Component(() => Cover(Brushes.Red, HorizontalAlignment.Right)).Transition(transition);
        });
        var window = new Window { Width = 240, Height = 120, Content = new RouterView {
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch
        } };
        using var desktop = router.InstallDesktop(window);
        window.Show();
        async Task<byte[]> Frame() {
            await LoadedAsync(window);
            await Task.Delay(180);
            using var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            using var data = new MemoryStream();
            frame.Save(data, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            return data.ToArray();
        }
        try {
            await router.PushAsync("/a");
            var initial = await Frame();
            await router.PushAsync("/b");
            var changed = await Frame();
            Assert.False(initial.SequenceEqual(changed));
            await router.BackAsync();
            Assert.Equal(initial, await Frame());
        }
        finally { window.Close(); }
    });
}
