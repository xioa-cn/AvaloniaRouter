# 故障排查手册

排查导航时先获取返回结果。界面保持不变可能源于守卫、重复地址、异常或出口没有正确挂载。建议先打印一份最小诊断信息，并在本地调试时注意查询参数是否含敏感数据。

```csharp
var result = await router.Push("/user/42");
Console.WriteLine($"请求结果 {result.Status}");
Console.WriteLine($"当前地址 {router.CurrentRoute.FullPath}");
Console.WriteLine($"历史位置 {router.History.Index}，共 {router.History.Count} 项");
Console.WriteLine($"离屏层数 {router.Cache.Count}");
if (result.Error != null) Console.WriteLine(result.Error);
for (int i = 0; i < router.CurrentRoute.Matched.Count; i++)
{
    var item = router.CurrentRoute.Matched[i];
    Console.WriteLine($"{i} {item.Name} {item.Path} → {router.CurrentRoute.MatchedPaths[i]}");
}
```

## 第一步　能否正确解析

| 症状 | 先检查 | 修正方式 |
| --- | --- | --- |
| Resolve 抛 KeyNotFoundException | HasRoute、实际模板与约束 | 核对 Name 大小写、数字约束和父参数 |
| 导航成功却总是 MissingView | 最后一个匹配记录 | 检查具体路由是否注册及地址是否正确 |
| Name 能进入，复制路径后变了 | 静态段和动态段冲突 | 分离业务地址，检查稳定排序 |
| 只改查询后旧键消失 | Query 会整体替换当前查询 | 显式携带保留项，多值用 QueryArrays |
| 重复参数中斜杠丢失 | 是否传了单个字符串 | 使用 ParamArrays，读取 GetParams |
| RedirectLoop | RedirectedFrom、最终目标和所有 Redirect | 排查 A 到 B 再回 A，登录页需能直接访问 |

## 第二步　请求是否真的提交

- Duplicate 表示地址、状态和匹配链相同。想刷新业务数据，优先调用业务刷新命令。需要重复执行路由流程时传 Force，它不会强制重新构造控件。
- Cancelled 时看最后到达的守卫、调用方令牌和等待期间缓存是否被清空。切换子页面可能由父层的更新守卫拒绝。
- Superseded 时检查是否有两处代码同时导航，例如 RouterLink 又绑定了发起导航的 Command，或路由表在异步等待期间发生变化。
- IsReadyAsync 一直等待时检查是否发起了首次 Push 或 Replace。Install、Resolve 和 PreloadAsync 都不会使路由器就绪。
- 遇到“提交期间禁止重入导航”时检查属性 setter、生命周期和 CurrentRoute 通知。改用守卫重定向，或等待上一个导航结束再发起下一次。
- MatchTimeout 表示目标模板超过正则时间限制。检查 Error 中的 Pattern 以及重复嵌套的约束。
- NotFound 与 Error 请读取 Error。PropertyInfo 写入失败时还要展开 InnerException。对象转换、Resolve 和预加载异常需要从调用处捕获。

## 第三步　控件是否被正确挂载

| 症状 | 检查位置 | 下一步 |
| --- | --- | --- |
| 根出口空白 | Router.GetInstance(window) | 核对是否在正确根元素 Install |
| 第三级控件为空 | GetView(2)、MatchedPaths | 查父页是否有 RouterView，是否有无组件父层 |
| 指定了名字仍不显示 | Outlet 与注册名 | 检查大小写，x:Name 不参与路由匹配 |
| already has a visual parent | 控件的可视父级和控件来源 | 排除多个出口共用实例，再查转场中旧呈现器 |
| 模板内拿不到 VM | ContentTemplate 的 DataContext | 模板绑定 RouteViewContext.Component |
| 深层控件存在却读不到父模型 | 控件是否已接入逻辑树 | 确认没有独立 DataContext 覆盖继承 |

## 第四步　数据为什么没更新

1. 检查 `result.Route.Params` 和 Query 是否真的含有该键，名字区分大小写。检查值是否符合属性类型，空字符串和缺失是两种情况。
2. 看记录是否通过 Controller 声明了模型。自行给 View.DataContext 赋一个对象并不会自动把其属性登记到 _bindings。
3. 查看 BindModel 是否识别属性。属性需要公开 getter 和 setter，索引器不支持，显式 Props 会覆盖特性。不要把特性只写到生成属性背后的字段上。
4. 看 ApplyParameters 是否写入，以及是否因后续异常触发回滚。属性已变化但界面没更新时，检查 INotifyPropertyChanged、编译绑定类型和派生属性通知。
5. 如果构造参数只在第一次读取，检查 shared。已复用的层不会再次运行构造函数。移动到 OnRouteUpdate 或选择合适的复用键。

## 第五步　容器与 AOT

- “找不到服务”先核对窗口作用域的普通注册和 keyed 注册。`.Component<T>("x")` 指的是出口，`.KeyedComponent<T>("x")` 按键解析。整数 7 与字符串 "7" 是不同的服务键。
- 同一页面不同用户的草稿串用，依次确认记录的 EffectiveCache、记录实际路径、服务生命周期、是否传了已有实例。多个缓存条目仍可能指向同一个外部对象。
- 释放次数不对时检查 OwnedByRouter。DI 跟踪的对象随作用域释放，外部实例由调用方管理，普通工厂返回的可释放对象归路由器。
- 无参 UseRouter 抛错时，确认对象是否由路由器正在创建。根 VM 可直接注入 IRouter。后台任务不要依赖仍有创建作用域。
- 找不到 Routes.User 时检查生成器引用和 Route.Name。匿名 Params 异常时优先改成明确的 RouteLocation 字典验证。仅原生发布失败时，检查裁剪警告、显式注册和生成文件，再运行原生烟雾测试。

## 构造最小复现

先只保留出错的一条记录和一个空白父窗口。按顺序加回命名出口、缓存、服务工厂、异步守卫、转场。明确记录操作前后的 FullPath、History.Index、守卫执行顺序和实例是否相同。用不带 UI 的匹配测试验证路径，用 Headless 窗口验证控件父级与绑定，用原生发布检查生成与裁剪问题。

<!-- repository-links -->

---

**对照源码**　[AdvancedControlTests.cs](../AvaloniaRouter.Tests/AdvancedControlTests.cs)

[← 跟踪三级导航](trace.md)　[文档目录](../README.md)　[API 索引 →](api.md)
