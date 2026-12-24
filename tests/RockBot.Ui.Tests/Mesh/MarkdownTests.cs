using System.Text.RegularExpressions;
using RockBot.Ui.Services;

namespace RockBot.Ui.Tests.Mesh;

/// <summary>What the chat makes of the angle brackets in a reply.</summary>
[TestClass]
public sealed class MarkdownTests
{
    [TestMethod]
    [DataRow("Use <folder> here", "&lt;folder&gt;")]
    [DataRow("<placeholder>\nnext line", "&lt;placeholder&gt;")]
    [DataRow("**bold** <b>too</b>", "<strong>bold</strong> <b>too</b>")]
    public void APlaceholderIsShownAndRealMarkupIsKept(string markdown, string expected) =>
        Assert.Contains(expected, SafeMarkdownRenderer.RenderSafe(markdown));

    [TestMethod]
    [DataRow("<script>alert(1)</script>", "<script")]
    [DataRow("<b onclick=\"alert(1)\">x</b>", "onclick")]
    [DataRow("[x](javascript:alert(1))", "javascript:")]
    [DataRow("<iframe src=\"https://evil.test\"></iframe>", "<iframe")]
    public void AScriptNeverReachesThePage(string markdown, string forbidden) =>
        Assert.DoesNotContain(forbidden, SafeMarkdownRenderer.RenderSafe(markdown));

    [TestMethod]
    [DataRow("<folder>", "folder")]
    [DataRow("</b>", "b")]
    [DataRow("<!-- note -->", null)]
    public void ATagHasAName(string tag, string? name) =>
        Assert.AreEqual(name, KnownMarkupTags.GetTagName(tag));

    [TestMethod]
    [DataRow("<div class=\"note\">x</div>", "<div>x</div>")]
    [DataRow("<svg class=\"chart\" viewBox=\"0 0 1 1\"></svg>", "viewBox")]
    [DataRow("```csharp\nvar x = 1;\n```", "<code>var x = 1;")]
    [DataRow("- [x] done", "checkbox")]
    [DataRow("[x](https://example.test){.btn .btn-primary}", "https://example.test")]
    public void AReplyCarriesNoClassAndKeepsItsContent(string markdown, string kept)
    {
        var html = SafeMarkdownRenderer.RenderSafe(markdown);

        Assert.DoesNotContain("class=", html);
        Assert.Contains(kept, html);
    }

    /// <summary>The boxes come from the pages themselves, so a new place that renders agent text is caught.</summary>
    [TestMethod]
    public void EveryBoxOfRenderedTextKeepsItsPaintingInside()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "RockBot.slnx")))
            root = root.Parent;
        Assert.IsNotNull(root);
        var ui = Path.Combine(root.FullName, "ui", "RockBot.Ui");

        // RbIcon renders the UI's own icons, not agent text.
        var lines = new[] { "Components", "Pages" }
            .SelectMany(folder => Directory.GetFiles(Path.Combine(ui, folder), "*.razor", SearchOption.AllDirectories))
            .Where(file => Path.GetFileName(file) != "RbIcon.razor")
            .SelectMany(File.ReadLines)
            .Where(line => line.Contains("(MarkupString)", StringComparison.Ordinal))
            .ToList();
        var boxes = lines.Select(line => Regex.Match(line, "<div class=\"([a-z-]+)\">@\\(\\(MarkupString\\)").Groups[1].Value).ToList();
        var css = File.ReadAllText(Path.Combine(ui, "wwwroot", "css", "app.css"));
        var contained = Regex.Match(css, @"((?:\.[a-z-]+,?\s+)+)\{\s*contain: paint;\s*\}").Groups[1].Value
            .Split([',', ' ', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

        Assert.IsNotEmpty(boxes);
        foreach (var box in boxes)
            CollectionAssert.Contains(contained, "." + box);
    }
}
