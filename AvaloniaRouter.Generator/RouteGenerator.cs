using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace AvaloniaRouter.Generator;

/// <summary>编译期提取路由特性，生成显式泛型注册代码与命名路由工厂，运行时无需扫描程序集。</summary>
[Generator]
public sealed class RouteGenerator : IIncrementalGenerator
{
    private static readonly DiagnosticDescriptor InvalidName = new DiagnosticDescriptor("AR001", "路由名称错误",
        "路由名 {0} 必须是唯一且有效的 C# 方法名", "Routing", DiagnosticSeverity.Error, true);
    private static readonly DiagnosticDescriptor InvalidPair = new DiagnosticDescriptor("AR002", "无法匹配路由页面",
        "{0} 的路由配置无效。视图模型请使用 XxxViewModel 和 XxxView 命名或指定 View = typeof(页面)，仅控件可指定 ViewModel",
        "Routing", DiagnosticSeverity.Error, true);
    private static readonly DiagnosticDescriptor MissingParent = new DiagnosticDescriptor("AR003", "找不到父路由",
        "父类型 {0} 必须在当前项目中标记 Route 特性", "Routing", DiagnosticSeverity.Error, true);
    private static readonly DiagnosticDescriptor ParentCycle = new DiagnosticDescriptor("AR004", "父路由循环",
        "路由 {0} 的父级链存在循环，请检查 Parent 配置", "Routing", DiagnosticSeverity.Error, true);
    private static readonly DiagnosticDescriptor MissingController = new DiagnosticDescriptor("AR005", "缺少主控制器",
        "路由 {0} 设置了 ControllerKey，请同时指定 ViewModel 或把 Route 标在视图模型上",
        "Routing", DiagnosticSeverity.Error, true);

    /// <param name="context">Roslyn 提供的增量生成器上下文。</param>
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var pages = context.SyntaxProvider.ForAttributeWithMetadataName(
            "AvaloniaRouter.RouteAttribute", static (node, _) => node is ClassDeclarationSyntax,
            static (ctx, _) => (INamedTypeSymbol)ctx.TargetSymbol);
        context.RegisterSourceOutput(pages.Collect(), static (output, types) =>
        {
            if (types.IsEmpty) return;
            var registrations = new StringBuilder();
            var factories = new StringBuilder();
            var names = new HashSet<string>();
            var nodes = new Dictionary<INamedTypeSymbol, RouteNode>(SymbolEqualityComparer.Default);
            foreach (var type in types)
            {
                var attributes = type.GetAttributes();
                var route = attributes.First(a => a.AttributeClass?.ToDisplayString() == "AvaloniaRouter.RouteAttribute");
                if (route.ConstructorArguments.Length != 1 || route.ConstructorArguments[0].Value is not string path)
                    continue;
                var name = route.NamedArguments.FirstOrDefault(p => p.Key == "Name").Value.Value as string ?? type.Name;
                var model = route.NamedArguments.FirstOrDefault(p => p.Key == "ViewModel").Value.Value as INamedTypeSymbol;
                var view = route.NamedArguments.FirstOrDefault(p => p.Key == "View").Value.Value as INamedTypeSymbol;
                var module = TypeArgument(route, "ComponentModule");
                if (module != null && (IsControl(type) || view != null || Argument(route, "ComponentKey").Value != null))
                {
                    ReportPairError(output, type);
                    continue;
                }
                if (IsControl(type))
                {
                    if (view != null)
                    {
                        ReportPairError(output, type);
                        continue;
                    }
                    view = type;
                }
                else
                {
                    if (module == null) view ??= FindView(type);
                    if (model != null || (module == null && (view == null || !IsControl(view))))
                    {
                        ReportPairError(output, type);
                        continue;
                    }
                    model = type;
                }
                if (!SyntaxFacts.IsValidIdentifier(name) || name is "Routes" or "MapGenerated" || !names.Add(name))
                {
                    output.ReportDiagnostic(Diagnostic.Create(InvalidName,
                        type.Locations.FirstOrDefault(), name));
                    continue;
                }

                var parent = route.NamedArguments.FirstOrDefault(p => p.Key == "Parent").Value.Value as INamedTypeSymbol;
                var controllerKey = route.NamedArguments.FirstOrDefault(p => p.Key == "ControllerKey").Value.Value as string;
                var componentKey = route.NamedArguments.FirstOrDefault(p => p.Key == "ComponentKey").Value.Value as string;
                if ((model == null && controllerKey != null) || attributes.Any(a =>
                    a.AttributeClass?.ToDisplayString() == "AvaloniaRouter.RouteOutletAttribute" &&
                    Argument(a, "ControllerKey").Value != null && TypeArgument(a, "ViewModel") == null))
                {
                    output.ReportDiagnostic(Diagnostic.Create(MissingController, type.Locations.FirstOrDefault(), name));
                    continue;
                }
                // 显式生成命名参数，防止字符串键被当成命名出口或实例。
                var mapping = new StringBuilder(".Map(").Append(Literal(path)).Append(")");
                if (model != null) mapping.Append(".Controller<").Append(model.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat))
                    .Append(">(").Append(controllerKey == null ? "" : "key: " + Literal(controllerKey)).Append(")");
                if (module != null) mapping.Append(".ComponentModule<").Append(module).Append(">()");
                else AppendView(mapping, view!.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), componentKey, null);
                mapping.Append(".Name(").Append(Literal(name)).Append(")");
                AppendOptions(mapping, route);
                var preloadPath = route.NamedArguments.FirstOrDefault(p => p.Key == "PreloadPath").Value.Value as string;
                var mode = route.NamedArguments.FirstOrDefault(p => p.Key == "LoadMode").Value;
                if (preloadPath != null) mapping.Append(".Preload(").Append(Literal(preloadPath)).Append(")");
                else if (mode.Value is 1) mapping.Append(".Preload()");
                foreach (var a in attributes)
                {
                    if (a.AttributeClass?.ToDisplayString() == "AvaloniaRouter.KeepAliveAttribute" && a.ConstructorArguments.Length == 1)
                        AppendCache(mapping, a);
                    if (a.AttributeClass?.ToDisplayString() == "AvaloniaRouter.RouteOutletAttribute" && a.ConstructorArguments.Length == 2)
                        AppendOutlet(mapping, a);
                    if (a.AttributeClass?.ToDisplayString() == "AvaloniaRouter.BeforePageEnterAttribute" &&
                        a.ConstructorArguments.FirstOrDefault().Value is INamedTypeSymbol guard)
                        mapping.Append(".BeforePageEnter<").Append(guard.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)).Append(">()");
                    if (a.AttributeClass?.ToDisplayString() == "AvaloniaRouter.RouteMetaAttribute" && a.ConstructorArguments.Length == 2)
                        mapping.Append(".Meta(").Append(a.ConstructorArguments[0].ToCSharpString())
                            .Append(", ").Append(a.ConstructorArguments[1].ToCSharpString()).Append(")");
                }
                nodes.Add(type, new RouteNode(name, path, parent, mapping.ToString()));
            }

            // 先收集全部声明再关联父子关系，文件顺序不影响路由表。
            foreach (var pair in nodes)
            {
                var node = pair.Value;
                if (node.Parent == null) continue;
                if (!nodes.TryGetValue(node.Parent, out var parent))
                {
                    output.ReportDiagnostic(Diagnostic.Create(MissingParent,
                        pair.Key.Locations.FirstOrDefault(), node.Parent.Name));
                    continue;
                }
                parent.Children.Add(node);
            }
            foreach (var node in nodes.Values.Where(n => n.Parent == null))
                WriteTree(node, "", 0, registrations, factories);

            // 缺失父级的后代和指向环的普通节点都不是环成员。只报告父链中实际重复的部分。
            var checkedNodes = new HashSet<RouteNode>();
            foreach (var pair in nodes.Where(p => !p.Value.Written))
            {
                var chain = new List<INamedTypeSymbol>();
                var current = pair.Key;
                while (nodes.TryGetValue(current, out var node) && node.Parent != null)
                {
                    if (!checkedNodes.Add(node))
                    {
                        var first = chain.FindIndex(t => SymbolEqualityComparer.Default.Equals(t, current));
                        if (first >= 0)
                            foreach (var member in chain.Skip(first))
                                output.ReportDiagnostic(Diagnostic.Create(ParentCycle, member.Locations.FirstOrDefault(), nodes[member].Name));
                        break;
                    }
                    chain.Add(current);
                    current = node.Parent;
                }
            }

            output.AddSource("Routes.g.cs", SourceText.From(
                "// <auto-generated/>\n#nullable enable\nnamespace AvaloniaRouter.Generated;\n" +
                "internal static class Routes\n{\n    internal static void MapGenerated(this global::AvaloniaRouter.RouteBuilder routes)\n    {\n" +
                registrations + "    }\n" + factories + "}\n", Encoding.UTF8));
        });
    }

    private static TypedConstant Argument(AttributeData data, string name) =>
        data.NamedArguments.FirstOrDefault(p => p.Key == name).Value;

    private static string? TypeArgument(AttributeData data, string name) =>
        (Argument(data, name).Value as INamedTypeSymbol)?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

    // 仅输出明确出现的命名参数。未声明 Strict/Sensitive 时必须继承路由器全局设置。
    private static void AppendOptions(StringBuilder code, AttributeData route)
    {
        foreach (var option in new[] { "Strict", "Sensitive" })
            if (Argument(route, option).Value is bool enabled)
                code.Append(".").Append(option).Append(enabled ? "(true)" : "(false)");
        var aliases = Argument(route, "Alias");
        if (aliases.Kind == TypedConstantKind.Array && !aliases.IsNull)
            code.Append(".Alias(").Append(string.Join(", ", aliases.Values.Select(v => v.ToCSharpString()))).Append(")");
        foreach (var option in new[] { "Transition", "LeaveTransition" })
            if (TypeArgument(route, option) is string transition)
                code.Append(".").Append(option).Append("(new ").Append(transition).Append("())");
        foreach (var option in new[] { "Pending", "ErrorView" })
            if (TypeArgument(route, option) is string view)
                code.Append(".").Append(option).Append("(static ctx => new ").Append(view).Append(" { DataContext = ctx })");
        if (Argument(route, "RetryLoad").Value != null || Argument(route, "RetryDelayMilliseconds").Value != null)
            code.Append(".RetryLoad(").Append(Argument(route, "RetryLoad").Value ?? 0).Append(", global::System.TimeSpan.FromMilliseconds(")
                .Append(Argument(route, "RetryDelayMilliseconds").Value ?? 0).Append("))");
    }

    private static void AppendCache(StringBuilder code, AttributeData cache)
    {
        code.Append(".KeepAlive((global::AvaloniaRouter.CacheMode)").Append(cache.ConstructorArguments[0].Value).Append(")");
        var ttl = Argument(cache, "TtlSeconds").Value;
        var quota = Argument(cache, "Quota").Value;
        if (ttl != null || quota != null)
            code.Append(".Cache(new global::AvaloniaRouter.RouteCacheRule(")
                .Append(ttl == null ? "null" : "global::System.TimeSpan.FromSeconds(" + ttl + ")")
                .Append(", ").Append(quota ?? "null").Append("))");
    }

    private static void AppendView(StringBuilder code, string view, string? key, string? outlet)
    {
        code.Append(key == null ? ".Component<" : ".KeyedComponent<").Append(view).Append(">(");
        if (key != null) code.Append(Literal(key));
        if (outlet != null) code.Append(key == null ? "" : ", ").Append(outlet);
        code.Append(")");
    }

    private static void AppendOutlet(StringBuilder code, AttributeData outlet)
    {
        if (outlet.ConstructorArguments[1].Value is not INamedTypeSymbol view) return;
        var name = outlet.ConstructorArguments[0].ToCSharpString();
        var model = TypeArgument(outlet, "ViewModel");
        if (model != null)
        {
            code.Append(".Outlet(").Append(name).Append(", slot => slot.Controller<").Append(model).Append(">(");
            if (Argument(outlet, "ControllerKey").Value is string key) code.Append("key: ").Append(Literal(key));
            code.Append(")");
        }
        AppendView(code, view.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            Argument(outlet, "ComponentKey").Value as string, model == null ? name : null);
        if (model != null) code.Append(")");
    }

    private sealed class RouteNode(string name, string path, INamedTypeSymbol? parent, string mapping)
    {
        public string Name { get; } = name;
        public string Path { get; } = path;
        public INamedTypeSymbol? Parent { get; } = parent;
        public string Mapping { get; } = mapping;
        public List<RouteNode> Children { get; } = new();
        public bool Written { get; set; }
    }

    /// <summary>生成嵌套 Children 调用。注册使用原始模板，强类型导航使用完整模板以继承父级参数。</summary>
    /// <param name="node">当前路由节点。</param>
    /// <param name="parentPath">父级完整路径模板。</param>
    /// <param name="depth">根节点深度为零，每层使用独立的构建器变量。</param>
    /// <param name="registrations">路由表注册代码。</param>
    /// <param name="factories">强类型地址工厂代码。</param>
    private static void WriteTree(RouteNode node, string parentPath, int depth, StringBuilder registrations, StringBuilder factories)
    {
        node.Written = true;
        var path = RoutePath.Combine(parentPath, node.Path);
        WriteFactory(factories, node.Name, path);
        var indent = new string(' ', 8 + depth * 4);
        registrations.Append(indent).Append(depth == 0 ? "routes" : "level" + depth).Append(node.Mapping);
        if (node.Children.Count > 0)
        {
            registrations.Append(".Children(level").Append(depth + 1).AppendLine(" =>");
            registrations.Append(indent).AppendLine("{");
            foreach (var child in node.Children)
                WriteTree(child, path, depth + 1, registrations, factories);
            registrations.Append(indent).Append("})");
        }
        registrations.AppendLine(";");
    }

    /// <summary>只查当前程序集的约定类型，不依赖运行时反射或 ViewLocator。</summary>
    /// <param name="model">标记了 Route 的视图模型符号。</param>
    private static INamedTypeSymbol? FindView(INamedTypeSymbol model)
    {
        if (!model.Name.EndsWith("ViewModel", System.StringComparison.Ordinal)) return null;
        var viewName = model.Name.Substring(0, model.Name.Length - "Model".Length);
        var ns = model.ContainingNamespace;
        var local = ns.IsGlobalNamespace ? viewName : ns.ToDisplayString() + "." + viewName;
        var sibling = ("." + local).Replace(".ViewModels.", ".Views.").Substring(1);
        return model.ContainingAssembly.GetTypeByMetadataName(sibling)
            ?? model.ContainingAssembly.GetTypeByMetadataName(local);
    }

    private static bool IsControl(INamedTypeSymbol type)
    {
        for (INamedTypeSymbol? current = type; current != null; current = current.BaseType)
            if (current.ToDisplayString() == "Avalonia.Controls.Control") return true;
        return false;
    }

    private static void ReportPairError(SourceProductionContext output, INamedTypeSymbol type) =>
        output.ReportDiagnostic(Diagnostic.Create(InvalidPair, type.Locations.FirstOrDefault(), type.Name));

    /// <summary>必填参数排在可选参数前，纯数字约束生成 int 参数，其余按字符串处理。</summary>
    /// <param name="code">生成方法的输出缓冲区。</param>
    /// <param name="name">路由名称，同时用作工厂方法名。</param>
    /// <param name="path">包含参数占位符的原始模板。</param>
    private static void WriteFactory(StringBuilder code, string name, string path)
    {
        var segments = Regex.Matches(path, @"(?:^|/):([a-zA-Z_]\w*)(?:\(([^/]*)\))?([*?+]?)")
            .Cast<Match>().ToArray();
        WriteOverload(code, name, segments, false);
        // 保留原有斜杠分隔字符串重载。数组重载逐段编码，以支持值本身包含斜杠。
        if (segments.Any(m => m.Groups[3].Value is "+" or "*")) WriteOverload(code, name, segments, true);
    }

    private static void WriteOverload(StringBuilder code, string name, Match[] segments, bool arrays)
    {
        var args = new List<string>();
        var body = new StringBuilder();
        // 数组重载中的 * 可传空数组，避免所有参数均可选时无参调用产生歧义。
        bool Optional(Match m) => m.Groups[3].Value == "?" || (!arrays && m.Groups[3].Value == "*");
        foreach (var match in segments.OrderBy(Optional))
        {
            var key = match.Groups[1].Value;
            if (arrays && match.Groups[3].Value is "+" or "*") {
                args.Add("string[] @" + key);
                body.Append("        __route.ParamArrays[").Append(Literal(key)).Append("] = @").Append(key).AppendLine(";");
                continue;
            }
            var optional = Optional(match);
            var number = match.Groups[2].Value == @"\d+" && match.Groups[3].Value is not ("+" or "*");
            args.Add((number ? "int" : "string") + (optional ? "? " : " ") + "@" + key + (optional ? " = null" : ""));
            body.Append("        ");
            if (optional) body.Append("if (@").Append(key).Append(" != null) ");
            body.Append("__route.Params[").Append(Literal(key)).Append("] = @").Append(key);
            if (number) body.Append(optional ? ".Value" : "").Append(".ToString(global::System.Globalization.CultureInfo.InvariantCulture)");
            body.AppendLine(";");
        }
        code.Append("    internal static global::AvaloniaRouter.RouteLocation @").Append(name).Append("(")
            .Append(string.Join(", ", args)).AppendLine(")\n    {")
            .Append("        var __route = new global::AvaloniaRouter.RouteLocation { Name = ").Append(Literal(name))
            .AppendLine(" };").Append(body).AppendLine("        return __route;\n    }");
    }

    private static string Literal(string text) => SymbolDisplay.FormatLiteral(text, true);
}
