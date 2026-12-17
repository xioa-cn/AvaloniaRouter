using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;

namespace AvaloniaRouter;

/// <summary>出口切换上下文，To.HistoryDelta 提供真实历史步数，To.IsReplace 表示替换。</summary>
public sealed record RouteTransitionContext(RouteContext From, RouteContext To, int Depth, string Outlet);

/// <summary>同名元素在两个页面中的中心位置之间移动。缺少任一元素时只进行页面淡入淡出。</summary>
public sealed class SharedElementTransition : IPageTransition {
    /// <summary>在新旧页面中用于定位共享元素的控件名。</summary>
    public required string ElementName { get; init; }
    /// <summary>位移与渐变的持续时间。</summary>
    public TimeSpan Duration { get; init; } = TimeSpan.FromMilliseconds(250);

    /// <inheritdoc/>
    public Task Start(Visual? from, Visual? to, bool forward, CancellationToken cancellationToken) {
        if (cancellationToken.IsCancellationRequested || Duration <= TimeSpan.Zero) return Task.CompletedTask;
        var oldElement = Find(from);
        var newElement = Find(to);
        var start = oldElement != null && newElement != null
            ? oldElement.TranslatePoint(new Point(oldElement.Bounds.Width / 2, oldElement.Bounds.Height / 2), newElement)
            : null;
        IPageTransition fade = new CrossFade(Duration);
        var crossFade = fade.Start(from, to, forward, cancellationToken);
        if (start == null || newElement == null) return crossFade;
        var motion = new Animation {
            Duration = Duration,
            Children = {
                Frame(0, start.Value.X - newElement.Bounds.Width / 2, start.Value.Y - newElement.Bounds.Height / 2),
                Frame(1, 0, 0)
            }
        };
        return Task.WhenAll(crossFade, motion.RunAsync(newElement, cancellationToken));

        Control? Find(Visual? host) => host?.GetVisualDescendants().OfType<Control>()
            .FirstOrDefault(c => c.Name == ElementName);
        static KeyFrame Frame(double cue, double x, double y) => new() {
            Cue = new Cue(cue),
            Setters = { new Setter(TranslateTransform.XProperty, x), new Setter(TranslateTransform.YProperty, y) }
        };
    }
}

/// <summary>同时启动离场与进场动画，两边共享转场取消令牌。</summary>
internal sealed class SplitTransition(IPageTransition exit, IPageTransition? enter) : IPageTransition {
    public Task Start(Visual? from, Visual? to, bool forward, CancellationToken cancellationToken) =>
        Task.WhenAll(exit.Start(from, null, forward, cancellationToken),
            enter?.Start(null, to, forward, cancellationToken) ?? Task.CompletedTask);
}
