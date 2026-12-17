using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace AvaloniaRouter;

/// <summary>显式指定允许持久化的状态格式，默认不保存任何业务 State。</summary>
/// <param name="Encode">将业务状态转换成可保存的文本。</param>
/// <param name="Decode">恢复已验证的业务状态。</param>
public sealed record HistoryStateCodec(Func<object, string> Encode, Func<string, object?> Decode) {
    /// <summary>使用编译期生成的 JSON 类型信息，拒绝与声明不匹配的业务对象。</summary>
    /// <param name="type">源生成 JsonSerializerContext 提供的明确类型信息。</param>
    public static HistoryStateCodec Json<T>(JsonTypeInfo<T> type) => new(
        value => JsonSerializer.Serialize((T)value, type), text => JsonSerializer.Deserialize(text, type));
}

/// <summary>自定义历史与内存历史共用的序列化、校验和自动保存逻辑。</summary>
public static class HistoryPersistence {
    // 通过 At 一次性读取同一槽位的地址和记录名。全为匿名路由时省略名称数组。
    internal static HistorySnapshot ExportEntries(IRouterHistory history) {
        int index = history.Index;
        var paths = new string[history.Count];
        var names = new string?[paths.Length];
        bool hasNames = false;
        var descendants = new string[]?[paths.Length];
        bool hasDescendants = false;
        for (int i = 0; i < paths.Length; i++) {
            var entry = history.At(i - index);
            paths[i] = entry?.Path ?? throw new InvalidOperationException(RouterMessages.Format(RouterMessage.MissingHistoryPath));
            names[i] = entry.Name;
            hasNames |= entry.Name != null;
            if (entry.DescendantPaths != null) {
                hasDescendants = true;
                descendants[i] = entry.DescendantPaths.ToArray();
            }
        }
        return new(index, paths) { Names = hasNames ? names : null, DescendantPaths = hasDescendants ? descendants : null };
    }

    /// <summary>导出历史及可选的业务状态，按物理槽位对齐重复地址。</summary>
    /// <param name="history">当前历史实现。</param>
    /// <param name="codec">状态编解码器，未提供时只保存地址。</param>
    public static HistorySnapshot Capture(this IRouterHistory history, HistoryStateCodec? codec = null) {
        // 自定义 Export 可能返回上一次保存的位置，当前桌面记录必须具有更高优先级。
        var snapshot = DesktopHistory.Attach(history, history is MemoryHistory ? ExportEntries(history) : history.Export());
        if (codec == null) return snapshot with { States = null };
        var states = new string?[snapshot.Paths.Length];
        for (int i = 0; i < states.Length; i++)
            if (history.At(i - snapshot.Index)?.State is { } state) states[i] = codec.Encode(state);
        return snapshot with { States = states };
    }

    /// <summary>以 UTF-8 JSON 写入任意历史实现导出的快照。流的生命周期由调用者管理。</summary>
    /// <param name="snapshot">地址、游标及可选的编码状态。</param>
    /// <param name="output">可写流。</param>
    /// <param name="token">保存取消令牌。</param>
    public static Task SaveAsync(this HistorySnapshot snapshot, Stream output, CancellationToken token = default) =>
        JsonSerializer.SerializeAsync(output, snapshot, HistoryJsonContext.Default.HistorySnapshot, token);

    /// <summary>读取并检查快照，供自定义历史实现恢复。</summary>
    /// <param name="input">包含 JSON 快照的流。</param>
    /// <param name="token">读取取消令牌。</param>
    public static async Task<HistorySnapshot> LoadAsync(Stream input, CancellationToken token = default) {
        var snapshot = await JsonSerializer.DeserializeAsync(input, HistoryJsonContext.Default.HistorySnapshot, token)
            ?? throw new InvalidDataException(RouterMessages.Format(RouterMessage.EmptySnapshot));
        Validate(snapshot);
        return snapshot;
    }

    private static void Validate(HistorySnapshot snapshot) {
        if (snapshot.Paths == null || snapshot.Paths.Any(path => string.IsNullOrEmpty(path) || path[0] != '/'))
            throw new InvalidDataException(RouterMessages.Format(RouterMessage.InvalidPath));
        if (snapshot.Index < (snapshot.Paths.Length == 0 ? -1 : 0) || snapshot.Index >= snapshot.Paths.Length)
            throw new ArgumentOutOfRangeException(nameof(snapshot));
        if (snapshot.Positions is { } positions && (positions.Length != snapshot.Paths.Length ||
            positions.Any(p => p != null && (p.Offsets == null || p.Offsets.Values.Any(offset =>
                offset == null || !double.IsFinite(offset.X) || !double.IsFinite(offset.Y))))))
            throw new InvalidDataException(RouterMessages.Format(RouterMessage.InvalidPosition));
        if (snapshot.Names != null && snapshot.Names.Length != snapshot.Paths.Length)
            throw new InvalidDataException(RouterMessages.Format(RouterMessage.NameCount));
        if (snapshot.DescendantPaths is { } descendants) {
            if (descendants.Length != snapshot.Paths.Length)
                throw new InvalidDataException(RouterMessages.Format(RouterMessage.RestoreOrder));
            for (int i = 0; i < descendants.Length; i++) {
                if (descendants[i] is { } chain && (snapshot.Names?[i] == null || chain.Length == 0 ||
                    chain.Any(path => path == null)))
                    throw new InvalidDataException(RouterMessages.Format(RouterMessage.RestoreOrder));
            }
        }
        if (snapshot.States != null && snapshot.States.Length != snapshot.Paths.Length)
            throw new InvalidDataException(RouterMessages.Format(RouterMessage.StateCount));
    }

    /// <summary>自定义历史恢复地址和游标后，导入同一份快照中的桌面位置。</summary>
    /// <param name="history">已恢复的历史实例。</param>
    /// <param name="snapshot">与历史条目顺序一致的快照。</param>
    /// <exception cref="InvalidDataException">地址、已保存的路由身份或顺序不一致，原有位置保持不变。</exception>
    public static void RestorePositions(this IRouterHistory history, HistorySnapshot snapshot) {
        Validate(snapshot);
        if (history.Count != snapshot.Paths.Length || history.Index != snapshot.Index)
            throw new InvalidDataException(RouterMessages.Format(RouterMessage.RestoreOrder));
        // 全部槽位通过身份检查后才允许替换位置。先验证可以避免部分恢复污染原来的焦点和滚动状态。
        for (int i = 0; i < snapshot.Paths.Length; i++) {
            var entry = history.At(i - snapshot.Index);
            if (entry == null || entry.Path != snapshot.Paths[i] ||
                !entry.MatchesHistorySlot(snapshot.Names?[i], snapshot.DescendantPaths?[i]))
                throw new InvalidDataException(RouterMessages.Format(RouterMessage.RestoreOrder));
        }
        DesktopHistory.Restore(history, snapshot.Positions ?? []);
    }

    /// <summary>复制完整历史项。自定义实现可在成功解码全部数据后一次性替换原记录及游标。</summary>
    /// <param name="snapshot">要恢复的快照。</param>
    /// <param name="codec">可信状态解码器，省略时忽略保存的业务状态。</param>
    public static RouteLocation[] Entries(this HistorySnapshot snapshot, HistoryStateCodec? codec = null) {
        Validate(snapshot);
        return snapshot.Paths.Select((path, i) => new RouteLocation {
            IsHistoryEntry = true, Path = path, Name = snapshot.Names?[i],
            DescendantPaths = snapshot.DescendantPaths?[i]?.ToArray(),
            State = snapshot.States?[i] is { } text ? codec?.Decode(text) : null
        }).ToArray();
    }

    /// <summary>按成功提交顺序串行保存。关闭窗口前异步释放返回值，以等待最后一次写入。</summary>
    /// <param name="router">要保存的窗口路由器。</param>
    /// <param name="write">将不可变的本次导出结果写入应用存储。</param>
    /// <param name="codec">显式选择允许保存的状态类型。</param>
    public static IAsyncDisposable AutoSaveHistory(this IRouter router, Func<HistorySnapshot, Task> write,
        HistoryStateCodec? codec = null) => new Subscription(router, write, codec);

    /// <summary>应用启动时通过正常守卫恢复当前位置，空历史使用首页。</summary>
    /// <param name="router">已配置恢复后历史的窗口路由器。</param>
    /// <param name="home">没有历史项时使用的地址。</param>
    /// <param name="token">初始导航取消令牌。</param>
    public static Task<NavigationResult> ResumeAsync(this IRouter router, RouteLocation home, CancellationToken token = default) =>
        router.ReplaceAsync(router.History.Current ?? home, token);

    private sealed class Subscription : IAsyncDisposable {
        private readonly IDisposable _hook;
        private Task _pending = Task.CompletedTask;
        private Action? _flush;
        public Subscription(IRouter router, Func<HistorySnapshot, Task> write, HistoryStateCodec? codec) {
            ArgumentNullException.ThrowIfNull(write);
            // 用户可能只滚动当前页就关闭窗口。卸载时再取一次最终位置，沿用同一串行写入队列。
            _flush = () => {
                if (DesktopHistory.HasPositions(router.History)) _pending = Save(_pending, router.History.Capture(codec));
            };
            _hook = router.AfterEach((_, _, failure) => {
                if (failure != null) return;
                _pending = Save(_pending, router.History.Capture(codec));
            });

            async Task Save(Task previous, HistorySnapshot snapshot) {
                // 先把本次任务登记到队尾，再执行可能再次触发导航的外部写入委托。
                await Task.Yield();
                await previous;
                try { await write(snapshot); }
                catch (Exception error) {
                    if (router is Router owner) owner.ReportError(error);
                    else System.Diagnostics.Trace.TraceError(error.ToString());
                }
            }
        }
        public ValueTask DisposeAsync() {
            _hook.Dispose();
            Interlocked.Exchange(ref _flush, null)?.Invoke();
            return new(_pending);
        }
    }
}
