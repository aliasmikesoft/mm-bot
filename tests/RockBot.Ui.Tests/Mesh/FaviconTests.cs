using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace RockBot.Ui.Tests.Mesh;

/// <summary>
/// The fork shows the shared mikesoft icon (#17). Only the bytes of upstream's .ico files change;
/// their names and App.razor stay upstream's, so an upstream merge that restores one fails here.
/// </summary>
[TestClass]
public sealed class FaviconTests
{
    [TestMethod]
    [DataRow("favicon.ico", "885852a1ab108af217a2c4f91ed1396e5d62c370879cff7e192f63e29d2fea08")]
    [DataRow("rockbot-16.ico", "e015387f45a02e6868c0f24b4d5c7a7178ea5e316b53aefc3ff2ac0814daee11")]
    [DataRow("rockbot-32.ico", "9b8effb01f05c1ff4cb3ceae80274962b971b183196b2c8d2515a10d4ea33b9e")]
    [DataRow("rockbot-48.ico", "02de1c75a3d2da64a35adc6f9a91479ee3f8c4480144e0af645002f449ff97c4")]
    [DataRow("rockbot-64.ico", "4184fae0a66f8e8f36264ff39010b42831898a55319e7a518edc633ce690c5ad")]
    [DataRow("rockbot-128.ico", "6b2b4fe9f1461118cc0d33138f1022cc0631f2f3ccb2cfd738a004b3e76a66b1")]
    [DataRow("rockbot-256.ico", "885852a1ab108af217a2c4f91ed1396e5d62c370879cff7e192f63e29d2fea08")]
    public async Task EachIcon_IsLinked_AndServedAsTheSharedMikesoftIcon(string file, string sha256)
    {
        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(web =>
        {
            web.UseSetting("Host:Url", "http://host.test/");
            web.UseSetting("Host:AccessToken", "host-token");
        });
        using var client = app.CreateClient();

        using var response = await client.GetAsync("/" + file);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.AreEqual(sha256, Convert.ToHexStringLower(SHA256.HashData(bytes)));

        // The link may carry a fingerprint: rockbot-16.abc123.ico.
        var name = Regex.Escape(Path.GetFileNameWithoutExtension(file));
        StringAssert.Matches(await client.GetStringAsync("/login"), new Regex($"""rel="icon"[^>]*href="{name}(\.\w+)?\.ico"""));
    }
}
