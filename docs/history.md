# 11　历史游标与持久化

`History/MemoryHistory.cs` 把导航历史表示为 RouteLocation 列表和一个整数 Index。它只负责“去哪里”和“游标在哪”。显示过的 View 或 ViewModel 由活动链和缓存管理，后退可以回到相同地址，却不保证得到同一个对象。

## 1. 先查目标，再决定移动

空历史 Count 为 0，Index 为 -1。`At(delta)` 用 long 计算当前位置加上偏移量，落在合法范围内才返回对应项。它不改变状态。Current 相当于 At(0)。CanGoBack 和 CanGoForward 分别取决于 At(-1) 和 At(1)。

GoAsync 如果越界，立即返回 OutOfRange，不发起匹配和守卫。否则把查询到的目标与 delta 一起交给 NavigateCoreAsync。若用户拒绝离开，原有游标不动。`Go(0)` 也要重新判断重复目标，不能把它当作无条件刷新。

## 2. Commit 的三个分支

源码摘录如下。注意这里存储的是重定向后的最终 FullPath 和 State。

```csharp
var entry = new RouteLocation { Path = route.FullPath, State = route.State };
if (delta.HasValue) Index += delta.Value;
if ((delta.HasValue || replace) && Index >= 0) _entries[Index] = entry;
else
{
    _entries.RemoveRange(Index + 1, Count - Index - 1);
    _entries.Add(entry);
    Index++;
}
```

- delta 有值时移动游标并覆盖落点。历史中的旧地址若重定向到新版地址，该槽位更新为新版地址。
- Replace 在已有记录时只覆盖当前位置，不删除后面的分支。空历史没有可覆盖的记录，会走追加分支。
- 普通 Push 从当前位置之后开始移除前进分支，然后追加新项。

## 3. 用表格推演 Replace

| 操作 | 历史列表 | Index |
| --- | --- | --- |
| Replace("/a") | [a] | 0 |
| Push("/b") | [a, b] | 1 |
| Push("/c") | [a, b, c] | 2 |
| Back() | [a, b, c] | 1 |
| Replace("/d") | [a, d, c] | 1 |
| Forward() | [a, d, c] | 2 |
| Go(-2) | [a, d, c] | 0 |
| Push("/e") | [a, e] | 1 |

d 覆盖的是 b，所以无法再通过这段历史回到 b。此时旧的 a 与 c 仍保留。最后一步才丢掉前进分支。若 Go(-2) 被取消，最后一次 Push 将发生在 c 后面。

## 4. 导出、恢复和再次匹配

`Export` 创建 HistorySnapshot，只有 Index 和 Paths。SaveAsync 使用 `HistoryJsonContext.Default.HistorySnapshot` 写出 JSON，示意如下。

```json
{"Index":1,"Paths":["/home","/user/42?tab=activity","/search"]}
```

LoadAsync 反序列化并调用 Restore。Restore 校验每个地址非空且以斜杠开头，非空历史的游标位于有效范围内，空历史游标为 -1。它不会提前验证新版本路由表是否存在这些页面。

创建 RouterOptions 时传入恢复的 history，注册守卫后调用 `await router.ReplaceAsync(history.Current!)`，空历史先选择首页。仅恢复 history 后，CurrentRoute 仍是空快照。第一次 Replace 会执行新版本的解析和权限判断，并覆盖当前槽位，保留原有前进分支。

## 5. 持久化与运行时差异

MemoryHistory 在内存里也只把 FullPath 和 State 放入新条目，不保存命名目标的 Name。若动态路由已替换，或命名选择的参数页与固定路径重叠，后退时按路径重新匹配可能选中另一条记录。默认保存时 State 不进 JSON，恢复后 GetState 会返回默认值。查询和锚点会被保存，避免写入密钥或凭据。

## 6. 自定义历史必须满足的约定

接口全名为 `AvaloniaRouter.IRouterHistory`。实现 Index、Count、At 和 Commit。At 不得提前移动游标。Commit 是同步提交区的一部分，成功时一次性发布列表和位置，失败时保持原样。长时间磁盘 I/O 放到成功之后执行。若项目需要自定义导出格式，还应检查默认 Export 对 Path 的要求。

在 `RouterTests.HistoryMovesOnlyAfterSuccessfulNavigation`、`StreamsContainAddressesButNoState` 和 `CustomHistoryFailureRollsBackPropsAndKeepsCurrentPage` 中验证这些约定。

## 7. 显式保存 State 与自动保存

```csharp
// 示例只允许字符串状态。复杂业务对象可用 HistoryStateCodec.Json(AppJsonContext.Default.Draft)。
var codec = new HistoryStateCodec(state => (string)state, text => text);
var snapshot = await HistoryPersistence.LoadAsync(input);
var history = MemoryHistory.Restore(snapshot, codec);
await using var router = Router.Create(new RouterOptions { Routes = routes.Build(), History = history });
// 先安装权限守卫，再恢复当前项。
await using var saves = router.AutoSaveHistory(async current =>
{
    await using var output = File.Create(tempFile);
    await current.SaveAsync(output);
}, codec);
var result = await router.ResumeAsync("/home");
```

示例假设 input 指向已存在的历史文件，tempFile 是单独的输出路径。首次运行没有文件时使用空 MemoryHistory。实际应用应在临时文件成功写完并关闭后再原子替换正式文件。成功提交后立即生成快照并排队写入，失败导航不会保存，异步释放 saves 会等待已排队写入结束。保存异常通过 OnError 或 Trace 报告。多窗口应分别指定存储目标。

`router.History.Capture(codec)` 通过 At 按槽位提取状态，States 与 Paths 数量必须一致。`snapshot.Entries(codec)` 会校验所有地址、游标和状态数组并返回 RouteLocation 数组，自定义历史可以一次性接管数组和 Index。省略 codec 会忽略状态。避免保存口令、服务对象、控件及动态类型名。

<!-- repository-links -->

---

**对照源码**　[HistoryPersistence.cs](../AvaloniaRouter/History/HistoryPersistence.cs) · [MemoryHistory.cs](../AvaloniaRouter/History/MemoryHistory.cs) · [RouterTests.cs](../AvaloniaRouter.Tests/RouterTests.cs) · [AdvancedControlTests.cs](../AvaloniaRouter.Tests/AdvancedControlTests.cs)

[← 10　预加载与缓存淘汰](cache.md)　[文档目录](../README.md)　[12　动态路由与并发 →](mutation.md)
