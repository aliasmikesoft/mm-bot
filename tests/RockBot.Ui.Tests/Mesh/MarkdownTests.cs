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
}
