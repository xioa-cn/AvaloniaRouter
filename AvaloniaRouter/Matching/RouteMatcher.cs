using System.Text.RegularExpressions;

namespace AvaloniaRouter;

/// <summary>将嵌套路由展开为按优先级排列的匹配表，同时保留父子记录链。</summary>
internal sealed class RouteMatcher
{
    private readonly Dictionary<(RouteDefinition Record, string Path), Pattern> _compiled = [];
    private readonly Dictionary<string, List<Pattern>> _byFirstSegment = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Pattern> _dynamic = [];
    private readonly List<Pattern> _patterns = [];
    private readonly Dictionary<RouteDefinition, Pattern> _indexes = [];
    private readonly List<Pattern> _primary = [];
    private readonly Dictionary<string,Pattern> _named = new(StringComparer.Ordinal);

    internal sealed record Settings(bool Strict, bool Sensitive,
        Func<string, Dictionary<string, string[]>> ParseQuery,
        Func<IReadOnlyDictionary<string, string[]>, string> StringifyQuery, RouteBindingOptions Binding);
    private readonly Settings _options;
    private readonly Dictionary<RouteDefinition, RouteRecordSnapshot> _snapshots = [];
    internal IReadOnlyList<RouteRecordSnapshot> Snapshots { get; }

    public RouteMatcher(IEnumerable<RouteDefinition> routes, Settings options, RouteMatcher? previous = null)
    {
        _options = options;
        if (previous != null) {
            // 批量卸载时按新根数量限制预分配，避免清空路由表后保留空的大字典。
            var count = routes.TryGetNonEnumeratedCount(out var roots) ? roots : 0;
            _snapshots.EnsureCapacity(count);
            _compiled.EnsureCapacity(count);
            _named.EnsureCapacity(Math.Min(count, previous._named.Count));
            _byFirstSegment.EnsureCapacity(Math.Min(count, previous._byFirstSegment.Count));
            _patterns.EnsureCapacity(count);
            _primary.EnsureCapacity(count);
        }
        foreach (var route in routes) {
            Add(route, "", [], false, [], previous);
            RouteRecordSnapshot.Build(route, _snapshots, previous?._snapshots);
        }
        // 稳定排序确保匹配优先级相同的兄弟路由仍按注册顺序处理。
        _patterns = _patterns.OrderBy(p => p, Comparer<Pattern>.Create(Pattern.Compare)).ToList();
        // 静态首段得分为 50，高于所有动态段。两组内部仍按全局稳定顺序匹配。
        foreach (var pattern in _patterns) {
            if (pattern.FirstLiteral is not { } literal) _dynamic.Add(pattern);
            else {
                if (!_byFirstSegment.TryGetValue(literal, out var bucket)) _byFirstSegment.Add(literal, bucket = []);
                bucket.Add(pattern);
            }
        }
        Records = _patterns.Select(p => p.Chain[^1]).Distinct().ToArray();
        Snapshots = Array.AsReadOnly(Records.Select(record => _snapshots[record]).ToArray());
    }

    public RouteDefinition? Find(string name) => _named.GetValueOrDefault(name)?.Chain[^1];
    public IReadOnlyList<RouteDefinition> Records { get; }

    /// <summary>命名路由直接命中模板。普通地址先试同首段静态候选，再尝试动态首段。</summary>
    /// <param name="path">不含查询串和锚点的绝对路径。</param>
    /// <param name="named">命名目标的主模板。</param>
    private IEnumerable<Pattern> Candidates(string path, Pattern? named) {
        if (named != null) return [named];
        var split = path.IndexOf('/', 1);
        var first = split < 0 ? path[1..] : path[1..split];
        // 根路径和非 ASCII 字符沿用正则的文化不变大小写规则，避免索引误删候选。
        if (first.Length == 0 || !System.Text.Ascii.IsValid(first)) return _patterns;
        return _byFirstSegment.TryGetValue(first, out var bucket) ? bucket.Concat(_dynamic) : _dynamic;
    }

    /// <summary>从主路径生成预加载地址。别名不重复加载，必填路径参数需要由注册方提供。</summary>
    internal IEnumerable<(RouteDefinition Record, string Path)> PreloadTargets() {
        foreach (var pattern in _primary) {
            var record = pattern.Chain[^1];
            if (record.Policy.LoadMode != RouteLoadMode.Preload && record.Policy.PreloadPath == null) continue;
            yield return (record, record.Policy.PreloadPath ?? pattern.Build(new RouteLocation(), RouteContext.Empty));
        }
    }

    /// <summary>递归展开子路由和别名，只为主路径建立命名索引。</summary>
    /// <param name="record">当前记录。</param>
    /// <param name="parent">已拼接的父路径。</param>
    /// <param name="ancestors">祖先记录，用于生成嵌套出口并检测循环。</param>
    /// <param name="alias">当前分支是否来自别名。</param>
    /// <param name="ends">各级父路径在模板中的结束位置，按路径段计数。</param>
    /// <param name="previous">上一次发布的索引，仅在本轮构建时借用，不保留旧表。</param>
    /// <param name="parentPattern">默认子页继承父模板的尾斜杠及大小写规则。</param>
    private void Add(RouteDefinition record, string parent, RouteDefinition[] ancestors, bool alias, int[] ends,
        RouteMatcher? previous, Pattern? parentPattern = null)
    {
        if (record.Children.Count(child => RoutePath.IsIndex(child.Path)) > 1)
            throw new ArgumentException(RouterMessages.Format(RouterMessage.DuplicateIndex, record.Path));
        for (int i = -1; i < record.Alias.Count; i++)
        {
            var path = i < 0 ? record.Path : record.Alias[i];
            bool index = ancestors.Length > 0 && RoutePath.IsIndex(path);
            var full = RoutePath.Combine(parent, path);
            // 绝对子路由保留父级出口，但不向它的 URL 拼接父路径。
            var boundaries = !index && ends.Length != 0 && path.StartsWith('/') ? new int[ends.Length] : ends;
            // 节点不能移动或修改，原节点与完整模板相同时可复用正则和参数布局。
            var key = (record, full);
            if (previous == null || !previous._compiled.TryGetValue(key, out var pattern) ||
                !pattern.Ends.AsSpan(0, pattern.Ends.Length - 1).SequenceEqual(boundaries))
                pattern = new Pattern(full, [.. ancestors, record], boundaries,
                    record.Strict ?? (index ? parentPattern!.Strict : _options.Strict),
                    record.Sensitive ?? (index ? parentPattern!.Sensitive : _options.Sensitive));
            _compiled[key] = pattern;
            _patterns.Add(pattern);
            bool isAlias = alias || path != record.Path;
            if (!isAlias) _primary.Add(pattern);
            if (!isAlias && index) _indexes.Add(ancestors[^1], pattern);
            if (!isAlias && record.Name is { } name && !_named.TryAdd(name, pattern))
                throw new ArgumentException(RouterMessages.Format(RouterMessage.DuplicateName, name));
            foreach (var child in record.Children) Add(child, full, pattern.Chain, isAlias, pattern.Ends, previous, pattern);
        }
    }

    /// <summary>解析路径、查询和片段。命名导航只匹配指定记录，防止回落到通配路由。</summary>
    /// <param name="target">路径或命名目标。</param>
    /// <param name="current">省略路径时采用的当前快照。</param>
    public RouteContext Resolve(RouteLocation target, RouteContext current)
    {
        Pattern? named = null;
        var raw = target.Path ?? "";
        // 历史地址保留别名、重复参数、查询和片段，用已保存的记录链限定候选，不重新填充路径模板。
        if (!target.IsHistoryEntry && target.Name is { } name)
        {
            if (!_named.TryGetValue(name, out named)) throw new KeyNotFoundException(RouterMessages.Format(RouterMessage.UnknownName, name));
            // 按名称进入父级也展开所有默认子页，但 Find 保留父记录身份，便于增删子路由。
            while (_indexes.TryGetValue(named.Chain[^1], out var child)) named = child;
            raw = named.Build(target, current);
        }

        if (named == null && raw.Length == 0 && (target.Params.Count > 0 || target.ParamArrays.Count > 0)) {
            named = _primary.FirstOrDefault(p => p.Chain[^1] == current.Records.LastOrDefault())
                ?? throw new KeyNotFoundException(RouterMessages.Format(RouterMessage.MissingCurrent));
            raw = named.Build(target, current);
        }

        var parts = raw.Split('#', 2);
        var hash = target.Hash ?? parts.ElementAtOrDefault(1) ?? "";
        if (hash.Length > 0 && hash[0] != '#') hash = "#" + hash;
        var address = parts[0].Split('?', 2);
        var path = Absolute(address[0], current.Path);
        // 只修改查询或锚点时，保留命名导航选中的记录。
        var retain = address[0].Length == 0 && current.Records.Count > 0 &&
            _snapshots.ContainsKey(current.Records[^1]);
        var query = address.Length == 2 ? _options.ParseQuery(address[1])
            : parts[0] == "" && !target.HasQuery ? current.CopyQuery() : [];
        foreach (var item in target.Query) query[item.Key] = [item.Value];
        foreach (var item in target.QueryArrays) query[item.Key] = [.. item.Value];
        var encoded = query.Count == 0 ? "" : _options.StringifyQuery(query).TrimStart('?');

        foreach (var pattern in Candidates(path, named))
        {
            // 原命名记录被卸载或已不再匹配原地址时返回 NotFound，不能误入同路径的另一个页面。
            if (target.IsHistoryEntry && !target.MatchesHistory(pattern.Chain)) continue;
            if (retain && pattern.Chain[^1] != current.Records[^1]) continue;
            var candidate = pattern.Strict || path.Length == 1 ? path : path.TrimEnd('/');
            if (pattern.Match(candidate, out var paths, out var repeated) is { } parameters) {
                var full = candidate + (encoded.Length == 0 ? "" : "?" + encoded) + hash;
                return new(candidate, full, hash, parameters, query, pattern.Chain, target.State, paths, repeated,
                    Array.AsReadOnly(pattern.Chain.Select(record => _snapshots[record]).ToArray()), _options.Binding);
            }
        }
        throw new KeyNotFoundException(RouterMessages.Format(RouterMessage.UnknownPath, path));
    }

    /// <summary>按当前地址所在目录解析相对路径，保留编码的斜杠和末尾斜杠。</summary>
    /// <param name="path">不含查询串和锚点的路径。</param>
    /// <param name="current">作为基准的已匹配路径。</param>
    private static string Absolute(string path, string current) {
        if (path.Length == 0) return current.Length == 0 ? "/" : current;
        if (path.StartsWith('/')) return path;
        var parts = current.Split('/', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (!current.EndsWith('/') && parts.Count > 0) parts.RemoveAt(parts.Count - 1);
        foreach (var part in path.Split('/')) {
            if (part == "..") {
                if (parts.Count > 0) parts.RemoveAt(parts.Count - 1);
            }
            else if (part != ".") parts.Add(part);
        }
        return "/" + string.Join("/", parts);
    }

    /// <summary>导航与预加载共用重定向规则，未显式覆盖的参数沿用来源值。</summary>
    /// <param name="source">已解析的来源地址。</param>
    public static RouteLocation? Redirect(RouteContext source) {
        var record = source.Records[^1];
        RouteLocation target;
        if (record.Policy.RedirectTo != null) target = record.Policy.RedirectTo(source)
            ?? throw new InvalidOperationException(RouterMessages.Format(RouterMessage.NullRedirect));
        else if (record.Policy.Redirect is { } text) {
            target = Regex.Replace(text, @":(\w+)", m => source.Params.ContainsKey(m.Groups[1].Value)
                ? string.Join("/", source.GetParams(m.Groups[1].Value).Select(Uri.EscapeDataString)) : m.Value);
        }
        else return null;

        var path = target.Path;
        if (path != null) {
            var separator = path.IndexOfAny(['?', '#']);
            var prefix = separator < 0 ? path : path[..separator];
            target = target with { Path = Absolute(prefix, source.Path) + path[prefix.Length..] };
        }
        if (!target.HasQuery && path?.Contains('?') != true)
            target = target with { QueryArrays = source.CopyQuery() };
        if (target.Name != null) {
            var inherited = new Dictionary<string, string>(target.Params);
            var arrays = new Dictionary<string, string[]>(target.ParamArrays);
            foreach (var key in source.Params.Keys) {
                if (inherited.ContainsKey(key) || arrays.ContainsKey(key)) continue;
                if (source.IsRepeated(key)) arrays[key] = source.GetParams(key);
                else inherited[key] = source.Params[key];
            }
            target = target with { Params = inherited, ParamArrays = arrays };
        }
        return target with { State = target.State ?? source.State,
            Hash = target.Hash ?? (path?.Contains('#') == true ? null : source.Hash) };
    }

    private sealed class Pattern
    {
        private static readonly Regex Parameter = new(@"^:(\w+)(?:\((.*)\))?([?*+]?)$");
        private readonly Regex _regex;
        private readonly List<(string Text, string? Key, string Modifier)> _segments = [];
        private readonly List<int> _scores = [];
        public RouteDefinition[] Chain { get; }
        public int[] Ends { get; }
        public string? FirstLiteral { get; }
        public bool Strict { get; }
        public bool Sensitive { get; }
        private readonly bool _trailingSlash;

        /// <summary>按段建立正则与评分，使用受限匹配时间防止复杂约束长时间阻塞。</summary>
        /// <param name="path">完整路径模板。</param>
        /// <param name="chain">从根到当前层的路由链。</param>
        /// <param name="parentEnds">每个父级在路径模板中结束的段号。</param>
        /// <param name="strict">是否严格区分尾部斜杠。</param>
        /// <param name="sensitive">是否区分大小写。</param>
        public Pattern(string path, RouteDefinition[] chain, int[] parentEnds, bool strict, bool sensitive)
        {
            Strict = strict;
            Sensitive = sensitive;
            _trailingSlash = strict && path.Length > 1 && path.EndsWith('/');
            Chain = chain;
            var expression = "^";
            var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > 0 && !parts[0].StartsWith(':')) FirstLiteral = parts[0].ToLowerInvariant();
            Ends = [.. parentEnds, parts.Length];
            foreach (var part in parts)
            {
                // 在子路径开始处捕获零宽位置，可选段和重复段匹配后才能确定父级实际长度。
                if (parentEnds.Contains(_segments.Count)) expression += $"(?<end{_segments.Count}>)";
                if (!part.StartsWith(':'))
                {
                    _segments.Add((part, null, ""));
                    _scores.Add(50);
                    expression += "/" + Regex.Escape(part);
                    continue;
                }

                var m = Parameter.Match(part);
                if (!m.Success) throw new ArgumentException(RouterMessages.Format(RouterMessage.InvalidSegment, part));
                var key = m.Groups[1].Value;
                var constraint = m.Groups[2].Success ? m.Groups[2].Value : "[^/]+";
                var mod = m.Groups[3].Value;
                _scores.Add(constraint == ".*" ? 0 : mod is "*" or "+" ? 10 : mod == "?" ? 20 :
                    m.Groups[2].Success ? 40 : 30);
                var repeated = mod is "+" or "*" && constraint != ".*"
                    ? $"(?:{constraint})(?:/(?:{constraint}))*" : constraint;
                var capture = $"/(?<p{_segments.Count}>{repeated})";
                expression += mod is "?" or "*" ? $"(?:{capture})?" : capture;
                _segments.Add((part, key, mod));
            }
            if (_trailingSlash) expression += "/";
            _regex = new(expression + @"\z", (sensitive ? RegexOptions.None : RegexOptions.IgnoreCase) | RegexOptions.CultureInvariant,
                TimeSpan.FromMilliseconds(200));
        }

        /// <summary>按生成的捕获组读取参数。匹配之后再解码，避免转义斜杠被当作分隔符。</summary>
        /// <param name="path">不含查询与锚点的实际路径。</param>
        /// <param name="paths">匹配链上各层的实际路径，用于按层复用页面。</param>
        /// <param name="repeated">重复路径段逐项解码的值。</param>
        public Dictionary<string,string>? Match(string path, out string[] paths, out Dictionary<string,string[]> repeated)
        {
            repeated = [];
            paths = [];
            var match = _regex.Match(path == "/" ? "" : path);
            if (!match.Success) return null;
            paths = new string[Ends.Length];
            for (int depth = 0; depth < Ends.Length; depth++)
            {
                var end = Ends[depth] == _segments.Count ? path.Length : match.Groups["end" + Ends[depth]].Index;
                paths[depth] = end == 0 ? "/" : path[..end];
            }
            var values = new Dictionary<string,string>();
            for (var i = 0; i < _segments.Count; ++i)
            {
                var group = match.Groups["p" + i];
                if (_segments[i].Key is not { } key || !group.Success) continue;
                values[key] = Uri.UnescapeDataString(group.Value);
                if (_segments[i].Modifier is "+" or "*")
                    repeated[key] = group.Value.Split('/').Select(Uri.UnescapeDataString).ToArray();
            }
            return values;
        }

        /// <summary>反向填充命名路由，按路径段编码重复参数。</summary>
        /// <param name="target">显式提供的标量或数组参数。</param>
        /// <param name="current">缺少必填参数时从当前路由继承。</param>
        public string Build(RouteLocation target, RouteContext current)
        {
            var result = new List<string>();
            for (var i = 0; i < _segments.Count; i++)
            {
                var (text, key, modifier) = _segments[i];
                if (key == null) { result.Add(text); continue; }
                bool repeated = modifier is "+" or "*";
                bool optional = modifier is "?" or "*";
                string[] parts;
                if (target.ParamArrays.TryGetValue(key, out var items)) {
                    if (!repeated) throw new ArgumentException(RouterMessages.Format(RouterMessage.UnexpectedArray, key));
                    parts = items;
                }
                else if (target.Params.TryGetValue(key, out var value))
                    parts = value.Length == 0 ? [] : repeated ? value.Split('/') : [value];
                else if (!optional || target.Name == null || (Ends.Length > 1 && i < Ends[^2]))
                    parts = repeated ? current.GetParams(key) :
                        current.Params.TryGetValue(key, out var scalar) ? [scalar] : [];
                else parts = [];
                if (parts.Length == 0 && !optional) throw new ArgumentException(RouterMessages.Format(RouterMessage.MissingParameter, key));
                result.AddRange(parts.Select(Uri.EscapeDataString));
            }
            return "/" + string.Join("/", result) + (_trailingSlash ? "/" : "");
        }

        public static int Compare(Pattern a, Pattern b)
        {
            for (int i = 0; i < Math.Max(a._scores.Count, b._scores.Count); i++)
            {
                // 完全匹配的路径优先于可选尾段，低于必填尾段。
                var delta = (i < b._scores.Count ? b._scores[i] : 25) - (i < a._scores.Count ? a._scores[i] : 25);
                if (delta != 0) return delta;
            }
            return b.Chain.Length.CompareTo(a.Chain.Length);
        }
    }
}
