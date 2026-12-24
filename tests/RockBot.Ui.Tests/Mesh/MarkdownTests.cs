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
    [DataRow("before <select><option>x</option></select> after", "<select")]
    [DataRow("before <textarea>x</textarea> after", "<textarea")]
    [DataRow("before <form><button>x</button></form> after", "<form")]
    [DataRow("before <button>x</button> after", "<button")]
    [DataRow("before <datalist id=\"d\"><option>x</option></datalist> after", "<datalist")]
    [DataRow("before <input type=\"date\"> after", "date")]
    [DataRow("before <input list=\"d\"> after", "list=")]
    [DataRow("before <b accesskey=\"a\" contenteditable>x</b> after", "accesskey")]
    [DataRow("before <b accesskey=\"a\" contenteditable>x</b> after", "contenteditable")]
    public void AReplyHoldsNoFormControls(string markdown, string forbidden)
    {
        var html = SafeMarkdownRenderer.RenderSafe(markdown);

        Assert.DoesNotContain(forbidden, html);
        Assert.Contains("before", html);
        Assert.Contains("after", html);
    }

    [TestMethod]
    [DataRow("Click the <button> and wait.\n\nSecond.\n\n| a |\n|---|\n| b |", "&lt;button&gt;")]
    [DataRow("Use a <select> here.\n\nSecond.\n\n| a |\n|---|\n| b |", "&lt;select&gt;")]
    [DataRow("Use a <textarea> here.\n\nSecond.\n\n| a |\n|---|\n| b |", "&lt;textarea&gt;")]
    [DataRow("Open the <form> and wait.\n\nSecond.\n\n| a |\n|---|\n| b |", "&lt;form&gt;")]
    [DataRow("<form>\n\nSecond.\n\n| a |\n|---|\n| b |", "Second")]
    [DataRow("<div>\n<button>\n</div>\n\nSecond.\n\n| a |\n|---|\n| b |", "Second")]
    public void AFormTagNeverTakesTheRestOfTheReplyWithIt(string markdown, string shown)
    {
        var html = SafeMarkdownRenderer.RenderSafe(markdown);

        Assert.Contains(shown, html);
        Assert.Contains("Second.", html);
        Assert.Contains("<td>b</td>", html);
        Assert.DoesNotMatchRegex("<(button|select|textarea|form)", html);
    }

    [TestMethod]
    [DataRow("<form>\n<script>alert(1)</script><b onclick=\"alert(1)\">kept</b><a href=\"javascript:alert(1)\">x</a>\n</form>")]
    [DataRow("<div>\n<select><option><button><textarea></select><script>alert(1)</script><b onclick=\"alert(1)\">kept</b>\n</div>\n\nkept")]
    [DataRow("<form><form><button><button><b onclick=\"alert(1)\">kept</b></form>")]
    public void WhatWasInsideAFormTagIsStillFiltered(string markdown)
    {
        var html = SafeMarkdownRenderer.RenderSafe(markdown);

        Assert.Contains("kept", html);
        Assert.DoesNotMatchRegex("<(script|form|button|select|option|textarea)|<b onclick|href=\"javascript", html);
    }

    [TestMethod]
    [DataRow("- [x] done", true)]
    [DataRow("- [ ] to do", false)]
    [DataRow("<input>", false)]
    [DataRow("<input type=\"text\">", false)]
    public void ATaskListKeepsItsCheckbox(string markdown, bool ticked)
    {
        var html = SafeMarkdownRenderer.RenderSafe(markdown);

        Assert.Contains("type=\"checkbox\"", html);
        Assert.Contains("disabled", html);
        Assert.AreEqual(ticked, html.Contains("checked", StringComparison.Ordinal));
    }

    [TestMethod]
    [DataRow("<folder>", "folder")]
    [DataRow("</b>", "b")]
    [DataRow("<!-- note -->", null)]
    public void ATagHasAName(string tag, string? name) =>
        Assert.AreEqual(name, KnownMarkupTags.GetTagName(tag));
}
