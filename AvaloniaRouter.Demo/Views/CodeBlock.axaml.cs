using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using AvaloniaRouter.Demo.Models;

namespace AvaloniaRouter.Demo.Views;

public partial class CodeBlock : UserControl {
    private bool _copying;

    public CodeBlock() => InitializeComponent();

    /// <summary>复制原始文本，避免把显示时的高亮或语言标签一起复制。</summary>
    /// <param name="sender">当前代码块的复制按钮。</param>
    /// <param name="e">按钮点击事件。</param>
    private async void CopyCode(object? sender, RoutedEventArgs e) {
        if (_copying || DataContext is not CodeSample sample || sender is not Button button) return;
        // 反馈期间阻止重复点击，保留键盘焦点和深色背景上的文字对比度。
        _copying = true;
        try {
            var copied = await TryCopyAsync(sample.Code);
            button.Classes.Add(copied ? "copied" : "failed");
            CopyIcon.IsVisible = !copied;
            CheckIcon.IsVisible = copied;
            CopyLabel.Text = copied ? "已复制" : "请手动复制";
            await Task.Delay(1400);
        }
        finally {
            button.Classes.Remove("copied");
            button.Classes.Remove("failed");
            CopyIcon.IsVisible = true;
            CheckIcon.IsVisible = false;
            CopyLabel.Text = "复制";
            _copying = false;
        }
    }

    /// <summary>仅在系统剪贴板写入成功后显示成功提示。</summary>
    /// <param name="code">保留缩进与换行的示例源码。</param>
    private async Task<bool> TryCopyAsync(string code) {
        try {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard == null) return false;
            await clipboard.SetTextAsync(code);
            return true;
        }
        catch (Exception) {
            // 剪贴板可能暂时被其他程序占用，正文始终允许手动选择。
            return false;
        }
    }
}
