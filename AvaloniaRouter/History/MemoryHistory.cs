using System.Text.Json;
using System.Text.Json.Serialization;

namespace AvaloniaRouter;

/// <summary>每个窗口的导航历史。实现只在 Commit 时修改游标，At 必须是无副作用的查询。</summary>
public interface IRouterHistory
{
    int Index { get; }
    int Count { get; }
    RouteLocation? Current => At(0);

    /// <summary>返回相对位置的地址，超出范围时返回 null。</summary>
    /// <param name="delta">相对当前游标的偏移量。</param>
    RouteLocation? At(int delta);

    /// <summary>原子提交已确认的导航，失败时必须保持原历史不变。</summary>
    /// <param name="route">最终目标，包含重定向结果。</param>
    /// <param name="replace">是否覆盖当前位置。</param>
    /// <param name="delta">历史跳转距离，普通导航为 null。</param>
    void Commit(RouteContext route, bool replace, int? delta);

    /// <summary>导出地址、路由名、游标和可选桌面位置，不持久化业务状态。</summary>
    HistorySnapshot Export() => DesktopHistory.Attach(this, HistoryPersistence.ExportEntries(this));

    /// <summary>使用源生成的 JSON 元数据写入快照。</summary>
    /// <param name="output">目标流，调用方负责关闭。</param>
    /// <param name="cancellationToken">取消保存操作。</param>
    Task SaveAsync(Stream output, CancellationToken cancellationToken = default) =>
        Export().SaveAsync(output, cancellationToken);
}

/// <summary>内存历史只保存地址、路由名与状态，不持有控件。导出时可附带桌面位置。</summary>
public sealed class MemoryHistory : IRouterHistory
{
    private readonly List<RouteLocation> _entries = [];
    public int Index { get; private set; } = -1;
    public int Count => _entries.Count;
    public RouteLocation? Current => At(0);

    /// <inheritdoc/>
    public RouteLocation? At(int delta)
    {
        long next = (long)Index + delta;
        return next >= 0 && next < Count ? _entries[(int)next] : null;
    }

    /// <summary>只在导航确认后更新内存列表。</summary>
    /// <param name="route">已确认的目标路由。</param>
    /// <param name="replace">是否就地替换当前项。</param>
    /// <param name="delta">相对历史游标的偏移量，为 null 时表示普通导航。</param>
    public void Commit(RouteContext route, bool replace, int? delta)
    {
        // 守卫通过后才改变历史位置，重定向的目标占用原来的历史槽位。
        var entry = RouteLocation.FromHistory(route);
        if (delta.HasValue) Index += delta.Value;
        if ((delta.HasValue || replace) && Index >= 0) _entries[Index] = entry;
        else
        {
            _entries.RemoveRange(Index + 1, Count - Index - 1);
            _entries.Add(entry);
            Index++;
        }
    }

    /// <summary>复制历史游标和完整地址，不导出页面或业务对象。</summary>
    public HistorySnapshot Export() => DesktopHistory.Attach(this, HistoryPersistence.ExportEntries(this));

    /// <summary>以 UTF-8 JSON 写入地址和历史游标，不关闭输出流。</summary>
    /// <param name="output">调用方管理的可写流，查询参数会随地址一起保存。</param>
    /// <param name="cancellationToken">取消写入的令牌。</param>
    public Task SaveAsync(Stream output, CancellationToken cancellationToken = default) =>
        Export().SaveAsync(output, cancellationToken);

    /// <summary>使用源码生成的序列化元数据加载历史，兼容 Native AOT。</summary>
    /// <param name="input">包含历史快照的可读流。</param>
    /// <param name="cancellationToken">取消读取的令牌。</param>
    public static async Task<MemoryHistory> LoadAsync(Stream input, CancellationToken cancellationToken = default)
    {
        return Restore(await HistoryPersistence.LoadAsync(input, cancellationToken));
    }

    /// <summary>还原地址列表。创建路由器后使用 ReplaceAsync(history.Current) 重新通过守卫。</summary>
    /// <param name="snapshot">由 Export 导出的历史快照，不包含 State。</param>
    public static MemoryHistory Restore(HistorySnapshot snapshot) => Restore(snapshot, null);

    /// <summary>从地址和可选的状态重建历史，恢复后可调用 ResumeAsync。</summary>
    /// <param name="snapshot">导出的历史快照。</param>
    /// <param name="codec">由应用显式指定的状态解码器。</param>
    public static MemoryHistory Restore(HistorySnapshot snapshot, HistoryStateCodec? codec) {
        var history = new MemoryHistory { Index = snapshot.Index };
        history._entries.AddRange(snapshot.Entries(codec));
        DesktopHistory.Restore(history, snapshot.Positions);
        return history;
    }
}

/// <summary>可由其他历史实现使用的地址与游标快照。兼容仅包含 Index 和 Paths 的旧数据。</summary>
public sealed record HistorySnapshot(int Index, string[] Paths) {
    /// <summary>与 Paths 同序的最近具名记录。没有具名记录的项按地址匹配。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string?[]? Names { get; init; }
    /// <summary>各槽位从最近具名祖先到匿名叶子的子路径模板，默认子页统一存为空字符串。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]?[]? DescendantPaths { get; init; }
    /// <summary>可选的桌面位置，与历史条目一一对应。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DesktopPosition?[]? Positions { get; init; }
    /// <summary>与 Paths 等长的编码状态，默认省略。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string?[]? States { get; init; }
}

[JsonSerializable(typeof(HistorySnapshot))]
internal partial class HistoryJsonContext : JsonSerializerContext;
