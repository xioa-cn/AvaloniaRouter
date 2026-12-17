using System;
using System.Collections.Generic;
using System.Linq;

namespace AvaloniaRouter.Demo.Models;

public abstract record GuideBlock;
public sealed record Heading(string Text) : GuideBlock;
public sealed record Paragraph(string Text) : GuideBlock;
public sealed record CodeSample(string Language, string Code) : GuideBlock;
public sealed record TableRow(string First, string Second, string Third) {
    public bool HasThird => Third.Length > 0;
}
public sealed record GuideTable(TableRow Header, TableRow[] Rows) : GuideBlock {
    public bool HasThird => Header.Third.Length > 0;
}

/// <summary>读取仓库文档使用的 Markdown 子集，生成由 AXAML 数据模板显示的内容块。</summary>
public static class GuideContent {
    /// <param name="text">章节原文，保留代码缩进和换行。</param>
    public static IEnumerable<GuideBlock> Parse(string text) {
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        for (int i = 0; i < lines.Length;) {
            var line = lines[i++].Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith("```", StringComparison.Ordinal)) {
                var start = i;
                while (i < lines.Length && !lines[i].StartsWith("```", StringComparison.Ordinal)) i++;
                var language = line[3..] switch { "csharp" => "C#", "xml" => "XML", "powershell" => "PowerShell", var value => value };
                yield return new CodeSample(language, string.Join("\n", lines[start..i]).TrimEnd());
                i++;
            }
            else if (line.StartsWith('|')) {
                var rows = new List<TableRow>();
                if (i < lines.Length && lines[i].Contains("---")) i++;
                while (i < lines.Length && lines[i].StartsWith('|')) rows.Add(Row(lines[i++]));
                yield return new GuideTable(Row(line), rows.ToArray());
            }
            else if (line.StartsWith('#')) yield return new Heading(line.TrimStart('#', ' '));
            else yield return new Paragraph(line.StartsWith("- ", StringComparison.Ordinal) ? "•  " + line[2..] : line);
        }
    }

    private static TableRow Row(string line) {
        var columns = line.Trim('|').Split('|', StringSplitOptions.TrimEntries);
        return new(columns[0], columns.ElementAtOrDefault(1) ?? "", columns.ElementAtOrDefault(2) ?? "");
    }
}
