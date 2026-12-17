namespace AvaloniaRouter;

/// <summary>默认查询串编解码器。重复键的值按出现顺序保存。</summary>
public static class RouteQueryCodec {
    /// <summary>先拆分键值再解码，保留值中转义的分隔符。</summary>
    /// <param name="text">不含问号的查询串。</param>
    public static Dictionary<string, string[]> Parse(string text) {
        var groups = new Dictionary<string, List<string>>();
        foreach (var item in text.Split('&', StringSplitOptions.RemoveEmptyEntries)) {
            var pair = item.Split('=', 2);
            var key = Decode(pair[0]);
            if (!groups.TryGetValue(key, out var values)) groups[key] = values = [];
            values.Add(Decode(pair.ElementAtOrDefault(1) ?? ""));
        }
        return groups.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray());
    }

    private static string Decode(string value) => Uri.UnescapeDataString(value.Replace('+', ' '));

    /// <summary>数组序列化为重复键，每个值独立编码。</summary>
    /// <param name="query">已解码的多值查询参数。</param>
    public static string Stringify(IReadOnlyDictionary<string, string[]> query) =>
        string.Join("&", query.SelectMany(pair => pair.Value.Select(value =>
            Uri.EscapeDataString(pair.Key) + "=" + Uri.EscapeDataString(value))));
}
