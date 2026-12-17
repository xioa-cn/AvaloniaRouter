namespace AvaloniaRouter;

/// <summary>运行时匹配器和编译期地址生成器共用的路径拼接规则。</summary>
internal static class RoutePath {
    /// <summary>仅在有父记录时，这两种写法表示同一个本级首页。</summary>
    /// <param name="path">子记录声明的路径。</param>
    internal static bool IsIndex(string path) => path is "" or "/";

    /// <summary>首页沿用完整父模板，普通相对路径追加一段，其他绝对路径从应用根开始。</summary>
    /// <param name="parent">父级完整模板，顶层传空字符串。</param>
    /// <param name="path">当前记录的路径或别名。</param>
    internal static string Combine(string parent, string path) {
        if (IsIndex(path)) return parent.Length == 0 ? "/" : parent;
        return path.StartsWith("/", System.StringComparison.Ordinal) ? path : parent.TrimEnd('/') + "/" + path;
    }
}
