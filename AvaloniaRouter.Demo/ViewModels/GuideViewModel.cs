using System.Linq;
using AvaloniaRouter.Demo.Models;
using static AvaloniaRouter.RouterHooks;

namespace AvaloniaRouter.Demo.ViewModels;

/// <summary>每章使用独立路由记录。构造阶段读取待进入的目标，避免引用上一页的快照。</summary>
public sealed class GuideViewModel : ViewModelBase {
    public Topic Chapter { get; }
    public GuideBlock[] Blocks { get; }
    public Topic Previous { get; }
    public Topic? Next { get; }
    public bool HasNext => Next != null;

    public GuideViewModel() {
        Chapter = GuideBook.Find(UseRoute().Path);
        var chapters = GuideBook.Chapters;
        var index = chapters.TakeWhile(item => item != Chapter).Count();
        Previous = index > 0 ? chapters[index - 1] : GuideBook.Home;
        Next = chapters.ElementAtOrDefault(index + 1);
        Blocks = GuideContent.Parse(Chapter.Text).ToArray();
    }
}
