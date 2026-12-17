using System;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace AvaloniaRouter.Demo.Views;

/// <summary>可选中的行内富文本。正文支持代码和强调，代码块突出字符串、关键字与注释。</summary>
public sealed class GuideText : SelectableTextBlock {
    public static readonly StyledProperty<string?> SourceProperty =
        AvaloniaProperty.Register<GuideText, string?>(nameof(Source));
    public static readonly StyledProperty<bool> IsCodeProperty =
        AvaloniaProperty.Register<GuideText, bool>(nameof(IsCode));

    public string? Source {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }
    public bool IsCode {
        get => GetValue(IsCodeProperty);
        set => SetValue(IsCodeProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(SelectableTextBlock);
    private static readonly Regex InlineTokens = new(@"`[^`]+`|\*\*[^*]+\*\*");
    private static readonly Regex CodeTokens = new("""//[^\n]*|@?"[^"\n]*"|\b(?:var|using|new|class|public|private|partial|return|await|async|true|false|int|string|void|sealed|bool|null)\b|\b[A-Z][A-Za-z0-9_]+\b|\b\d+\b""");

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change) {
        base.OnPropertyChanged(change);
        if (change.Property != SourceProperty && change.Property != IsCodeProperty) return;
        var text = Source ?? "";
        var runs = new InlineCollection();
        int start = 0;
        foreach (Match match in (IsCode ? CodeTokens : InlineTokens).Matches(text)) {
            if (match.Index > start) runs.Add(new Run(text[start..match.Index]));
            var token = match.Value;
            if (IsCode) {
                var color = token[0] switch {
                    '/' => "#98A9C4",
                    '"' or '@' => "#96E8C4",
                    >= 'A' and <= 'Z' => "#92C9FF",
                    >= '0' and <= '9' => "#FFD098",
                    _ => "#CFADFF"
                };
                runs.Add(new Run(token) { Foreground = Brush.Parse(color) });
            }
            else if (token.StartsWith('`'))
                runs.Add(new Run(token[1..^1]) { Foreground = Brush.Parse("#5146C5"), FontFamily = new FontFamily("Consolas") });
            else runs.Add(new Run(token[2..^2]) { FontWeight = FontWeight.SemiBold });
            start = match.Index + match.Length;
        }
        if (start < text.Length) runs.Add(new Run(text[start..]));
        Inlines = runs;
    }
}
