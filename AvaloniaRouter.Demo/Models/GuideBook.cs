using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace AvaloniaRouter.Demo.Models;

/// <summary>目录项。正文和关键字一起参与搜索，示例地址也可直接搜索。</summary>
public sealed record Topic(string Section, string Title, string Path, string Text = "", string? Example = null) {
    public string Slug => Path[(Path.LastIndexOf('/') + 1)..];
    public bool HasExample => Example != null;
}

public sealed record TopicGroup(string Name, Topic[] Items);

/// <summary>从程序集内的 UTF-8 文档构建目录。无需工作目录、网络或运行时程序集扫描。</summary>
public static class GuideBook {
    private const string Intro = "入门指南";
    public const string Examples = "交互示例";

    public static IReadOnlyList<Topic> Chapters { get; } = Load();
    public static Topic Home { get; } = new(Intro, "路由概览", "/home", "AvaloniaRouter 介绍 功能 首页");
    public static IReadOnlyList<Topic> All { get; } = [
        Home, .. Chapters,
        new(Examples, "多级路由", "/workspace", "项目 工作台 嵌套", "/guide/nesting"),
        new(Examples, "用户 1001", "/user/1001", "动态参数 缓存 活动记录", "/guide/parameters"),
        new(Examples, "用户 1002", "/user/1002?tab=活动", "动态参数 草稿", "/guide/loading"),
        new(Examples, "查询参数与历史", "/search?keyword=vue", "搜索 Push Replace Back Go", "/guide/navigation"),
        new(Examples, "常规设置", "/settings", "动态注册 开关", "/guide/dynamic"),
        new(Examples, "权限管理", "/settings/admin", "导航守卫 权限", "/guide/guards"),
        new(Examples, "未知地址", "/missing", "404 兜底 Fallback", "/guide/matching")
    ];

    /// <summary>查找实际路由所属章节，嵌套示例沿用顶层入口。</summary>
    /// <param name="path">已匹配的路径，不含查询参数。</param>
    public static Topic Find(string path) {
        if (path == "/start") return Home;
        // 先找精确地址，避免 /settings 的默认页遮住 /settings/admin 对应的独立章节。
        if (All.FirstOrDefault(item => item.Path.Split('?')[0] == path) is { } exact) return exact;
        var topic = All.FirstOrDefault(item => {
            var root = item.Path.Split('?')[0];
            return path.StartsWith(root + "/", StringComparison.Ordinal);
        });
        if (topic != null) return topic;
        return path.StartsWith("/user/", StringComparison.Ordinal)
            ? new Topic(Examples, "用户详情", path, Example: "/guide/parameters") : All[^1];
    }

    /// <summary>按关键字筛选标题、路径、正文和代码。分组顺序与阅读顺序相同。</summary>
    /// <param name="query">不区分大小写，空格分隔的关键字须全部匹配。</param>
    public static TopicGroup[] Search(string query) {
        var terms = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return All.Where(item => terms.All(term =>
                item.Title.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                item.Path.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                item.Text.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                item.Section.Contains(term, StringComparison.OrdinalIgnoreCase)))
            .GroupBy(item => item.Section).Select(g => new TopicGroup(g.Key, g.ToArray())).ToArray();
    }

    /// <summary>目录顺序同时决定侧栏、上一篇和下一篇。标题从每章的一级标题读取。</summary>
    private static IReadOnlyList<Topic> Load() => [
        Page(Intro, "start", "/user/42"),
        Page(Intro, "registration", "/home?user=1002&project=101"),
        Page(Intro, "attributes", "/user/1001"),
        Page(Intro, "di", "/home"),
        Page("导航基础", "navigation", "/search?keyword=vue"),
        Page("导航基础", "matching", "/missing"),
        Page("导航基础", "parameters", "/user/1002?tab=活动"),
        Page("导航基础", "nesting", "/workspace"),
        Page("导航基础", "guards", "/settings"),
        Page("导航基础", "hooks", "/user/1001/activity/logins"),
        Page("进阶用法", "loading", "/user/1001"),
        Page("进阶用法", "dynamic", "/settings"),
        Page("进阶用法", "outlets", "/home?user=1002&project=101"),
        Page("进阶用法", "ready", "/settings"),
        Page("进阶用法", "options", "/search?keyword=vue"),
        Page("源码解析", "architecture", "/user/1001/activity/logins"),
        Page("源码解析", "records", "/home"),
        Page("源码解析", "patterns", "/workspace"),
        Page("源码解析", "resolve", "/search?keyword=vue"),
        Page("源码解析", "pipeline", "/settings"),
        Page("源码解析", "activation", "/home"),
        Page("源码解析", "binding", "/user/1002?tab=活动"),
        Page("源码解析", "render", "/workspace"),
        Page("源码解析", "reactivity", "/user/1001/activity/logins"),
        Page("源码解析", "cache", "/user/1001"),
        Page("源码解析", "history", "/search?keyword=vue"),
        Page("源码解析", "mutation", "/settings"),
        Page("源码解析", "generator", "/user/1001/activity/logins"),
        Page("调试与实战", "trace", "/workspace"),
        Page("调试与实战", "troubleshooting", "/settings"),
        Page("参考手册", "api"),
        Page("参考手册", "aot")
    ];

    /// <summary>从内嵌 Markdown 中读取单章，发布后不需要访问源码目录。</summary>
    /// <param name="section">章节所属的目录分组。</param>
    /// <param name="slug">文件名和文档路由共用的标识，避免改标题时改变地址。</param>
    /// <param name="example">在当前窗口可以直接访问的交互示例。</param>
    private static Topic Page(string section, string slug, string? example = null) {
        var resource = $"AvaloniaRouter.Guide.{slug}.md";
        using var stream = typeof(GuideBook).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidDataException($"缺少内嵌文档 {resource}。");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var heading = reader.ReadLine();
        if (heading == null || !heading.StartsWith("# ", StringComparison.Ordinal) || heading.Length <= 2)
            throw new InvalidDataException($"文档 {resource} 缺少一级标题。");
        var body = reader.ReadToEnd().ReplaceLineEndings("\n");
        // 仓库页脚链接指向相对文件路径，离线版使用 RouterLink 切换章节。
        int footer = body.IndexOf("\n<!-- repository-links -->", StringComparison.Ordinal);
        if (footer >= 0) body = body[..footer];
        return new Topic(section, heading[2..].Trim(), "/guide/" + slug, body.Trim(), example);
    }
}
