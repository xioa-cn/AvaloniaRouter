# 自定义匹配与历史

```csharp
var routes = new RouteBuilder();
routes.Map("/Docs/").Strict().Sensitive().Component<DocsView>();
var router = Router.Create(new RouterOptions
{
    Routes = routes.Build(),
    Strict = false,
    Sensitive = false,
    ParseQuery = text => RouteQueryCodec.Parse(text.Replace(';', '&')),
    StringifyQuery = query => RouteQueryCodec.Stringify(query).Replace('&', ';'),
    History = new MemoryHistory()
});
```

`Strict` 控制路径末尾斜杠，`Sensitive` 控制大小写，可在单条路由上覆盖全局设置。查询编解码器的输入和输出均不含开头的问号，每个键对应一个字符串数组。

自定义历史实现 `IRouterHistory`，提供 `Index`、`Count`、`At(delta)` 和 `Commit(route, replace, delta)`。查询不能移动游标，提交失败时历史实现应保证内容不变。路由器会回滚已经写入的模型属性。请在注册路由器之前注册自定义历史。容器中可注册 `services.AddScoped<IRouterHistory, MyHistory>()` 替换默认内存历史。

## 将内存历史恢复到新窗口

```csharp
static async Task<Router> RestoreAsync(Stream input, RouteBuilder builder)
{
    var history = await MemoryHistory.LoadAsync(input);
    var router = Router.Create(new RouterOptions
    {
        History = history,
        Routes = builder.Build()
    });
    try
    {
        var target = history.Current ?? new RouteLocation { Path = "/home" };
        var first = await router.ReplaceAsync(target);
        if (!first.Succeeded)
            throw new InvalidOperationException($"恢复失败 {first.Status}", first.Error);
        return router;
    }
    catch
    {
        await router.DisposeAsync();
        throw;
    }
}
```

这个例子假设页面可由默认工厂构造。若有权限守卫，请在第一次 Replace 前注册。返回值由窗口接管，调用 Install 并在关闭时释放。输入流需定位到 JSON 开头，调用方负责关闭。文件丢失、损坏或旧版本地址已删除时，可以退回新历史和安全的首页。

## 保存和定制

```csharp
await using var buffer = new MemoryStream();
await router.History.SaveAsync(buffer);
buffer.Position = 0;
var copy = await MemoryHistory.LoadAsync(buffer);
var preview = copy.Current?.Path;
```

在成功提交后保存，或在应用关闭前完成最后一次保存。需要落盘时先写临时文件，完成后再替换原文件。检查查询串是否含有不宜持久化的数据。

自定义查询编码器要保证相同输入有稳定输出。重复键必须保序，键和值分别转义。测试空值、带加号的词、中文和包含分隔符的值。不同的序列化顺序可能生成不同 FullPath，影响重复导航判断和 ByFullPath 缓存。

<!-- repository-links -->

---

**对照源码**　[MemoryHistory.cs](../AvaloniaRouter/History/MemoryHistory.cs)

[← 就绪与错误处理](ready.md)　[文档目录](../README.md)　[01　一次导航的全貌 →](architecture.md)
