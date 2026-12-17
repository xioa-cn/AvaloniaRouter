using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.VisualTree;
using AvaloniaRouter.Demo;
using AvaloniaRouter.Demo.Models;
using AvaloniaRouter.Demo.ViewModels;
using AvaloniaRouter.Demo.Views;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AvaloniaRouter.Tests;

public sealed partial class ControlTests {
    [Fact]
    public void GuideCatalogCoversAllEmbeddedChaptersAndSearchesSource() {
        const string prefix = "AvaloniaRouter.Guide.";
        var files = typeof(GuideBook).Assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith(prefix, StringComparison.Ordinal) && name.EndsWith(".md", StringComparison.Ordinal));
        Assert.Equal(files.Order(), GuideBook.Chapters.Select(chapter => prefix + chapter.Slug + ".md").Order());
        Assert.All(GuideBook.Chapters, chapter => {
            Assert.False(string.IsNullOrWhiteSpace(chapter.Text));
            Assert.DoesNotContain("<!-- repository-links -->", chapter.Text);
            Assert.Equal(0, chapter.Text.Split('\n').Count(line => line.StartsWith("```", StringComparison.Ordinal)) % 2);
        });
        Assert.Contains(GuideBook.Search("源码解析 ApplyParameters SetValue").SelectMany(group => group.Items),
            topic => topic.Path == "/guide/binding");
        Assert.Contains(GuideBook.Search("ReleasePreviousOutlet").SelectMany(group => group.Items),
            topic => topic.Path == "/guide/render");
    }

    [Fact]
    public Task CodeCopyFeedbackStaysReadableUnderPointer() => Run(async () => {
        var sample = new CodeSample("C#", "routes.Map(\"/\")\n    .Component<HomeView>();");
        var block = new CodeBlock { DataContext = sample };
        var window = new Window { Width = 480, Height = 180, Content = block };
        window.Show();
        try {
            window.UpdateLayout();
            var button = block.GetVisualDescendants().OfType<Button>().Single();
            var label = block.FindControl<TextBlock>("CopyLabel")!;
            var width = button.Bounds.Width;
            var point = button.TranslatePoint(new Point(10, 10), window)!.Value;
            window.MouseMove(point);
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            await Task.Yield();
            window.UpdateLayout();

            Assert.Equal(sample.Code, await window.Clipboard!.TryGetTextAsync());
            Assert.Equal("已复制", label.Text);
            Assert.True(button.IsEnabled);
            Assert.Equal(width, button.Bounds.Width);
            Assert.Equal(Color.Parse("#9CFFDA"), Assert.IsAssignableFrom<ISolidColorBrush>(label.Foreground).Color);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task GuideChaptersRenderAndLinkToRegisteredExamples() => Run(async () => {
        await using var provider = DemoServices.BuildProvider();
        await using var scope = provider.CreateAsyncScope();
        var window = scope.ServiceProvider.GetRequiredService<MainWindow>();
        var vm = Assert.IsType<MainViewModel>(window.DataContext);
        var router = vm.Router;
        window.Width = window.MinWidth;
        window.Show();
        try {
            await vm.InitializeAsync();
            window.UpdateLayout();
            var outlet = window.GetVisualDescendants().OfType<RouterView>().Single(x => x.Outlet == "default");
            outlet.PageTransition = null;
            var previous = GuideBook.Home;
            foreach (var item in GuideBook.Chapters) {
                Assert.True((await router.Push(item.Path)).Succeeded);
                window.UpdateLayout();
                var page = Assert.IsType<GuideView>(router.GetView());
                var chapter = Assert.IsType<GuideViewModel>(page.DataContext);
                Assert.Same(item, chapter.Chapter);
                Assert.Same(item, vm.ActiveTopic);
                Assert.Same(previous, chapter.Previous);
                Assert.NotEmpty(chapter.Blocks);
                Assert.Contains(page.GetVisualDescendants().OfType<GuideText>(), text => text.Source?.Length > 0);
                Assert.All(page.GetVisualDescendants().OfType<GuideText>().Where(t => !t.IsCode), text =>
                    Assert.Equal(Avalonia.Media.TextWrapping.Wrap, text.TextWrapping));
                Assert.Equal(chapter.Blocks.OfType<CodeSample>().Count(),
                    page.GetVisualDescendants().OfType<CodeBlock>().Count());
                if (item.Example != null) Assert.NotNull(router.Resolve(item.Example).Meta.Title);
                Assert.True(page.Bounds.Width <= window.Width);
                previous = item;
            }
            Assert.True((await router.Back()).Succeeded);
            Assert.Equal("/guide/api", router.CurrentRoute.Path);
            Assert.True((await router.Forward()).Succeeded);
            Assert.Equal("/guide/aot", router.CurrentRoute.Path);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task GuideSearchSupportsCodeAndKeyboardNavigation() => Run(async () => {
        await using var provider = DemoServices.BuildProvider();
        await using var scope = provider.CreateAsyncScope();
        var window = scope.ServiceProvider.GetRequiredService<MainWindow>();
        var model = Assert.IsType<MainViewModel>(window.DataContext);
        window.Show();
        try {
            await model.InitializeAsync();
            window.UpdateLayout();
            window.KeyPressQwerty(PhysicalKey.K, RawInputModifiers.Control);
            window.KeyReleaseQwerty(PhysicalKey.K, RawInputModifiers.Control);
            var search = window.FindControl<TextBox>("GuideSearch")!;
            Assert.True(search.IsFocused);
            search.Text = "nothing_here_404";
            Assert.True(model.NoMatches);
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Assert.False(model.NoMatches);
            search.Text = "irouterhistory";
            Assert.Equal(["/guide/di", "/guide/options", "/guide/history"], model.Sections.SelectMany(group => group.Items).Select(t => t.Path));
            search.Text = "irouterhistory 进阶用法";
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Assert.Equal("/guide/options", model.Router.CurrentRoute.Path);
            Assert.Equal("", model.SearchText);
            Assert.True((await model.Router.Push(model.ActiveTopic.Example!)).Succeeded);
            Assert.True(model.IsExample);
            Assert.Equal("/guide/navigation", model.ActiveTopic.Example);
        }
        finally { window.Close(); }
    });
}
