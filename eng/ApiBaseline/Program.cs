using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

// 使用 SDK 自带 Roslyn 读取发布程序集，避免运行被检查的业务代码。默认只比较，不修改基线。
var folder = args.FirstOrDefault(arg => !arg.StartsWith("--", StringComparison.Ordinal))
    ?? "AvaloniaRouter.Tests/bin/Release/net10.0";
var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
    .Concat(Directory.GetFiles(folder, "Avalonia*.dll"))
    .DistinctBy(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase)
    .Select(p => MetadataReference.CreateFromFile(p)).ToArray();
var compilation = CSharpCompilation.Create("Check", references: references);
var format = new SymbolDisplayFormat(
    typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
    genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters | SymbolDisplayGenericsOptions.IncludeTypeConstraints,
    memberOptions: SymbolDisplayMemberOptions.IncludeType | SymbolDisplayMemberOptions.IncludeContainingType |
        SymbolDisplayMemberOptions.IncludeParameters | SymbolDisplayMemberOptions.IncludeModifiers |
        SymbolDisplayMemberOptions.IncludeAccessibility | SymbolDisplayMemberOptions.IncludeConstantValue,
    kindOptions: SymbolDisplayKindOptions.IncludeTypeKeyword | SymbolDisplayKindOptions.IncludeMemberKeyword,
    parameterOptions: SymbolDisplayParameterOptions.IncludeName | SymbolDisplayParameterOptions.IncludeType |
        SymbolDisplayParameterOptions.IncludeDefaultValue | SymbolDisplayParameterOptions.IncludeParamsRefOut |
        SymbolDisplayParameterOptions.IncludeExtensionThis,
    propertyStyle: SymbolDisplayPropertyStyle.ShowReadWriteDescriptor,
    miscellaneousOptions: SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier |
        SymbolDisplayMiscellaneousOptions.UseSpecialTypes | SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers);
int exitCode = 0;
foreach (var name in new[] { "AvaloniaRouter", "AvaloniaRouter.DependencyInjection" }) {
    var reference = references.Single(r => Path.GetFileNameWithoutExtension(r.FilePath) == name);
    var assembly = (IAssemblySymbol)compilation.GetAssemblyOrModuleSymbol(reference)!;
    var api = Members(assembly.GlobalNamespace).Order(StringComparer.Ordinal).ToArray();
    var baseline = Path.Combine(name, "PublicAPI.Shipped.txt");
    if (args.Contains("--update")) File.WriteAllLines(baseline, api);
    var expected = File.ReadAllLines(baseline);
    Console.WriteLine($"{name} 公开签名数量 {api.Length}");
    if (api.SequenceEqual(expected)) continue;
    foreach (var item in expected.Except(api)) Console.Error.WriteLine("- " + item);
    foreach (var item in api.Except(expected)) Console.Error.WriteLine("+ " + item);
    exitCode = 1;
}
return exitCode;

IEnumerable<string> Members(INamespaceOrTypeSymbol parent) {
    foreach (var member in parent.GetMembers()) {
        if (member is INamespaceSymbol ns) {
            foreach (var child in Members(ns)) yield return child;
            continue;
        }
        if (member.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Protected or Accessibility.ProtectedOrInternal))
            continue;
        if (member is IMethodSymbol { AssociatedSymbol: not null }) continue;
        var text = member.ToDisplayString(format);
        if (member is INamedTypeSymbol type) {
            if (type.BaseType != null) text += " : " + type.BaseType.ToDisplayString();
            foreach (var contract in type.Interfaces.OrderBy(t => t.ToDisplayString(), StringComparer.Ordinal))
                text += " + " + contract.ToDisplayString();
            foreach (var child in Members(type)) yield return child;
        }
        yield return text;
    }
}
