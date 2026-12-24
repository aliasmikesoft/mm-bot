using System.Collections.Concurrent;
using System.Net;
using System.Text;
using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using RockBot.Ui.Services;

namespace RockBot.Ui.Tests.Mesh;

/// <summary>
/// The Host as the fork's own UI tests see it. This directory is the fork's (aliasmikesoft/mm-bot):
/// upstream has no file here, so a sync cannot conflict with it.
/// </summary>
internal sealed class FakeHost : HttpMessageHandler, IHttpClientFactory
{
    public ConcurrentQueue<(string Method, string PathAndQuery, string? Body)> Requests { get; } = new();

    /// <summary>The answer to a request; null is a 204.</summary>
    public Func<HttpRequestMessage, HttpResponseMessage?> Responder { get; set; } = _ => null;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
        Requests.Enqueue((request.Method.Method, request.RequestUri!.PathAndQuery, body));
        return Responder(request) ?? new HttpResponseMessage(HttpStatusCode.NoContent);
    }

    public HttpClient CreateClient(string name) =>
        new(this, disposeHandler: false) { BaseAddress = new Uri("http://host.test/") };

    public HostClient Client() => new(CreateClient(""), this);

    public int Count(string method, string pathAndQuery) =>
        Requests.Count(r => r.Method == method && r.PathAndQuery == pathAndQuery);

    public static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json"),
    };

    public static HttpResponseMessage Fail(string error) => new(HttpStatusCode.ServiceUnavailable)
    {
        Content = new StringContent($"{{\"error\":\"{error}\"}}", Encoding.UTF8, "application/json"),
    };

    /// <summary>A button by its text, inside <paramref name="root"/>.</summary>
    public static IElement Button(IParentNode root, string text) =>
        root.QuerySelectorAll("button").Single(b => b.TextContent.Trim() == text);

    /// <summary>The card whose heading starts with <paramref name="name"/>.</summary>
    public static IElement Card<T>(IRenderedComponent<T> cut, string name) where T : IComponent =>
        cut.FindAll("article").Single(a => a.QuerySelector("h4")!.TextContent.StartsWith(name, StringComparison.Ordinal));
}
