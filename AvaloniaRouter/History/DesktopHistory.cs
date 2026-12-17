using System.Runtime.CompilerServices;

namespace AvaloniaRouter;

/// <summary>滚动偏移使用设备无关像素，避免序列化 Avalonia 控件或属性对象。</summary>
/// <param name="X">横向偏移。</param>
/// <param name="Y">纵向偏移。</param>
public sealed record ScrollPosition(double X, double Y);

/// <summary>一个历史槽位的桌面状态。控件键包含出口层级，业务 State 独立编码。</summary>
/// <param name="Focus">具名焦点控件的键。</param>
/// <param name="Offsets">各滚动区域的位置。</param>
public sealed record DesktopPosition(string? Focus, Dictionary<string, ScrollPosition> Offsets);

/// <summary>按历史实例隔离位置。窗口解绑后只保留可序列化的值，不保留可视树。</summary>
internal sealed class DesktopHistory {
    private static readonly ConditionalWeakTable<IRouterHistory, DesktopHistory> States = new();
    internal static DesktopHistory For(IRouterHistory history) => States.GetValue(history, static _ => new());
    internal readonly Dictionary<int, DesktopPosition?> Positions = [];
    internal event Action? Capture;

    internal static bool HasPositions(IRouterHistory history) =>
        States.TryGetValue(history, out var state) && state.Positions.Count != 0;

    internal static void BeforeFeedback(IRouterHistory history) {
        if (States.TryGetValue(history, out var state)) state.Capture?.Invoke();
    }

    internal static void Committed(IRouterHistory history, RouteContext to, bool initial, RouteLocation? previous) {
        if (!States.TryGetValue(history, out var state)) return;
        int index = history.Index;
        // 恢复当前位置和正常历史跳转保留原槽位。重定向到另一地址时丢弃旧内容。
        if (to.HistoryDelta.HasValue || initial && to.IsReplace) {
            if (previous?.Path != to.FullPath || !previous.MatchesHistory(to.Records))
                state.Positions[index] = null;
            return;
        }
        // 显式记录已失效的槽位，避免自定义 Export 再次带回替换前的位置。
        state.Positions[index] = null;
        if (!to.IsReplace)
            foreach (int key in state.Positions.Keys.Where(k => k > index).ToArray()) state.Positions.Remove(key);
    }

    internal static HistorySnapshot Attach(IRouterHistory history, HistorySnapshot snapshot) {
        if (!States.TryGetValue(history, out var state)) return snapshot;
        state.Capture?.Invoke();
        var slots = new DesktopPosition?[snapshot.Paths.Length];
        // 保留自定义历史中未被桌面会话接管的槽位，并复制字典以免回写原快照。
        if (snapshot.Positions is { } saved) {
            for (int i = 0; i < Math.Min(saved.Length, slots.Length); i++)
                if (saved[i] is { } prior && !state.Positions.ContainsKey(i))
                    slots[i] = prior with { Offsets = new(prior.Offsets) };
        }
        foreach (var (index, value) in state.Positions)
            if (value != null && (uint)index < slots.Length) slots[index] = value with { Offsets = new(value.Offsets) };
        return snapshot with { Positions = slots };
    }

    internal static void Restore(IRouterHistory history, DesktopPosition?[]? slots) {
        if (slots == null) return;
        var state = For(history);
        state.Positions.Clear();
        for (int i = 0; i < slots.Length; i++)
            if (slots[i] is { } value) state.Positions[i] = value with { Offsets = new(value.Offsets) };
    }
}
