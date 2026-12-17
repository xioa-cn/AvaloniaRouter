# 就绪与错误处理

```csharp
using var errors = router.OnError(error => Console.WriteLine(error.Message));
var ready = router.IsReadyAsync();
var result = await router.Replace("/home");
await ready;
```

`IsReadyAsync` 不会主动导航。其他模块可以在启动时等待窗口首屏提交，预加载不会提前结束等待。首个导航异常会传给当前等待者，守卫取消会取消等待，被新导航取代时继续等待新导航。之后可以重新调用。单个调用传入的取消令牌只影响自己的等待。首屏成功后再次调用会立即完成。`OnError` 和 `Error` 事件接收同一批异常，释放订阅即可注销。

## 将启动失败展示出来

发起首次导航的代码可以直接等待导航结果。需要等待别的模块完成首屏的代码才调用 `IsReadyAsync`。如果唯一负责启动的模块先 await 就绪再发起导航，就会一直等待。

```csharp
static async Task<string?> StartAsync(IRouter router, CancellationToken token)
{
    var result = await router.ReplaceAsync("/home", token);
    if (!result.Succeeded)
        return result.Error?.Message ?? result.Status.ToString();

    try
    {
        await router.PreloadAsync(token);
        return null;
    }
    catch (OperationCanceledException) when (token.IsCancellationRequested)
    {
        return "已停止预加载";
    }
    catch (Exception ex)
    {
        return $"首页已打开，预加载失败 {ex.Message}";
    }
}
```

## 错误由谁接收

| 场合 | 如何观察 |
| --- | --- |
| Resolve 未知名称或未知路径 | 直接抛出 KeyNotFoundException |
| Push 解析时找不到目标 | 返回 NotFound，附带异常，OnError 收到通知 |
| 输入对象在转换时无效 | 在进入导航事务之前就可能抛出 ArgumentException |
| 守卫返回 Cancel | 返回 Cancelled，通常没有异常 |
| 加载、转换或历史提交抛错 | 返回 Error，检查 Error 和 InnerException |
| 提交后的生命周期或清理抛错 | OnError 接收，成功导航不会因此变回失败 |
| 正则匹配超时 | 导航返回 MatchTimeout，Error 保存 RegexMatchTimeoutException |
| 提交时重入导航 | 调用点同步抛出 InvalidOperationException，不产生内层结果 |
| 显式 PreloadAsync 失败 | 等待方直接捕获异常，当前地址不变 |

`AfterEach` 只观察进入导航流程的请求。Go 越界与链接拦截的重复点击会提前返回。同步提交中的重入、释放后的调用都会直接抛异常。需要完整日志时，同时记录调用点异常和返回的 NavigationResult。

按钮、链接和命令通过 `ObserveNavigationAsync` 观察同步抛错和任务异常。`Notify` 与 `ReportError` 逐个调用订阅者，单个处理程序失败不阻断其他观察者。未订阅 Error 时调用 Trace.TraceError，订阅者自身抛错也会写入 Trace。生产环境建议显式订阅 OnError 并连接日志系统。

<!-- repository-links -->

---

**对照源码**　[Contracts.cs](../AvaloniaRouter/Navigation/Contracts.cs) · [NavigationPipeline.cs](../AvaloniaRouter/Navigation/NavigationPipeline.cs)

[← 命名出口与 Props](outlets.md)　[文档目录](../README.md)　[自定义匹配与历史 →](options.md)
