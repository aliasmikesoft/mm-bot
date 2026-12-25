using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using RockBot.Ui.Auth;

namespace RockBot.Ui.Tests.Mesh;

/// <summary>
/// Sign-in through an OpenID Connect issuer, from the button to the first page, against an issuer
/// that lives in the test: who is let in by account id or address, and what is refused.
/// </summary>
[TestClass]
public sealed class OidcSignInTests : IDisposable
{
    private const string Subject = "64f000000000000000000001";
    private const string Issuer = "https://login.example.test/";

    private static readonly Dictionary<string, string> OidcOn = new()
    {
        ["Auth:Enabled"] = "true",
        ["Auth:PublicBaseUrl"] = "https://bot.example.test",
        ["Auth:AllowedSubjects:0"] = Subject,
        ["Auth:Providers:Oidc:Authority"] = "https://login.example.test",
        ["Auth:Providers:Oidc:DisplayName"] = "Example",
        ["Auth:Providers:Oidc:ClientId"] = "bot",
        ["Auth:Providers:Oidc:ClientSecret"] = "client-secret",
    };

    private readonly FakeHost _host = new()
    {
        Responder = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("file text") },
    };
    private readonly FakeIssuer _issuer = new();

    public void Dispose() => _issuer.Dispose();

    private WebApplicationFactory<Program> App(IDictionary<string, string> settings) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(web =>
        {
            web.UseSetting("Host:Url", "http://host.test/");
            web.UseSetting("Host:AccessToken", "host-token");
            foreach (var (key, value) in settings)
                web.UseSetting(key, value);
            web.ConfigureTestServices(services =>
            {
                services.ConfigureAll<HttpClientFactoryOptions>(options =>
                    options.HttpMessageHandlerBuilderActions.Add(b => b.PrimaryHandler = _host));
                services.Configure<OpenIdConnectOptions>(AuthProviderRegistry.OidcScheme,
                    options => options.BackchannelHttpHandler = _issuer);
            });
        });

    /// <summary>Presses the button, has the issuer sign the account in, and opens a workspace file.</summary>
    private async Task<HttpResponseMessage> SignInAndReadAFile(
        WebApplicationFactory<Program> app, Dictionary<string, object> claims)
    {
        var browser = app.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("https://bot.example.test"),
        });
        using var challenge = await browser.GetAsync("/auth/challenge?provider=oidc&returnUrl=%2Fchat");
        var query = QueryHelpers.ParseQuery(challenge.Headers.Location!.Query);
        _issuer.Claims = new(claims) { ["nonce"] = query["nonce"].ToString() };

        using var callback = await browser.PostAsync("/signin-oidc", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["code"] = "the-code",
            ["state"] = query["state"].ToString(),
        }));
        Assert.AreEqual(HttpStatusCode.Redirect, callback.StatusCode);
        Assert.AreEqual("/chat", callback.Headers.Location!.ToString());
        return await browser.GetAsync("/workspace/raw/notes.txt");
    }

    [TestMethod]
    public async Task TheAllowedAccountId_SignsIn_WhateverItsAddressSays()
    {
        await using var app = App(OidcOn);
        using var response = await SignInAndReadAFile(app, new()
        {
            ["sub"] = Subject, ["email"] = "owner@example.test", ["email_verified"] = false,
        });

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.AreEqual("file text", await response.Content.ReadAsStringAsync());
        Assert.Contains("code_verifier=", _issuer.TokenRequest);
        Assert.Contains("redirect_uri=" + Uri.EscapeDataString("https://bot.example.test/signin-oidc"), _issuer.TokenRequest);
    }

    [TestMethod]
    [DataRow("64f000000000000000000002", true, HttpStatusCode.Redirect, DisplayName = "another account id")]
    [DataRow("64F000000000000000000001", true, HttpStatusCode.Redirect, DisplayName = "the id is compared exactly")]
    public async Task AnyOtherAccount_IsDenied(string subject, bool verified, HttpStatusCode expected)
    {
        await using var app = App(OidcOn);
        using var response = await SignInAndReadAFile(app, new()
        {
            ["sub"] = subject, ["email"] = "owner@example.test", ["email_verified"] = verified,
        });

        Assert.AreEqual(expected, response.StatusCode);
        Assert.Contains("/access-denied", response.Headers.Location!.ToString());
        Assert.IsEmpty(_host.Requests);
    }

    [TestMethod]
    [DataRow(true, true)]
    [DataRow(false, false)]
    [DataRow("true", true)]
    [DataRow(null, false, DisplayName = "an issuer that does not say")]
    [DataRow("", false)]
    [DataRow("no", false)]
    [DataRow(0, false)]
    [DataRow("json-null", false, DisplayName = "null")]
    public async Task AnAllowedAddress_MustBeVerified(object? verified, bool allowed)
    {
        await using var app = App(new Dictionary<string, string>(OidcOn)
        {
            ["Auth:AllowedSubjects:0"] = "", ["Auth:AllowedEmails:0"] = "owner@example.test",
        });
        var claims = new Dictionary<string, object> { ["sub"] = "other", ["email"] = "owner@example.test" };
        if (verified is not null)
            claims["email_verified"] = verified is "json-null" ? JsonDocument.Parse("null").RootElement : verified;
        using var response = await SignInAndReadAFile(app, claims);

        Assert.AreEqual(allowed ? HttpStatusCode.OK : HttpStatusCode.Redirect, response.StatusCode);
    }

    [TestMethod]
    public void AnAccountId_CountsOnlyForTheOidcProvider()
    {
        var allowlist = new UserAllowlist([], [], [Subject]);
        ClaimsPrincipal From(string provider) => new(new ClaimsIdentity([new Claim("sub", Subject)], provider));

        Assert.IsTrue(allowlist.IsAllowed(From("Oidc")));
        Assert.IsFalse(allowlist.IsAllowed(From("Google")));
    }

    /// <summary>Settings whose loss no sign-in would show: read back as the app configured them.</summary>
    [TestMethod]
    public void TheProvider_KeepsItsProtections()
    {
        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(web =>
        {
            web.UseSetting("Host:Url", "http://host.test/");
            web.UseSetting("Host:AccessToken", "host-token");
            foreach (var (key, value) in OidcOn)
                web.UseSetting(key, value);
        });
        var oidc = app.Services.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>().Get(AuthProviderRegistry.OidcScheme);

        Assert.IsFalse(oidc.RemoteSignOutPath.HasValue, "another site could sign the user out");
        Assert.IsFalse(((SocketsHttpHandler)oidc.BackchannelHttpHandler!).AllowAutoRedirect, "the secret could follow a redirect");
        Assert.IsTrue(oidc.TokenValidationParameters.ValidateIssuer);
        Assert.IsTrue(oidc.TokenValidationParameters.ValidateAudience);
        Assert.IsTrue(oidc.RequireHttpsMetadata);
        Assert.IsFalse(oidc.SaveTokens);
        CollectionAssert.AreEquivalent(new[] { "openid", "email" }, oidc.Scope.ToArray());
    }

    [TestMethod]
    [DataRow("a@example.test", "a@example.test")]
    [DataRow(null, "account " + Subject)]
    public void ADeniedAccount_IsNamedByItsAddressOrItsId(string? email, string expected)
    {
        var identity = new ClaimsIdentity([new Claim("sub", Subject)], "Oidc");
        if (email is not null)
            identity.AddClaim(new Claim("email", email));
        Assert.AreEqual(expected, UserAllowlist.Describe(new ClaimsPrincipal(identity)));
    }

    [TestMethod]
    public async Task TheSignInPage_ShowsTheConfiguredName()
    {
        await using var app = App(OidcOn);
        var page = await app.CreateClient().GetStringAsync("/login");
        Assert.Contains("Continue with Example", page);
        Assert.DoesNotContain("Continue with Google", page);
    }

    [TestMethod]
    [DataRow("Auth:Providers:Oidc:Authority", "", "absolute https address")]
    [DataRow("Auth:Providers:Oidc:Authority", "http://login.example.test", "absolute https address")]
    [DataRow("Auth:Providers:Oidc:ClientSecret", "", "no identity provider is configured")]
    [DataRow("Auth:AllowedSubjects:0", " ", "Refusing to start")]
    public void AnUnusableConfiguration_StopsTheStart(string key, string value, string message)
    {
        using var app = App(new Dictionary<string, string>(OidcOn) { [key] = value });
        var error = Assert.Throws<InvalidOperationException>(() => app.CreateClient());
        Assert.Contains(message, error.Message);
    }

    [TestMethod]
    public void AccountIdsBesideGoogleAlone_StopTheStart()
    {
        using var app = App(new Dictionary<string, string>
        {
            ["Auth:Enabled"] = "true",
            ["Auth:AllowedSubjects:0"] = Subject,
            ["Auth:Providers:Google:ClientId"] = "id",
            ["Auth:Providers:Google:ClientSecret"] = "secret",
        });
        Assert.Contains("Refusing to start", Assert.Throws<InvalidOperationException>(() => app.CreateClient()).Message);
    }

    /// <summary>Discovery, keys and the token endpoint, answered in the process.</summary>
    private sealed class FakeIssuer : HttpMessageHandler
    {
        private readonly RSA _rsa = RSA.Create(2048);

        public Dictionary<string, object> Claims { get; set; } = [];
        public string TokenRequest { get; private set; } = "";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var key = new RsaSecurityKey(_rsa) { KeyId = "k1" };
            object body;
            switch (request.RequestUri!.AbsolutePath)
            {
                case "/.well-known/openid-configuration":
                    body = new Dictionary<string, string>
                    {
                        ["issuer"] = Issuer,
                        ["authorization_endpoint"] = Issuer + "connect/authorize",
                        ["token_endpoint"] = Issuer + "connect/token",
                        ["jwks_uri"] = Issuer + "jwks",
                    };
                    break;
                case "/jwks":
                    var p = _rsa.ExportParameters(false);
                    body = new { keys = new[] { new { kty = "RSA", kid = "k1", use = "sig", alg = "RS256",
                        n = Base64UrlEncoder.Encode(p.Modulus), e = Base64UrlEncoder.Encode(p.Exponent) } } };
                    break;
                case "/connect/token":
                    TokenRequest = await request.Content!.ReadAsStringAsync(ct);
                    var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
                    {
                        Issuer = Issuer, Audience = "bot", Claims = Claims,
                        SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.RsaSha256),
                    });
                    body = new { access_token = "unused", token_type = "Bearer", expires_in = 60, id_token = token };
                    break;
                default:
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"),
            };
        }

        protected override void Dispose(bool disposing)
        {
            // The app disposes its handler with itself; the key lives as long as the test.
            if (disposing)
                _rsa.Dispose();
            base.Dispose(disposing);
        }
    }
}
