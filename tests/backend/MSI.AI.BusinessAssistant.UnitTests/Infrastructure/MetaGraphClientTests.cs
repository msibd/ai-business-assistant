using System.Net;
using System.Text;
using Microsoft.Extensions.Options;
using MSI.AI.BusinessAssistant.Infrastructure.Meta;

namespace MSI.AI.BusinessAssistant.UnitTests.Infrastructure;

/// <summary>Graph API client against canned HTTP answers (no network).</summary>
public sealed class MetaGraphClientTests
{
    private sealed class CannedHandler(Func<Uri, string?> answer) : HttpMessageHandler
    {
        public List<string> Paths { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Paths.Add(request.RequestUri!.AbsolutePath);
            var body = answer(request.RequestUri!);
            return Task.FromResult(body is null
                ? new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("{\"error\":{\"code\":100}}", Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    private static MetaGraphClient Client(CannedHandler handler) =>
        new(new HttpClient(handler), Options.Create(new MetaOptions { AppId = "1", AppSecret = "s" }));

    [Fact]
    public async Task Uses_me_accounts_when_it_lists_pages()
    {
        var handler = new CannedHandler(_ => """{"data":[{"id":"10","name":"Clinic","access_token":"pt","tasks":["MESSAGING"]}]}""");

        var pages = await Client(handler).GetPagesAsync("ut", TestContext.Current.CancellationToken);

        Assert.Equal("10", Assert.Single(pages).Id);
        Assert.DoesNotContain(handler.Paths, p => p.EndsWith("debug_token", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Falls_back_to_pages_granted_in_the_token_when_me_accounts_is_empty()
    {
        var handler = new CannedHandler(uri => uri.AbsolutePath switch
        {
            var p when p.EndsWith("/me/accounts", StringComparison.Ordinal) => """{"data":[]}""",
            var p when p.EndsWith("/debug_token", StringComparison.Ordinal) =>
                """{"data":{"granular_scopes":[{"scope":"pages_show_list","target_ids":["555","777"]},{"scope":"pages_messaging","target_ids":["555"]},{"scope":"email"}]}}""",
            var p when p.EndsWith("/555", StringComparison.Ordinal) => """{"id":"555","name":"Smile Dental Test","access_token":"page-token","tasks":["MODERATE"]}""",
            var p when p.EndsWith("/777", StringComparison.Ordinal) => """{"id":"777","name":"No token Page"}""", // cannot manage it
            _ => null,
        });

        var pages = await Client(handler).GetPagesAsync("ut", TestContext.Current.CancellationToken);

        var page = Assert.Single(pages);
        Assert.Equal(("555", "Smile Dental Test", "page-token"), (page.Id, page.Name, page.AccessToken));
    }
}
