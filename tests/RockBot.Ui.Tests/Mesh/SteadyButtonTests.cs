using Jint;

namespace RockBot.Ui.Tests.Mesh;

/// <summary>
/// wwwroot/js/steady-buttons.js: a decision button takes a pointer click only when it has stayed in
/// place, so a card that moves as a reply loads never puts the wrong button under the reader's click.
/// The script runs against a stand-in page with one button and a clock the test sets.
/// </summary>
[TestClass]
public sealed class SteadyButtonTests
{
    private const string Page = """
        var clock = 0, frame = null, onClick = null, capturing = null, asked = null;
        var button = {
            rect: { x: 10, y: 500, width: 90, height: 30 }, textContent: 'Approve',
            getBoundingClientRect: function () { return this.rect; },
            closest: function (s) { asked = s; return this; }
        };
        var other = { closest: function () { return null; } };
        var performance = { now: function () { return clock; } };
        var document = { querySelectorAll: function () { return [button]; } };
        var window = {
            requestAnimationFrame: function (f) { frame = f; },
            addEventListener: function (type, f, capture) { if (type === 'click') { onClick = f; capturing = capture; } }
        };
        function at(ms) { clock = ms; frame(); }
        function click(target, detail) {
            var stopped = 0;
            onClick({ target: target, detail: detail,
                preventDefault: function () { stopped++; }, stopImmediatePropagation: function () { stopped++; } });
            return stopped === 0;
        }
        """;

    private static readonly string Ui = FindUi();

    private static Engine Load()
    {
        var engine = new Engine();
        engine.Execute(Page);
        engine.Execute(File.ReadAllText(Path.Combine(Ui, "wwwroot", "js", "steady-buttons.js")));
        engine.Execute("at(0);");
        return engine;
    }

    [TestMethod]
    [DataRow("at(800); click(button, 1)", true, DisplayName = "a button that stayed put")]
    [DataRow("at(300); click(button, 1)", false, DisplayName = "a button that has just appeared")]
    [DataRow("at(800); button.rect = { x: 10, y: 200, width: 90, height: 30 }; click(button, 1)", false, DisplayName = "moved since the last frame")]
    [DataRow("at(800); button.rect = { x: 10, y: 200, width: 90, height: 30 }; at(816); clock = 1000; click(button, 2)", false, DisplayName = "moved a moment ago")]
    [DataRow("at(800); button.rect = { x: 10, y: 200, width: 90, height: 30 }; at(816); at(1600); click(button, 1)", true, DisplayName = "moved, then settled")]
    [DataRow("at(800); button.textContent = 'Confirm reject'; at(816); click(button, 1)", false, DisplayName = "became another button")]
    [DataRow("at(10); click(button, 0)", true, DisplayName = "the keyboard")]
    [DataRow("at(10); click(other, 1)", true, DisplayName = "anything else on the page")]
    public void AClickCountsOnlyOnAButtonThatStayedPut(string steps, bool reaches) =>
        Assert.AreEqual(reaches, Load().Evaluate(steps).AsBoolean());

    [TestMethod]
    public void ItRunsBeforeThePagesOwnHandlersAndCoversTheDecisionButtons()
    {
        var engine = Load();
        engine.Execute("click(button, 1)");

        Assert.IsTrue(engine.Evaluate("capturing").AsBoolean());
        Assert.AreEqual(".approval-actions button", engine.Evaluate("asked").AsString());
        Assert.Contains("js/steady-buttons.js", File.ReadAllText(Path.Combine(Ui, "Components", "App.razor")));
        // Every Approve and Reject button is inside such a group.
        var card = File.ReadAllText(Path.Combine(Ui, "Components", "ApprovalCard.razor"));
        foreach (var handler in new[] { "ApproveAsync(null)", "ApproveAsync(ApprovalText.RepeatMinutes)", "ConfirmRejectAsync\"", "_rejecting = true\"" })
        {
            var before = card[..card.IndexOf(handler, StringComparison.Ordinal)];
            Assert.IsGreaterThan(before.LastIndexOf("</div>", StringComparison.Ordinal),
                before.LastIndexOf("<div class=\"approval-actions\">", StringComparison.Ordinal), handler);
        }
    }

    private static string FindUi()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "RockBot.slnx")))
            root = root.Parent;
        return Path.Combine(root!.FullName, "ui", "RockBot.Ui");
    }
}
