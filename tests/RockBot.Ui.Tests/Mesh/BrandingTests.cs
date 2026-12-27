using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace RockBot.Ui.Tests.Mesh;

/// <summary>
/// The fork calls itself "mikesoft bot" and shows its own badge as the logo (#24). Upstream's
/// file names, namespaces, cookie and event names stay, so merges stay small; these tests fail when
/// a merge brings the old name or logo back to something a person sees.
/// </summary>
[TestClass]
public sealed partial class BrandingTests
{
    [TestMethod]
    [DataRow("/login", """<h1 class="login-title">mikesoft bot</h1>""")]
    [DataRow("/Error", "<title>mikesoft bot: something went wrong</title>")]
    public async Task ThePages_ShowTheName(string path, string expected)
    {
        using var app = App();
        using var client = app.CreateClient();

        StringAssert.Contains(await client.GetStringAsync(path), expected);
    }

    [TestMethod]
    [DataRow("rockbot-mark-64.png", "6641250d911f8ca5d3757b1b7f7feecdfcaab9a14359810483b4d0ad3210290d")]
    [DataRow("rockbot-mark-128.png", "86bbf2a020a240bb54493f68e3fe06729777519f633191cdd3471bc13b537a05")]
    public async Task TheLogo_IsTheBadge(string file, string sha256)
    {
        using var app = App();
        using var client = app.CreateClient();

        Assert.AreEqual(sha256, Convert.ToHexStringLower(SHA256.HashData(await client.GetByteArrayAsync("/images/" + file))));
    }

    /// <summary>
    /// Every other text: the name in the page sources outside comments, where it is not part of a
    /// namespace (RockBot.Ui), a file name or an event name.
    /// </summary>
    [TestMethod]
    public void NoPage_SaysTheOldName()
    {
        var pages = Directory.GetFiles(Path.Combine(Root(), "ui", "RockBot.Ui"), "*.razor", SearchOption.AllDirectories);
        Assert.IsGreaterThan(10, pages.Length);

        var found = pages.SelectMany(page => OldName().Matches(Comments().Replace(File.ReadAllText(page), ""))
            .Select(match => $"{Path.GetFileName(page)}: {match.Value}")).ToList();

        Assert.IsEmpty(found, string.Join("\n", found));
    }

    /// <summary>
    /// The same for what the services say (#27): a hint to the user or the model, an error, or a name
    /// sent to another service. The mesh does not ship upstream's command-line tool, so no message
    /// names one of its commands. Telemetry keeps upstream's names, so its dashboards still fit. A name
    /// straight after an escape such as \n counts too: in source that reads as one word.
    /// </summary>
    [TestMethod]
    public void NoMessage_SaysTheOldName()
    {
        string[] parts = ["src/RockBot.Bridge", "src/RockBot.Host", "src/RockBot.Kernel", "servers/RockBot.Web", "ui/RockBot.Ui"];
        string[] kept = ["\"invoke_agent rockbot\"", "\"gen_ai.agent.name\", \"rockbot\"", @"rockbot\\.attachments"];
        var files = parts.SelectMany(part => Directory.GetFiles(Path.Combine(Root(), part), "*.cs", SearchOption.AllDirectories))
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)).ToList();
        Assert.IsGreaterThan(100, files.Count);

        var found = files.SelectMany(file => Comments().Replace(File.ReadAllText(file), "").Split('\n')
            .Where(line => OldName().IsMatch(kept.Aggregate(line, (text, keep) => text.Replace(keep, "", StringComparison.Ordinal))))
            .Select(line => $"{Path.GetFileName(file)}: {line.Trim()}")).ToList();

        Assert.IsEmpty(found, string.Join("\n", found));
    }

    /// <summary>What the agent calls itself, and the names a push or a consent page shows.</summary>
    [TestMethod]
    [DataRow("src/RockBot.Kernel/Prompts/base.md", "You are mikesoft bot,")]
    [DataRow("src/RockBot.Host/SignInEndpoints.cs", "<title>mikesoft bot sign-in</title>")]
    [DataRow("src/RockBot.Bridge/Push/PushService.cs", "(request.Title) ? \"mikesoft bot\" :")]
    [DataRow("src/RockBot.Bridge/Mcp/McpOAuth.cs", "ClientName = \"mikesoft bot\"")]
    [DataRow("src/RockBot.Bridge/Mcp/McpOAuth.cs", "with the Sign in button in the banner at the top of mikesoft bot's chat page,")]
    [DataRow("src/RockBot.Bridge/Mcp/McpConnector.cs", "new Implementation { Name = \"mikesoft-bot\",")]
    [DataRow("src/RockBot.Bridge/BridgeOptions.cs", "public string Name { get; set; } = \"mikesoft-bot\";")]
    [DataRow("servers/RockBot.Web/Program.cs", "UserAgent.ParseAdd(\"mikesoft-bot-web/1.0\")")]
    [DataRow("servers/RockBot.Web/Program.cs", "Name = \"mikesoft-bot-web\"")]
    [DataRow("ui/RockBot.Ui/Services/HostClient.cs", "the address of mikesoft bot's Host")]
    public void TheOtherParts_UseTheName(string file, string expected) =>
        StringAssert.Contains(File.ReadAllText(Path.Combine(Root(), file)), expected);

    /// <summary>The names kept from upstream on purpose: changing either signs everyone out.</summary>
    [TestMethod]
    [DataRow("ui/RockBot.Ui/Auth/AuthSetup.cs", "cookie.Cookie.Name = \"rockbot.auth\";")]
    [DataRow("ui/RockBot.Ui/Services/DataProtectionSetup.cs", "ApplicationName = \"rockbot-blazor\";")]
    public void TheSession_KeepsItsNames(string file, string expected) =>
        StringAssert.Contains(File.ReadAllText(Path.Combine(Root(), file)), expected);

    [TestMethod]
    [DataRow("Login.razor")]
    [DataRow("AccessDenied.razor")]
    [DataRow("Chat.razor")]
    public void ThePages_UseThatLogo(string page) =>
        StringAssert.Contains(File.ReadAllText(Path.Combine(Root(), "ui", "RockBot.Ui", "Pages", page)), "@Assets[\"images/rockbot-mark-");

    private static WebApplicationFactory<Program> App() => new WebApplicationFactory<Program>().WithWebHostBuilder(web =>
    {
        web.UseSetting("Host:Url", "http://host.test/");
        web.UseSetting("Host:AccessToken", "host-token");
    });

    private static string Root()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "RockBot.slnx")))
            root = root.Parent;
        return root!.FullName;
    }

    [GeneratedRegex(@"@\*.*?\*@|<!--.*?-->|(?<!\S)/\*.*?\*/|(?<!\S)//[^\n]*", RegexOptions.Singleline)]
    private static partial Regex Comments();

    [GeneratedRegex(@"(?:\b|(?<=\\[nrt]))rock ?bot\b(?![-./]?\w)[^\n]*|>\s*RB\s*<", RegexOptions.IgnoreCase)]
    private static partial Regex OldName();
}
