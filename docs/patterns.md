# 03　模板编译与匹配排序

打开 `Matching/RouteMatcher.cs`，按构造函数、Add、Pattern 构造函数、Compare、Match 的顺序阅读。核心问题有两个。给定一个字符串地址，该选哪条记录？命中嵌套路由时，又怎样知道每一个父级究竟消费了多少路径？

## 匹配表、主模板与名称索引

| 字段 | 保存内容 | 用途 |
| --- | --- | --- |
| _patterns | 主路径和所有展开后的别名模式 | 按优先级遍历，选择第一个命中项 |
| _primary | 非别名分支的模式 | 批量预加载、仅传 Params 的反向生成 |
| _named | 区分大小写的名称到主模式的字典 | 按名称查找目标、检查重名 |

例如父模板 `/users/:id` 有别名 `/members/:id`，子模板为 `activity`。递归 Add 会处理两个父模板，并为两个分支各生成一条通向 activity 的模式。这四个候选只有两份业务记录，GetRoutes 对各候选的最后一条记录去重。子模式保存完整 Chain，所以一次正则匹配就能得到整条祖先链。

只有子模板恰好为 `/` 或空字符串时，沿用父模板、路径边界、大小写和尾斜杠规则。其他以 `/` 开头的子模板是绝对路径。它保留祖先记录，重新从根路径构造自己的模板，把父级结束位置重置到 0。父级 MatchedPaths 可能变成 `/`，也不能依赖原父模板的参数仍然存在。若父页依赖一个编号，请在绝对模板里也声明它，或改用相对模板。

## 从模板得到正则

以 `/workspace/projects/:projectId(\d+)/tasks` 为例。去掉空段后有四段，动态段索引为 2。静态文字先经过 Regex.Escape，动态段由命名捕获组保存。下面是按该例展开的表达式示意。

```text
^/workspace(?<end1>)/projects/(?<p2>\d+)(?<end3>)/tasks\z
   第一层结束 ↑                           ↑ 第二层结束
Ends = [1, 3, 4]
```

`p2` 中的 2 是模板段索引，最后用 _segments[2].Key 将结果放到 projectId 键。`end1` 和 `end3` 捕获零宽位置。Match 对实际路径做切片，最后一层直接取完整候选地址。

```text
输入      /workspace/projects/101/tasks
p2        101
paths[0]  /workspace
paths[1]  /workspace/projects/101
paths[2]  /workspace/projects/101/tasks
```

为什么不直接按父模板段数截取字符串？考虑 `/files/:parts+` 下面有子模板 `edit`，输入是 `/files/src/router/core/edit`。父模板有两段，实际父路径却有四段。只有在重复捕获完成后，才能准确读出 `/files/src/router/core` 的结束位置。空路径子记录则可能和父记录有相同的结束位置。

## 动态段的生成规则

- 默认参数约束是 `[^/]+`。写了自定义约束，就把该表达式放在捕获组内。
- `?` 把斜杠和整个捕获一起包装为可选项，缺省时不会要求额外的斜杠。
- `+` 把一个约束扩展成一个或多个斜杠分开的值。`*` 额外允许整段缺省。约束为 `.*` 时已经可以跨越路径分隔符，走专门的分支。
- 根路径 `/` 在匹配时按空串处理。非 Strict 模式会修剪目标的尾斜杠；Strict 模式把模板的尾斜杠要求保留下来。
- 正则采用 CultureInvariant，默认 IgnoreCase，单次正则匹配超时设为 200 毫秒。这个上限只限制一次正则匹配。直接 Resolve 会抛 RegexMatchTimeoutException。通过 Push 或 Replace 导航时，结果为 MatchTimeout，保留原异常和已提交页面。

## 优先级是逐段比较

| 段的种类 | 分数 | 模板例子 |
| --- | --- | --- |
| 静态 | 50 | /users/new |
| 带约束的必填单段 | 40 | `/users/:id(\d+)` |
| 普通必填单段 | 30 | /users/:slug |
| 该模板已结束 | 25 | /users |
| 可选单段 | 20 | /users/:tab? |
| 重复段 | 10 | /users/:parts+ |
| 约束恰为 .* | 0 | /users/:rest(.*)* |

`Pattern.Compare` 从左往右寻找第一次分差，分高的在前。`/users/new` 与 `/users/:slug` 比较时第一段打平，第二段 50 胜过 30。`/users` 与 `/users/:tab?` 都能匹配短地址，结束分 25 胜过 20。固定段的位置很重要，把各段相加会得到不同的结果。

各段都打平时，链更深的在前。这解释了同地址的空路径默认子页为何能胜过父页。最终平局由稳定排序保留注册顺序。同一层两个不同正则可能都得 40 分，设计时应尽量让它们互斥。

## 成本和验证

注册变更仍需遍历路由树、排序和生成快照。`_compiled` 从上一版借用同一个 RouteDefinition、同一完整模板且祖先分段位置相同的 Pattern。替换同名记录会产生新节点，新约束会重新编译。`RouteRecordSnapshot.Build` 自下而上检查每个子节点的快照，只有节点身份和所有子快照都未改变时才复用旧描述。新索引不保留旧匹配器，已卸载的记录不会被全局正则缓存长期引用。

命名目标直接使用指定主模板。对普通地址 `/team/42`，`Candidates` 先测试静态首段为 team 的候选，再测试动态首段候选。静态首段评分 50，高于任意动态段。每组保留原来的稳定排序，最终由正则判断大小写和尾斜杠。根路径和非 ASCII 首段沿用完整候选表。大量路由共享首段或都以参数开头时，最坏匹配成本仍是线性的。插件一次提供多条路由时优先使用 AddRoutes 批量发布。

对照 `RouterTests.MatchesBySpecificity`、`MatchedPathsRespectRepeatingSegmentsAliasesAndEmptyChildren`，在 Match 返回时检查捕获和 paths。再进入 `RoutePage.KeyFor`，观察这些切片如何用于缓存。

<!-- repository-links -->

---

**对照源码**　[RouteMatcher.cs](../AvaloniaRouter/Matching/RouteMatcher.cs) · [RouterTests.cs](../AvaloniaRouter.Tests/RouterTests.cs)

[← 02　从 Map 到路由表](records.md)　[文档目录](../README.md)　[04　地址解析与反向生成 →](resolve.md)
