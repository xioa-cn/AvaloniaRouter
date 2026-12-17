# 构建与 Native AOT

```powershell
dotnet build AvaloniaRouter.slnx
dotnet test AvaloniaRouter.Tests
dotnet run --project AvaloniaRouter.Demo -f net10.0
dotnet publish AvaloniaRouter.Demo -f net10.0 -c Release -r win-x64 -p:NativeDemo=true
```

Native AOT 示例使用 .NET 10 和编译绑定。发布后可用 `--smoke-test` 参数运行发布目录中的 AvaloniaRouter.Demo.exe，退出码 0 表示验证通过。Windows 原生发布需要 Visual C++ 工具链和 Windows SDK。

## 构建前核对

- 核心、DI、测试和 Demo 都支持 .NET 8、9、10、11。构建整个解决方案应安装能识别最高目标框架及 slnx 的 SDK。Demo 是多目标项目，运行与发布时需要用 `-f` 指定具体框架。默认测试命令覆盖四个框架，原生冒烟示例选择 .NET 10。生成器项目作为 Roslyn 分析器引用。
- 用 `dotnet --list-sdks` 和 `dotnet --list-runtimes` 确认开发机环境。桌面示例使用 Avalonia 12.1.6。仅接入核心库时无需把 Demo 或测试程序集一起部署。
- `NativeDemo=true` 是 Demo 项目用于控制 PublishAot 的 MSBuild 属性。自己的项目要配置对应 RID、原生编译工具链和 PublishAot。

## 查生成的源文件

在仓库根目录执行以下命令。输出放在 obj 下，防止生成文件被项目默认源文件通配符再次包含。

```powershell
dotnet build AvaloniaRouter.Demo -f net10.0 -c Release -p:EmitCompilerGeneratedFiles=true -p:CompilerGeneratedFilesOutputPath=obj/Generated
Get-ChildItem AvaloniaRouter.Demo/obj/Generated -Recurse -Filter "Route*.g.cs"
```

检查 Routes.g.cs 中的 MapGenerated、父子模板和命名工厂，再看 RouteValues.g.cs 的匿名参数读取器。若项目没有对应输入，生成器可以不输出该文件。诊断编号与修复方法见源码解析第 13 章。

## 分层验证

```powershell
dotnet test AvaloniaRouter.Tests -c Release --filter "FullyQualifiedName~RouterTests"
dotnet test AvaloniaRouter.Tests -c Release --filter "FullyQualifiedName~ControlTests"
dotnet test AvaloniaRouter.Tests -c Release
```

- 地址层测试只比较 RouteContext、历史和返回结果，适合先验证匹配规则。
- Headless 测试创建 Avalonia 窗口和控件。页面展示问题要同时检查控件类型、DataContext、实例引用和祖先链。
- 文档集成测试逐章加载内嵌 Markdown，验证目录、示例目标、代码块、搜索和历史前进后退。
- Windows 原生启动测试使用真实发布产物运行。它会启动 Avalonia 平台但不显示主窗口。测试不会替代人工检查字体、动画和不同 DPI 下的渲染。

```powershell
dotnet publish AvaloniaRouter.Demo -f net10.0 -c Release -r win-x64 -p:NativeDemo=true
if ($LASTEXITCODE -ne 0) { throw "发布失败" }
$exe = Resolve-Path "AvaloniaRouter.Demo/bin/Release/net10.0/win-x64/publish/AvaloniaRouter.Demo.exe"
$process = Start-Process -FilePath $exe.Path -ArgumentList "--smoke-test" -PassThru -Wait -WindowStyle Hidden
$process.ExitCode
```

## 如何定位原生检查失败

`Program.Main` 识别 smoke-test 参数，走 SetupWithoutStarting，再调用 `SmokeTest.RunAsync`。根据退出码在该文件搜索对应 return 语句，可定位到具体断言。

| 退出码示例 | 检查对象 |
| --- | --- |
| 0 | 所有原生检查通过 |
| 2、3、4、5 | 生成地址、用户参数和匿名对象导航 |
| 10 | 通过源生成 JSON 保存与读取历史 |
| 11、12、13 | 特性子路由、按键解析、三级页面和后退 |
| 14 至 17 | 项目切换、状态隔离和缓存恢复 |
| 20、21、22 | 预加载、子模型与查询绑定 |
| 29、30 | 页面离开和更新守卫 |
| 31 至 34 | 独立摘要出口、Props、多值查询和链接 |
| 35、36 | 内嵌文档逐章导航及搜索 |
| 37、38 | 混合大小写地址、自定义值类型数组、按键路由器和页面子作用域 |
| 39、40 | 匿名默认子页的具名祖先和历史快照往返 |

遇到裁剪警告时，先沿调用路径检查类型标注、反射目标是否已知，以及自定义服务工厂和序列化上下文。不要仅通过关闭警告来判断原生程序可用。

## 打包、接口基线与本地性能测试

```powershell
dotnet build AvaloniaRouter.slnx -c Release
dotnet test AvaloniaRouter.Tests -c Release --no-build
dotnet test eng/DispatcherShutdown.Tests -c Release --no-build
dotnet run --project eng/ApiBaseline -c Release
dotnet pack AvaloniaRouter.slnx -c Release --no-build -o artifacts/packages
dotnet run --project AvaloniaRouter.Benchmarks -c Release
```

Directory.Build.props 统一版本、作者、编译警告、依赖版本和目标框架。两份运行时库都生成 IntelliSense XML，所有目标启用 IsAotCompatible。`AvaloniaRouter` 把生成器放在 `analyzers/dotnet/cs`，编译时由 Roslyn 加载。`AvaloniaRouter.DependencyInjection` 通过包依赖引入核心库和生成器。两个包都包含 README、图标与 GitHub 仓库地址。Avalonia 12.1.6 的 Avalonia 包提供 Base 和 Controls 程序集，核心库不引入桌面平台包或 Microsoft DI。

eng/ApiBaseline 通过 SDK 的 Roslyn 读取测试输出目录中的两个运行时程序集，将公开和受保护签名与各项目的 PublicAPI.Shipped.txt 对比。默认检查 net10.0。确定公共 API 变更符合预期后才运行 `dotnet run --project eng/ApiBaseline -c Release -- --update` 并审查文本差异。CI 执行只读比较。

性能项目使用 30 和 1000 个不同静态首段。每个场景预热后执行五轮，报告耗时与当前线程分配的中位数。Replace 使用 Force 保证确实经过提交流程，并避免无限增长的历史记录。该项目不衡量界面布局、真实 I/O 或跨线程分配。

<!-- repository-links -->

---

**对照源码**　[SmokeTest.cs](../AvaloniaRouter.Demo/SmokeTest.cs) · [AvaloniaRouter.Demo.csproj](../AvaloniaRouter.Demo/AvaloniaRouter.Demo.csproj)

[← API 索引](api.md)　[文档目录](../README.md)
