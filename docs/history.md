# 11　历史游标与持久化

`History/MemoryHistory.cs` 把导航历史表示为 RouteLocation 列表和一个整数 Index。它只负责“去哪里”和“游标在哪”。显示过的 View 或 ViewModel 由活动链和缓存管理，后退可以回到相同地址，却不保证得到同一个对象。

## 1. 先查目标，再决定移动

空历史 Count 为 0，Index 为 -1。`At(delta)` 用 long 计算当前位置加上偏移量，落在合法范围内才返回对应项。它不改变状态。Current 相当于 At(0)。CanGoBack 和 CanGoForward 分别取决于 At(-1) 和 At(1)。

GoAsync 如果越界，立即返回 OutOfRange，不发起匹配和守卫。否则把查询到的目标与 delta 一起交给 NavigateCoreAsync。若用户拒绝离开，原有游标不动。`Go(0)` 也要重新判断重复目标，不能把它当作无条件刷新。

## 2. Commit 的三个分支

Commit 在重定向结束后用最终的 RouteContext 创建历史项，保存完整地址、匹配身份和 State。

```csharp
var entry = RouteLocation.FromHistory(route);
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

`Export` 创建 HistorySnapshot，包含 Index、Paths 和可选的 Names、DescendantPaths、Positions。SaveAsync 使用 `HistoryJsonContext.Default.HistorySnapshot` 写出 JSON，示意如下。

```json
{"Index":1,"Paths":["/home","/user/42?tab=activity","/search"],"Names":["Home","User","Search"]}
```

LoadAsync 反序列化并调用 Restore。Restore 校验每个地址非空且以斜杠开头，非空历史的游标位于有效范围内，空历史游标为 -1。它不会提前验证新版本路由表是否存在这些页面。

创建 RouterOptions 时传入恢复的 history，注册守卫后调用 `await router.ReplaceAsync(history.Current!)`，空历史先选择首页。仅恢复 history 后，CurrentRoute 仍是空快照。第一次 Replace 会执行新版本的解析和权限判断，并覆盖当前槽位，保留原有前进分支。

## 5. 持久化与运行时差异

`RouteContext.Name` 始终只读最后一条匹配记录。历史项的 `Name` 则从叶子向上查找最近的具名记录。假设两个模块共享 `/same`，各自带有一个匿名默认子页。

```csharp
await using var router = Router.Create(b => {
    b.Map("/same").Name("first").Children(c => c.Map(""));
    b.Map("/same").Name("second").Children(c => c.Map("/"));
    b.Map("/home");
});
await router.PushAsync(new RouteLocation { Name = "second" });
await router.PushAsync("/home");
var result = await router.BackAsync();
// result.Route.Name 为 null，result.Route.Matched[0].Name 为 "second"。
```

后退后的快照保留了 `second` 以及它下面的一层默认页。

```json
{"Index":0,"Paths":["/same","/home"],"Names":["second",null],"DescendantPaths":[[""],null]}
```

- `Names` 和 `DescendantPaths` 存在时均与 `Paths` 逐槽对齐。具名叶子没有后续模板。匿名子页保存从具名祖先往下依次经过的子路径模板，`/` 与空路径统一写成 `""`。连续两层默认页写成 `["",""]`。非默认子页保留模板，例如 `":id"`。
- 重放时先检查名称、后续匿名层数和每层模板，再用原地址匹配候选。别名、查询、锚点和编码后的参数沿用历史地址。删除 second、删掉它的默认页或更换子页模板，原匹配链都会失效。此时导航返回 `NotFound`，游标不动。
- 整条链都匿名，或旧快照没有记录名称时，按普通路径优先级匹配。同一具名祖先下若存在模板链完全相同的匿名分支，也无法凭模板区分。需要稳定区分时给相应页面分配唯一名称。

默认保存时 State 不进 JSON，恢复后 GetState 会返回默认值。查询和锚点会被保存，避免写入密钥或凭据。

## 6. 自定义历史必须满足的约定

接口全名为 `AvaloniaRouter.IRouterHistory`。实现 Index、Count、At 和 Commit。At 不得提前移动游标。Commit 是同步提交区的一部分，成功时一次性发布列表和位置，失败时保持原样。长时间磁盘 I/O 放到成功之后执行。提交时可调用 `RouteLocation.FromHistory(route)` 创建历史项。仅传地址、叶子名称和状态的重载适用于没有匿名后代信息的情况。保留完整历史项并使用接口默认的 Export，就能自动导出匿名子页链。自定义 Export 若返回旧的 Positions，Capture 会逐槽合并，优先使用当前会话的位置，保留未接管的槽位。已经 Replace 的槽位不会复活旧的位置。若项目需要自定义导出格式，还应检查默认 Export 对 Path 的要求。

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

## 8. 恢复桌面位置

在 ResumeAsync 之前执行 `using var desktop = router.InstallDesktop(window)`。打开文档、滚动并聚焦一个具名控件后，调用 `router.History.Capture(codec)`。快照的 Positions 与 Paths 同序，分别保存焦点键和每个滚动区域的 X、Y。业务 States 使用单独的编解码器，省略它仍可以恢复位置。旧文件没有 Positions 时正常加载。

MemoryHistory.Restore 自动复制位置。自定义历史先恢复 Entries 和 Index，再调用 `history.RestorePositions(snapshot)`。方法先检查数量和游标，再通过 `At(i - Index)` 逐槽核对完整地址。若快照为该槽位保存了名称，还要核对名称及其后的匿名模板链。任何一项错序或身份不符都会抛出 `InvalidDataException`，全部原位置保持不变。

首次 ResumeAsync、后退和前进在地址与已保存的身份一致时保留位置。若守卫把请求重定向到同一地址的另一条具名记录，旧的焦点和滚动偏移会被清除。普通 Replace 清空当前位置，Push 清除被截断的前进分支。

绑定桌面行为时需要在 UI 线程抓取快照。AutoSaveHistory 在成功提交后排队写入，异步释放时若存在桌面位置还会获取最后一次滚动结果。先等待保存订阅释放，再关闭窗口、释放路由器。若代码显式管理流，保存完成后再释放流。

<!-- repository-links -->

---

**对照源码**　[HistoryPersistence.cs](../AvaloniaRouter/History/HistoryPersistence.cs) · [MemoryHistory.cs](../AvaloniaRouter/History/MemoryHistory.cs) · [HistoryIdentityTests.cs](../AvaloniaRouter.Tests/HistoryIdentityTests.cs) · [RouterTests.cs](../AvaloniaRouter.Tests/RouterTests.cs) · [AdvancedControlTests.cs](../AvaloniaRouter.Tests/AdvancedControlTests.cs)

[← 10　预加载与缓存淘汰](cache.md)　[文档目录](../README.md)　[12　动态路由与并发 →](mutation.md)
