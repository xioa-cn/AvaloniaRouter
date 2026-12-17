# 路径匹配

路由表按匹配优先级选择页面。固定路径优先于动态段，有约束的参数优先于普通参数。别名保留访问地址，重定向会切换到目标地址。

| 模板 | 含义 | 示例 |
| --- | --- | --- |
| /users/new | 固定路径 | /users/new |
| /users/:id | 一个必填路径段 | /users/42 |
| /users/:id(\d+) | 只接受数字 | /users/1001 |
| /docs/:slug? | 可省略的单段 | /docs |
| /files/:parts+ | 至少一个路径段 | /files/src/main |
| /files/:parts* | 零个或多个路径段 | /files |
| /:pathMatch(.*)* | 匹配剩余地址 | /unknown/path |

## 别名、重定向和兜底

```csharp
routes.Redirect("/", "/home");
routes.Map("/home").Component<HomeView>().Name("Home").Alias("/start");
routes.Map(@"/users/:id(\d+)").Controller<UserViewModel>().Component<UserView>();
routes.Fallback<MissingView>();
```

访问 /start 时路径仍是 /start，但匹配到 Home。访问 / 时最终地址为 /home，历史只新增最终目标。没有兜底记录时，匹配失败的导航返回 NavigationStatus.NotFound。

## 用 Resolve 检查冲突

下面的路由表只研究地址，省略了页面。使用真实界面时给需要显示的记录补上 Component。

```csharp
await using var router = Router.Create(routes =>
{
    routes.Map("/users/:slug").Name("Slug");
    routes.Map("/users/:id(\\d+)").Name("ById");
    routes.Map("/users/new").Name("Create");
    routes.Map("/users").Name("List");
    routes.Map("/:pathMatch(.*)*").Name("Missing");
});
var byPath = router.Resolve("/users/new"); // Create
var byName = router.Resolve(new RouteLocation
{
    Name = "Slug", Params = { ["slug"] = "new" }
}); // Slug，路径仍然是 /users/new
```

这两次得到的 FullPath 相同，但匹配记录不同。按名称导航可以精确选择记录。若要让外部链接和历史恢复也选中同一个页面，尽量不要让多个有不同业务含义的页面共用同一个实际地址。

## 模板边界

- 一个参数占据完整的路径段。`/item/prefix-:id` 的末段会被视为静态文本。需要前缀时写成 `/item/prefix/:id`。
- 正则约束运行在解码前的路径段上。不要在约束里写字面斜杠，解析器先按斜杠拆模板。用 `@"\d+"` 形式的 C# 逐字字符串可减少转义错误。
- `+` 和 `*` 用于多段，`?` 用于可选单段。参数名在整条父子链中要避免重复，匹配后同名键会被后面的捕获覆盖。
- 默认忽略大小写和末尾斜杠。`.Sensitive()` 和 `.Strict()` 作用于该记录的完整模板。一个子记录没有显式设置时使用全局配置。
- `.Alias("/people/:id")` 请保留主模板的参数名及语义。访问别名后再通过名称导航会回到主模板。
- 注册兜底页后，未知路径通常是成功导航到 MissingView。未知的命名目标依旧无法按名称解析。

## 路径何时变成绝对地址

假设当前路径是 `/teams/7/users/42`。传入 `"43"` 得到 `/teams/7/users/43`，传入 `"../settings"` 得到 `/teams/7/settings`。以斜杠开头的字符串直接作为绝对路径使用。注册子路由时的相对路径跟随父模板拼接，发起相对导航时使用当前实际地址的目录。

<!-- repository-links -->

---

**对照源码**　[RouteMatcher.cs](../AvaloniaRouter/Matching/RouteMatcher.cs)

[← 导航与历史](navigation.md)　[文档目录](../README.md)　[参数与查询 →](parameters.md)
