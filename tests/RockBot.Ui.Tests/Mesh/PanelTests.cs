using System.Text.Json;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using RockBot.Ui.Components;
using RockBot.Ui.Services;
using static RockBot.Ui.Tests.Mesh.FakeHost;

namespace RockBot.Ui.Tests.Mesh;

/// <summary>The Schedules, Files and Operations panels and the agent info dialog, rendered with
/// bUnit against <see cref="FakeHost"/>.</summary>
[TestClass]
public sealed class PanelTests
{
    private const string SchedulesJson = """
        [{"id":"daily","sessionId":"s1","cron":"0 9 * * *","nextFire":"2027-01-02T09:00:00Z","timeZone":"UTC","prompt":"Say good morning","model":"strong","enabled":true,"paused":false,"gate":"check.sh","maxSkips":3,"skips":0},
         {"id":"held","sessionId":"s1","cron":null,"nextFire":null,"timeZone":"local","prompt":"Later","model":null,"enabled":true,"paused":true,"gate":null,"maxSkips":0,"skips":0},
         {"id":"old","sessionId":"s1","cron":null,"nextFire":null,"timeZone":"UTC","prompt":"Done","model":null,"enabled":false,"paused":false,"gate":null,"maxSkips":0,"skips":0}]
        """;

    // Long enough for a loaded CI agent; an assertion that holds returns at once.
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private readonly FakeHost _host = new();
    private readonly BunitContext _ctx = new();

    [TestInitialize]
    public void Init()
    {
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddSingleton(_host.Client());
    }

    [TestCleanup]
    public void Cleanup() => _ctx.Dispose();

    private IRenderedComponent<SchedulesPanel> Schedules()
    {
        _host.Responder = r => r.Method == HttpMethod.Get ? Json(SchedulesJson) : null;
        var cut = _ctx.Render<SchedulesPanel>(p => p.Add(x => x.Models, ["strong", "high"]));
        cut.WaitForAssertion(() => Assert.HasCount(3, cut.FindAll("article")), Wait);
        return cut;
    }

    [TestMethod]
    public void Schedules_ShowTheirGateAndStateAndOfferActionsOnlyWhileEnabled()
    {
        var cut = Schedules();
        var daily = Card(cut, "daily").TextContent;
        Assert.Contains("cron '0 9 * * *'", daily);
        Assert.Contains("model strong", daily);
        Assert.Contains("gate `check.sh`", daily);
        Assert.Contains("Say good morning", daily);
        Assert.Contains("one-shot, local, paused", Card(cut, "held").TextContent);
        Assert.Contains("ended or cancelled", Card(cut, "old").TextContent);
        Assert.IsEmpty(Card(cut, "old").QuerySelectorAll("button"));
    }

    [TestMethod]
    public async Task Schedules_PauseResumeAndShowEndedAskTheHost()
    {
        var cut = Schedules();
        await Button(Card(cut, "daily"), "Pause").ClickAsync();
        cut.WaitForAssertion(() => Assert.AreEqual(1, _host.Count("POST", "/schedules/daily/pause")), Wait);
        await Button(Card(cut, "held"), "Resume").ClickAsync();
        cut.WaitForAssertion(() => Assert.AreEqual(1, _host.Count("POST", "/schedules/held/resume")), Wait);
        await cut.Find("#rb-schedules-all").ChangeAsync(true);
        cut.WaitForAssertion(() => Assert.AreEqual(1, _host.Count("GET", "/schedules?all=true")), Wait);
    }

    [TestMethod]
    public async Task Schedules_CancelAsksOnceMoreAndAFailureStaysOnItsCard()
    {
        var cut = Schedules();
        await Button(Card(cut, "daily"), "Cancel").ClickAsync();
        Assert.AreEqual(0, _host.Count("POST", "/schedules/daily/cancel"));

        _host.Responder = r => r.Method == HttpMethod.Get ? Json(SchedulesJson) : Fail("the store is busy");
        await Button(Card(cut, "daily"), ScheduleText.CancelConfirm).ClickAsync();
        cut.WaitForAssertion(() => Assert.Contains("the store is busy", Card(cut, "daily").TextContent), Wait);
        Assert.AreEqual(1, _host.Count("POST", "/schedules/daily/cancel"));
        Assert.IsNull(Card(cut, "held").QuerySelector("[role=alert]"));

        await Button(Card(cut, "held"), "Resume").ClickAsync();
        cut.WaitForAssertion(() => Assert.Contains("the store is busy", Card(cut, "held").TextContent), Wait);
    }

    [TestMethod]
    public async Task Schedules_AnEditSendsOnlyWhatChangedAndStaysOpenWhenRefused()
    {
        var cut = Schedules();
        await Button(Card(cut, "daily"), "Edit").ClickAsync();
        await Button(Card(cut, "daily"), "Save").ClickAsync();
        cut.WaitForAssertion(() => Assert.IsEmpty(cut.FindAll("textarea")), Wait);
        Assert.IsFalse(_host.Requests.Any(r => r.Method == "PATCH"), "nothing changed, so nothing is sent");

        await Button(Card(cut, "daily"), "Edit").ClickAsync();
        await cut.Find("textarea").InputAsync("Say good evening");
        await cut.Find("select").ChangeAsync("high");
        _host.Responder = r => r.Method == HttpMethod.Get ? Json(SchedulesJson) : Fail("bad model");
        await Button(Card(cut, "daily"), "Save").ClickAsync();
        cut.WaitForAssertion(() => Assert.Contains("bad model", Card(cut, "daily").TextContent), Wait);

        _host.Responder = r => r.Method == HttpMethod.Get ? Json(SchedulesJson) : null;
        await Button(Card(cut, "daily"), "Save").ClickAsync();
        cut.WaitForAssertion(() => Assert.IsEmpty(cut.FindAll("textarea")), Wait);
        using var sent = JsonDocument.Parse(_host.Requests.Last(r => r.Method == "PATCH").Body!);
        Assert.AreEqual("Say good evening", sent.RootElement.GetProperty("prompt").GetString());
        Assert.AreEqual("high", sent.RootElement.GetProperty("model").GetString());
        Assert.IsFalse(sent.RootElement.TryGetProperty("cron", out var cron) && cron.ValueKind != JsonValueKind.Null);

        await Button(Card(cut, "daily"), "Edit").ClickAsync();
        await Button(Card(cut, "daily"), "Back").ClickAsync();
        cut.WaitForAssertion(() => Assert.IsEmpty(cut.FindAll("textarea")), Wait);
    }

    [TestMethod]
    public void Schedules_SayWhenThereAreNoneOrTheHostFails()
    {
        _host.Responder = _ => Json("[]");
        var none = _ctx.Render<SchedulesPanel>();
        none.WaitForAssertion(() => Assert.Contains("There are no schedules.", none.Markup), Wait);

        _host.Responder = _ => Fail("no database");
        var failed = _ctx.Render<SchedulesPanel>();
        failed.WaitForAssertion(() => Assert.Contains("no database", failed.Find("[role=alert]").TextContent), Wait);
    }

    [TestMethod]
    public async Task Files_ListFoldersFirstHideDotfilesAndLinkThroughTheUi()
    {
        _host.Responder = r => Json(r.RequestUri!.Query.Contains("docs", StringComparison.Ordinal)
            ? """{"path":"docs","entries":[]}"""
            : """
              {"path":".","entries":[
                {"name":"a b.png","directory":false,"size":2048,"modified":"2026-12-24T09:00:00Z"},
                {"name":"data.bin","directory":false,"size":10},
                {"name":".secret","directory":false,"size":1},
                {"name":"docs","directory":true}]}
              """);
        var cut = _ctx.Render<FilesPanel>();
        cut.WaitForAssertion(() => Assert.HasCount(3, cut.FindAll("tbody tr")), Wait);

        Assert.Contains("docs/", cut.FindAll("tbody tr")[0].TextContent);
        Assert.DoesNotContain(".secret", cut.Markup);
        Assert.Contains("2.0 KB", cut.Markup);
        Assert.HasCount(1, cut.FindAll("a[target=_blank]"));
        Assert.IsTrue(cut.FindAll("a").All(a => a.GetAttribute("href")!.StartsWith("/workspace/", StringComparison.Ordinal)));
        Assert.HasCount(1, cut.FindAll("a[href='/workspace/download/a%20b.png']"));

        await cut.Find("#rb-files-hidden").ChangeAsync(true);
        cut.WaitForAssertion(() => Assert.Contains(".secret", cut.Markup), Wait);

        await Button(cut.Find("tbody"), "docs/").ClickAsync();
        cut.WaitForAssertion(() => Assert.Contains("Nothing here yet.", cut.Markup), Wait);
        _ctx.JSInterop.VerifyInvoke("chatHelpers.setFilesPath", 3);

        await Button(cut.Find("nav"), "docs").ClickAsync();
        await Button(cut.Find("nav"), "workspace").ClickAsync();
        cut.WaitForAssertion(() => Assert.HasCount(4, cut.FindAll("tbody tr")), Wait);
    }

    [TestMethod]
    public void Files_AFolderThatCannotBeListedIsForgotten()
    {
        _ctx.JSInterop.Setup<string?>("chatHelpers.getFilesPath").SetResult("gone");
        _host.Responder = _ => Fail("no such folder");
        var cut = _ctx.Render<FilesPanel>();
        cut.WaitForAssertion(() => Assert.Contains("no such folder", cut.Find("[role=alert]").TextContent), Wait);
        _ctx.JSInterop.VerifyInvoke("chatHelpers.clearFilesPath");
        Assert.AreEqual(1, _host.Count("GET", "/workspace/files?path=gone"));
    }

    private static Operation Op(string id, string kind, string status) => new(
        id, kind, status, "mail", "sync", JsonDocument.Parse("{}").RootElement, "s1", "agent",
        new DateTimeOffset(2026, 12, 24, 9, 0, 0, TimeSpan.Zero), null, null, null);

    [TestMethod]
    public async Task Operations_CancelAndSignOutHappenOnlyAfterAYes()
    {
        List<string> cancelled = [], signedOut = [], signedIn = [], opened = [];
        var cut = _ctx.Render<OperationsPanel>(p => p
            .Add(x => x.Operations, [Op("op1", "task", "running"), Op("op2", "watch", "running"), Op("op3", "task", "completed")])
            .Add(x => x.SignInServers, [new McpSignInServer("todo", "signed-in", true, null), new McpSignInServer("money", "sign-in-required", false, null)])
            .Add(x => x.SessionLabel, s => $"Chat {s}")
            .Add(x => x.CancelErrors, new Dictionary<string, string> { ["op2"] = "too late" })
            .Add(x => x.SignInErrors, new Dictionary<string, string> { ["money"] = "refused" })
            .Add(x => x.SignInNotices, new Dictionary<string, string> { ["todo"] = "a note" })
            .Add(x => x.OnCancel, id => cancelled.Add(id))
            .Add(x => x.OnSignOut, name => signedOut.Add(name))
            .Add(x => x.OnSignIn, name => signedIn.Add(name))
            .Add(x => x.OnOpenSession, id => opened.Add(id)));

        var cards = cut.FindAll("article");
        Assert.HasCount(5, cards);
        Assert.Contains("too late", cards[1].TextContent);
        Assert.IsEmpty(cards[2].QuerySelectorAll(".approval-actions"));

        await Button(cards[0], "Cancel").ClickAsync();
        Assert.Contains(QuestionText.CancelConfirm, cut.Markup);
        await Button(cut.FindAll("article")[0], "No").ClickAsync();
        Assert.IsEmpty(cancelled);
        await Button(cut.FindAll("article")[0], "Cancel").ClickAsync();
        await Button(cut.FindAll("article")[0], "Yes").ClickAsync();
        CollectionAssert.AreEqual(new[] { "op1" }, cancelled);
        await Button(cut.FindAll("article")[0], "Chat s1").ClickAsync();
        CollectionAssert.AreEqual(new[] { "s1" }, opened);

        Assert.Contains("a note", Card(cut, "todo").TextContent);
        await Button(Card(cut, "todo"), "Sign out").ClickAsync();
        await Button(Card(cut, "todo"), "No").ClickAsync();
        Assert.IsEmpty(signedOut);
        await Button(Card(cut, "todo"), "Sign out").ClickAsync();
        await Button(Card(cut, "todo"), "Yes").ClickAsync();
        CollectionAssert.AreEqual(new[] { "todo" }, signedOut);

        Assert.Contains("refused", Card(cut, "money").TextContent);
        await Button(Card(cut, "money"), "Sign in").ClickAsync();
        CollectionAssert.AreEqual(new[] { "money" }, signedIn);
    }

    [TestMethod]
    public void Operations_SayWhenNothingRunsAndNoServerNeedsASignIn()
    {
        var cut = _ctx.Render<OperationsPanel>(p => p.Add(x => x.Operations, []));
        Assert.Contains(QuestionText.NothingRunning, cut.Markup);
        Assert.Contains(QuestionText.NoServers, cut.Markup);
    }

    [TestMethod]
    public async Task AgentInfo_ShowsUsageAndKeepsItWhenARefreshFails()
    {
        _host.Responder = _ => Json("""
            {"since":"2026-12-13T15:04:05Z",
             "periods":[{"name":"today","total":{"model":"","calls":1234,"inputTokens":5000,"cachedInputTokens":10,"outputTokens":20,"cost":1.5,"fallbackCalls":0,"fallbackCost":0},"skippedFires":7}],
             "models":[{"model":"strong","calls":3,"inputTokens":1,"cachedInputTokens":1,"outputTokens":1,"cost":0.25,"fallbackCalls":2,"fallbackCost":0.125}],
             "runs":[{"runId":"r1","sessionId":"s1","model":"strong","ended":"2026-12-24T09:00:00Z","calls":1,"inputTokens":1,"cachedInputTokens":0,"outputTokens":1,"cost":0.01}]}
            """);
        var closed = 0;
        var cut = _ctx.Render<AgentInfoDialog>(p => p
            .Add(x => x.Models, ["strong", "high"]).Add(x => x.DefaultModel, "strong")
            .Add(x => x.SessionLabel, s => $"Chat {s}")
            .Add(x => x.SignInServers, [new McpSignInServer("todo", "signed-in", true, null)])
            .Add(x => x.OnClose, () => closed++));
        cut.WaitForAssertion(() => Assert.Contains("1,234", cut.Markup), Wait);
        Assert.Contains("$1.5000", cut.Markup);
        Assert.Contains("2 calls, $0.1250", cut.Markup);
        Assert.Contains("Chat s1", cut.Markup);
        Assert.Contains("signed-in, connected", cut.Markup);
        Assert.HasCount(1, cut.FindAll(".info-tag"));

        _host.Responder = _ => Fail("the Host is restarting");
        await cut.Find("button[aria-label='Refresh agent info']").ClickAsync();
        cut.WaitForAssertion(() => Assert.Contains("couldn't be refreshed", cut.Find("[role=alert]").TextContent), Wait);
        Assert.Contains("1,234", cut.Markup);

        await cut.Find("[role=dialog]").KeyDownAsync(Key.Escape);
        Assert.AreEqual(1, closed);
    }
}
