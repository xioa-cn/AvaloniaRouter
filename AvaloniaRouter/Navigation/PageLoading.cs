using Avalonia.Controls;

namespace AvaloniaRouter;

/// <summary>按类型声明延迟加载入口，支持显式依赖和 Native AOT，无需程序集扫描。</summary>
public interface IRouteViewModule {
    /// <summary>由实现方按需取得模块资源、创建控件，并将其交给路由器管理。</summary>
    /// <param name="context">可用服务工厂、目标路由和取消令牌。</param>
    static abstract Task<Control> LoadAsync(RouteFactoryContext context);
}

/// <summary>由生成器按类型调用的装配后守卫，无需反射或实例化。</summary>
public interface IRoutePageGuard {
    /// <summary>读取真实页面和控制器，决定是否允许提交。</summary>
    /// <param name="context">进入上下文和取消令牌。</param>
    static abstract Task<NavigationGuardResult> BeforePageEnterAsync(RouteEnterContext context);
}

/// <summary>页面已经装配完毕但尚未提交参数和历史，可检查或初始化真实控制器。</summary>
public sealed class RouteEnterContext {
    internal RouteEnterContext(RouteContext target, RouteContext from, RoutePage page, CancellationToken token) {
        To = target;
        From = from;
        CancellationToken = token;
        Views = page.Views.AsReadOnly();
    }
    public RouteContext To { get; }
    public RouteContext From { get; }
    public CancellationToken CancellationToken { get; }
    public IReadOnlyDictionary<string, Control> Views { get; }
    /// <summary>取得指定出口的模型，不存在或类型不匹配时返回 null。</summary>
    /// <param name="outlet">默认或命名出口。</param>
    public T? Controller<T>(string outlet = "default") where T : class =>
        Views.GetValueOrDefault(outlet)?.DataContext as T;
}

/// <summary>加载失败时用于构建错误视图，不将错误地址提交到历史。</summary>
/// <param name="Route">失败的目标。</param>
/// <param name="Error">最后一次加载异常。</param>
/// <param name="RetryAsync">重新开始原导航，重新执行守卫。</param>
public sealed record RouteLoadError(RouteContext Route, Exception Error, Func<Task<NavigationResult>> RetryAsync);

internal sealed record LoadOptions {
    public Func<RouteContext, Control>? Pending { get; init; }
    public Func<RouteLoadError, Control>? Error { get; init; }
    public Func<RouteEnterContext, Task<NavigationGuardResult>>[] Enter { get; init; } = Array.Empty<Func<RouteEnterContext, Task<NavigationGuardResult>>>();
    public bool RetryConfigured { get; init; }
    public int Retries { get; init; }
    public TimeSpan Delay { get; init; }
    public Func<Exception, bool>? ShouldRetry { get; init; }
}

public abstract partial class RouteBuilderBase<TSelf> {
    /// <summary>通过静态模块入口按需加载默认页面。</summary>
    /// <typeparam name="TModule">实现 IRouteViewModule 的模块类型。</typeparam>
    public TSelf ComponentModule<TModule>() where TModule : IRouteViewModule =>
        ComponentAsync(TModule.LoadAsync);

    /// <summary>在异步加载期间显示临时控件，保留原路由和历史。</summary>
    /// <param name="factory">为本次导航生成临时视图的委托。</param>
    public TSelf Pending(Func<RouteContext, Control> factory) {
        ArgumentNullException.ThrowIfNull(factory);
        if (Record.Load.Pending != null) throw new InvalidOperationException(RouterMessages.Format(RouterMessage.DuplicatePending, Record.Path));
        Record.Load = Record.Load with { Pending = factory };
        return Self;
    }

    /// <summary>最后一次加载失败时显示临时错误视图。</summary>
    /// <param name="factory">接收目标、异常和重试方法。</param>
    public TSelf ErrorView(Func<RouteLoadError, Control> factory) {
        ArgumentNullException.ThrowIfNull(factory);
        if (Record.Load.Error != null) throw new InvalidOperationException(RouterMessages.Format(RouterMessage.DuplicateErrorView, Record.Path));
        Record.Load = Record.Load with { Error = factory };
        return Self;
    }

    /// <summary>仅重试页面装配步骤，失败的半成品在重试前释放。取消不会重试。</summary>
    /// <param name="retries">首次失败后允许的额外尝试次数。</param>
    /// <param name="delay">重试间隔，默认立即重试。</param>
    /// <param name="shouldRetry">用于筛选暂时性异常，默认允许非取消异常。</param>
    public TSelf RetryLoad(int retries, TimeSpan delay = default, Func<Exception, bool>? shouldRetry = null) {
        ArgumentOutOfRangeException.ThrowIfNegative(retries);
        ArgumentOutOfRangeException.ThrowIfLessThan(delay, TimeSpan.Zero);
        if (Record.Load.RetryConfigured) throw new InvalidOperationException(RouterMessages.Format(RouterMessage.DuplicateRetry, Record.Path));
        Record.Load = Record.Load with { RetryConfigured = true, Retries = retries, Delay = delay, ShouldRetry = shouldRetry };
        return Self;
    }

    /// <summary>按声明顺序追加静态页面守卫。</summary>
    /// <typeparam name="TGuard">实现 IRoutePageGuard 的守卫类型。</typeparam>
    public TSelf BeforePageEnter<TGuard>() where TGuard : IRoutePageGuard =>
        BeforePageEnter(TGuard.BeforePageEnterAsync);

    /// <summary>在页面工厂与接口进入守卫之后、全局解析守卫之前检查新进入的实例。</summary>
    /// <param name="guard">可访问所有出口、控制器与导航令牌的回调。</param>
    public TSelf BeforePageEnter(Func<RouteEnterContext, Task<NavigationGuardResult>> guard) {
        ArgumentNullException.ThrowIfNull(guard);
        Record.Load = Record.Load with { Enter = [.. Record.Load.Enter, guard] };
        return Self;
    }
}

public sealed partial class Router {
    /// <summary>临时加载或错误内容，由根默认 RouterView 展示，不改变 GetView 返回的已提交页面。</summary>
    public Control? NavigationFeedback { get; private set; }

    private void ShowFeedback(Control? content) {
        if (NavigationFeedback == content) return;
        // 临时页面会移走根出口，先记录旧页位置，不能依赖控件订阅属性变化的先后顺序。
        if (content != null && NavigationFeedback == null) Report(() => DesktopHistory.BeforeFeedback(History));
        NavigationFeedback = content;
        Notify(nameof(NavigationFeedback));
    }

    /// <summary>普通导航与预加载共用重试路径，已成功装配的祖先不重复创建。</summary>
    /// <param name="page">当前待创建的页面。</param>
    /// <param name="target">最终解析的目标。</param>
    /// <param name="token">导航或预加载的取消令牌。</param>
    private async Task<RoutePage> LoadPageAsync(RoutePage page, RouteContext target, CancellationToken token) {
        var options = page.Record.Policy.Load;
        for (int attempt = 0; ; attempt++) {
            token.ThrowIfCancellationRequested();
            try {
                await page.LoadAsync(new(this, target, _factory, token));
                return page;
            }
            catch (Exception error) {
                await ReleaseAsync([page]);
                if (error is OperationCanceledException || token.IsCancellationRequested ||
                    attempt >= options.Retries || options.ShouldRetry?.Invoke(error) == false) throw;
                await Task.Delay(options.Delay, token);
                page = new RoutePage(page.Record, page.Key) { Path = page.Path, PreloadedFor = page.PreloadedFor };
            }
        }
    }
}
