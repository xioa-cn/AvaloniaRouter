using System;
using System.Collections.Generic;

namespace AvaloniaRouter;

/// <summary>运行时与增量生成器共享对象地址的字段名及大小写规则。只校验外层，业务键由路由定义决定。</summary>
internal static class AddressFields {
    public const string Name = "Name", Path = "Path", Hash = "Hash", Query = "Query",
        Params = "Params", State = "State", Force = "Force";

    private static readonly Dictionary<string, string> Known = new(StringComparer.OrdinalIgnoreCase) {
        [Name] = Name, [Path] = Path, [Hash] = Hash, [Query] = Query,
        [Params] = Params, [State] = State, [Force] = Force
    };

    /// <param name="name">代码中的属性名称，未知字段返回 null。</param>
    public static string? Normalize(string name) => Known.TryGetValue(name, out var field) ? field : null;
}
