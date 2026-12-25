using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Options;
using RockBot.Ui.Auth;

namespace RockBot.Ui.Tests.Mesh;

/// <summary>
/// Google sign-in on the running app: who is let in, who is not, and that a configuration which
/// would leave the UI open stops it from starting. Requests never leave the process.
/// </summary>
[TestClass]
public sealed class SignInTests
{
    private const string Allowed = "owner@example.test";

    private static readonly Dictionary<string, string> SignInOn = new()
    {
        ["Auth:Enabled"] = "true",
        ["Auth:PublicBaseUrl"] = "https://bot.example.test",
        ["Auth:AllowedEmails:0"] = Allowed,
        ["Auth:Providers:Google:ClientId"] = "client-id",
        ["Auth:Providers:Google:ClientSecret"] = "client-secret",
    };

    private readonly FakeHost _host = new();

    private WebApplicationFactory<Program> App(IDictionary<string, string> settings) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(web =>
        {
            web.UseSetting("Host:Url", "http://host.test/");
            web.UseSetting("Host:AccessToken", "host-token");
            foreach (var (key, value) in settings)
                web.UseSetting(key, value);
            web.ConfigureServices(services => services.ConfigureAll<HttpClientFactoryOptions>(options =>
                options.HttpMessageHandlerBuilderActions.Add(b => b.PrimaryHandler = _host)));
        });

    private static HttpClient Browser(WebApplicationFactory<Program> app) =>
        app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false });

    /// <summary>A request carrying the cookie the app itself would have issued for these claims.</summary>
    private static HttpRequestMessage SignedIn(
        WebApplicationFactory<Program> app, string path, TimeSpan? expiresIn = null, params Claim[] claims)
    {
        var scheme = CookieAuthenticationDefaults.AuthenticationScheme;
        var cookies = app.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(scheme);
        var ticket = new AuthenticationTicket(
            new ClaimsPrincipal(new ClaimsIdentity(claims, "Google")),
            new AuthenticationProperties
            {
                IssuedUtc = DateTimeOffset.UtcNow.AddHours(-1),
                ExpiresUtc = DateTimeOffset.UtcNow + (expiresIn ?? TimeSpan.FromHours(1)),
            },
            scheme);
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("Cookie", $"{cookies.Cookie.Name}={cookies.TicketDataFormat.Protect(ticket)}");
        return request;
    }

    [TestMethod]
    [DataRow("/")]
    [DataRow("/workspace/raw/notes.txt")]
    [DataRow("/workspace/download/notes.txt")]
    public async Task AnAnonymousRequest_GoesToTheSignInPageAndNeverReachesTheHost(string path)
    {
        await using var app = App(SignInOn);
        using var response = await Browser(app).GetAsync(path);

        Assert.AreEqual(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith("https://bot.example.test/login?returnUrl=", response.Headers.Location!.ToString());
        Assert.IsEmpty(_host.Requests);
    }

    [TestMethod]
    public async Task TheAllowedAccount_ReadsAWorkspaceFile()
    {
        _host.Responder = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("file text") };
        await using var app = App(SignInOn);
        using var response = await Browser(app).SendAsync(SignedIn(app, "/workspace/raw/notes.txt", null,
            new Claim(ClaimTypes.Email, "Owner@Example.test"), new Claim("email_verified", "true")));

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.AreEqual("file text", await response.Content.ReadAsStringAsync());
        Assert.Contains("sandbox", response.Headers.GetValues("Content-Security-Policy").Single());
    }

    [TestMethod]
    [DataRow("someone@example.test", "true", DisplayName = "another address")]
    [DataRow(Allowed, "false", DisplayName = "the address, unverified")]
    [DataRow(null, "true", DisplayName = "no address")]
    public async Task AnyOtherAccount_IsDenied(string? email, string verified)
    {
        await using var app = App(SignInOn);
        var claims = new List<Claim> { new("email_verified", verified) };
        if (email is not null)
            claims.Add(new Claim(ClaimTypes.Email, email));
        using var response = await Browser(app).SendAsync(SignedIn(app, "/workspace/raw/notes.txt", null, [.. claims]));

        Assert.AreEqual(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/access-denied", response.Headers.Location!.ToString());
        Assert.IsEmpty(_host.Requests);
    }

    [TestMethod]
    public async Task AnExpiredSession_SignsInAgain()
    {
        await using var app = App(SignInOn);
        using var response = await Browser(app).SendAsync(SignedIn(app, "/workspace/raw/notes.txt", TimeSpan.FromMinutes(-1),
            new Claim(ClaimTypes.Email, Allowed)));

        Assert.AreEqual(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/login", response.Headers.Location!.ToString());
        Assert.IsEmpty(_host.Requests);
    }

    [TestMethod]
    public async Task TheSignInPage_OffersGoogleAndKeepsOnlyALocalReturnAddress()
    {
        await using var app = App(SignInOn);
        var browser = Browser(app);

        var page = await browser.GetStringAsync("/login?returnUrl=%2Fchat");
        Assert.Contains("Continue with Google", page);
        Assert.Contains("returnUrl=%2Fchat", page);
        // A background fetch of this link is blocked at the provider's address (mm-bot#5).
        Assert.MatchesRegex("<a [^>]*data-enhance-nav=\"false\"[^>]*href=\"/auth/challenge", page);

        var hostile = await browser.GetStringAsync("/login?returnUrl=https%3A%2F%2Fevil.test%2F");
        Assert.DoesNotContain("evil.test", hostile);
    }

    [TestMethod]
    public async Task TheChallenge_SendsGoogleThePublicCallbackAddress()
    {
        await using var app = App(SignInOn);
        var browser = Browser(app);
        using var response = await browser.GetAsync("/auth/challenge?provider=google&returnUrl=%2F");

        Assert.AreEqual(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!;
        Assert.AreEqual("accounts.google.com", location.Host);
        Assert.Contains("redirect_uri=" + Uri.EscapeDataString("https://bot.example.test/signin-google"), location.Query);

        using var unknown = await browser.GetAsync("/auth/challenge?provider=other");
        Assert.AreEqual("/login", unknown.Headers.Location!.ToString());
    }

    [TestMethod]
    public async Task TheDeniedPage_NamesTheAccountOnlyWhenThereIsOne()
    {
        await using var app = App(SignInOn);
        Assert.Contains("You are not signed in.", await Browser(app).GetStringAsync("/access-denied"));
    }

    [TestMethod]
    public async Task WithSignInOff_TheHealthAndSignInPagesStillAnswer()
    {
        await using var app = App(new Dictionary<string, string>());
        var browser = Browser(app);

        Assert.AreEqual("ok", await browser.GetStringAsync("/healthz"));
        Assert.AreEqual(HttpStatusCode.OK, (await browser.GetAsync("/health")).StatusCode);
        Assert.Contains("Sign-in is not enabled", await browser.GetStringAsync("/login"));
    }

    [TestMethod]
    [DataRow("Auth:Providers:Google:ClientSecret", "", "no identity provider is configured")]
    [DataRow("Auth:AllowedEmails:0", " ", "Refusing to start")]
    [DataRow("Auth:Providers:Other:ClientId", "x", "does not support")]
    [DataRow("Auth:PublicBaseUrl", "bot.example.test", "is not an absolute URL")]
    public void AnUnusableConfiguration_StopsTheStart(string key, string value, string message)
    {
        using var app = App(new Dictionary<string, string>(SignInOn) { [key] = value });
        var error = Assert.Throws<InvalidOperationException>(() => app.CreateClient());
        Assert.Contains(message, error.Message);
    }

    [TestMethod]
    [DataRow("a@example.test", true)]
    [DataRow("A@EXAMPLE.TEST ", true)]
    [DataRow("a@evil-example.test", false)]
    [DataRow("a@sub.example.test", false)]
    [DataRow("\"x@example.test\"@evil.test", false)]
    [DataRow("@example.test", false)]
    [DataRow("a@", false)]
    [DataRow("", false)]
    public void AnAllowedDomain_MatchesWholeDomainsOnly(string email, bool allowed) =>
        Assert.AreEqual(allowed, new UserAllowlist([], ["@Example.test", " "]).IsAllowed(email));

    [TestMethod]
    [DataRow("/chat?x=1", "/chat?x=1")]
    [DataRow("//evil.test", "/")]
    [DataRow("/\\evil.test", "/")]
    [DataRow("/:evil", "/")]
    [DataRow("https://evil.test", "/")]
    [DataRow("/a\r\nb", "/")]
    [DataRow(null, "/")]
    public void AReturnAddress_StaysOnThisSite(string? given, string expected) =>
        Assert.AreEqual(expected, LocalReturnUrl.Sanitize(given));
}
