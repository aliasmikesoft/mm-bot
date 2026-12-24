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
        var clock = 0, frame = null, handlers = {}, asked = null, watched = null;
        var button = {
            rect: { x: 10, y: 500, width: 90, height: 30 }, textContent: 'Approve',
            getBoundingClientRect: function () { return this.rect; },
            closest: function (s) { asked = s; return this; }
        };
        var other = { closest: function () { return null; } };
        var performance = { now: function () { return clock; } };
        var shown = [], timer = null, cleared = 0;
        var document = {
            activeElement: { tagName: 'BODY' },
            querySelectorAll: function (s) { watched = s; return [button]; },
            createElement: function () { return { setAttribute: function (n, v) { this[n] = v; }, textContent: '', isConnected: false }; },
            body: { appendChild: function (n) { n.isConnected = true; shown.push(n); } }
        };
        var window = {
            requestAnimationFrame: function (f) { frame = f; },
            setTimeout: function (f) { timer = f; return 1; },
            clearTimeout: function () { cleared++; timer = null; },
            addEventListener: function (type, f, capture) { if (capture === true) handlers[type] = f; }
        };
        function at(ms) { clock = ms; var f = frame; frame = null; f(); }
        function moveTo(x, y, w) { button.rect = { x: x, y: y, width: w, height: 30 }; }
        // made: when the reader acted, if the page only got to it later.
        function down(target, made) { handlers.pointerdown({ target: target, timeStamp: made === undefined ? clock : made }); }
        function change() { handlers.change({ target: other, timeStamp: clock }); }
        function key() { handlers.keydown({}); }
        // Blazor's handler runs unless the event is stopped; preventDefault alone does not stop it.
        function up(target, detail) {
            var stopped = false;
            handlers.click({ target: target, detail: detail, timeStamp: clock,
                preventDefault: function () { }, stopImmediatePropagation: function () { stopped = true; } });
            return !stopped;
        }
        function click(target) { down(target); return up(target, 1); }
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
    [DataRow("at(800); click(button)", true, DisplayName = "a button that stayed put")]
    [DataRow("at(300); click(button)", false, DisplayName = "a button that has just appeared")]
    [DataRow("at(690); click(button)", false, DisplayName = "not quite long enough")]
    [DataRow("at(800); moveTo(10, 200, 90); click(button)", false, DisplayName = "moved since the last frame")]
    [DataRow("at(800); moveTo(10, 200, 90); at(816); clock = 1000; click(button)", false, DisplayName = "moved a moment ago")]
    [DataRow("at(800); moveTo(10, 200, 90); at(816); at(1600); click(button)", true, DisplayName = "moved, then settled")]
    [DataRow("at(800); moveTo(60, 500, 90); click(button)", false, DisplayName = "moved sideways")]
    [DataRow("at(800); moveTo(10, 500, 190); click(button)", false, DisplayName = "grew")]
    [DataRow("at(800); button.textContent = 'Confirm reject'; at(816); click(button)", false, DisplayName = "became another button")]
    [DataRow("at(800); moveTo(10, 200, 90); at(816); clock = 900; down(button); at(1900); up(button, 1)", false, DisplayName = "pressed too early and held")]
    [DataRow("at(800); down(button); moveTo(10, 200, 90); at(816); at(1900); up(button, 1)", false, DisplayName = "moved during the press")]
    [DataRow("at(800); down(button); at(1900); up(button, 1)", true, DisplayName = "a long press on a settled button")]
    [DataRow("at(800); moveTo(10, 200, 90); at(816); at(1900); down(button, 900); up(button, 1)", false, DisplayName = "pressed too early, handled late")]
    [DataRow("at(800); click(other); clock = 920; click(button)", false, DisplayName = "just after a click elsewhere")]
    [DataRow("at(800); click(other); clock = 1600; click(button)", true, DisplayName = "well after a click elsewhere")]
    [DataRow("at(800); change(); clock = 920; click(button)", false, DisplayName = "just after a choice elsewhere")]
    [DataRow("at(800); down(button); change(); up(button, 1)", true, DisplayName = "a field committed by the press itself")]
    [DataRow("at(800); click(other); for (var i = 1; i < 9; i++) { clock += 110; down(button); } up(button, 1)", false, DisplayName = "a burst of clicks")]
    [DataRow("at(800); up(button, 1)", true, DisplayName = "an assistive click with no press, settled")]
    [DataRow("at(300); up(button, 1)", false, DisplayName = "an assistive click with no press, too soon")]
    [DataRow("at(800); up(other, 1); clock = 920; up(button, 1)", false, DisplayName = "an assistive click just after another")]
    [DataRow("at(800); down(other); handlers.pointercancel({}); clock = 1600; up(button, 1)", true, DisplayName = "an assistive click after a scroll by touch")]
    [DataRow("at(800); down(other); clock = 1600; up(button, 1)", false, DisplayName = "pressed elsewhere long ago")]
    [DataRow("at(800); down(other); up(button, 1)", false, DisplayName = "pressed elsewhere")]
    [DataRow("at(800); handlers.focus({ target: window }); clock = 1000; click(button)", false, DisplayName = "just back in the window")]
    [DataRow("at(800); handlers.focus({ target: window }); clock = 1600; click(button)", true, DisplayName = "back in the window a while")]
    [DataRow("at(800); handlers.focus({ target: other }); clock = 1000; click(button)", true, DisplayName = "a field on the page took the focus")]
    [DataRow("at(800); handlers.visibilitychange({}); clock = 1000; click(button)", false, DisplayName = "just back on the tab")]
    [DataRow("at(800); document.activeElement.tagName = 'IFRAME'; click(button)", false, DisplayName = "straight from an embedded page")]
    [DataRow("at(10); up(button, 0)", true, DisplayName = "the keyboard")]
    [DataRow("at(300); down(button); key(); up(button, 0)", true, DisplayName = "the keyboard after an abandoned early press")]
    [DataRow("at(300); click(button); up(button, 0)", true, DisplayName = "a script's click after a refused one")]
    [DataRow("at(10); down(button); up(button, 0)", false, DisplayName = "a tap that reports no detail")]
    [DataRow("at(10); click(other)", true, DisplayName = "anything else on the page")]
    public void AClickCountsOnlyOnAButtonThatStayedPut(string steps, bool reaches) =>
        Assert.AreEqual(reaches, Load().Evaluate(steps).AsBoolean());

    [TestMethod]
    public void AnIgnoredClickSaysSoAndACountedOneDoesNot()
    {
        var engine = Load();
        string Said() => engine.Evaluate("shown[0].textContent").AsString();

        Assert.AreEqual("status", engine.Evaluate("shown[0].role").AsString());
        engine.Execute("at(800); click(button);");
        Assert.AreEqual("", Said());

        engine.Execute("clock = 900; click(button);");
        Assert.Contains("not counted", Said());

        engine.Execute("cleared = 0; clock = 1000; click(button);"); // again: the line stays its full time
        Assert.AreEqual(1, engine.Evaluate("cleared").AsNumber());

        engine.Execute("timer();");
        Assert.AreEqual("", Said());
        Assert.AreEqual(1, engine.Evaluate("shown.length").AsNumber());
        // It must never take a click meant for what is under it.
        Assert.MatchesRegex(@"\.steady-notice \{[^}]*pointer-events: none;", File.ReadAllText(Path.Combine(Ui, "wwwroot", "css", "app.css")));
    }

    [TestMethod]
    public void ItRunsBeforeThePagesOwnHandlersAndCoversTheDecisionButtons()
    {
        var engine = Load();
        engine.Execute("click(button)"); // the stand-in page keeps only capturing handlers

        Assert.AreEqual(".approval-actions button, [data-steady] button", engine.Evaluate("asked").AsString());
        Assert.AreEqual(".approval-actions button, [data-steady] button", engine.Evaluate("watched").AsString());
        Assert.MatchesRegex("(?m)^ *<script src=\"@Assets\\[\"js/steady-buttons.js\"\\]\"></script>\\r?$",
            File.ReadAllText(Path.Combine(Ui, "Components", "App.razor")));
        Assert.Contains("<div class=\"remove-confirm\" role=\"alert\" data-steady>", File.ReadAllText(Path.Combine(Ui, "Pages", "Chat.razor")));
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
