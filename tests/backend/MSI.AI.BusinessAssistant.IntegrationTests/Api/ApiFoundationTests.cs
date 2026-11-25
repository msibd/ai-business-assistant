using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace MSI.AI.BusinessAssistant.IntegrationTests.Api;

public sealed class ApiFoundationTests(PostgresFixture postgres)
{
    private const string ThrowPath = "/__test/throw";

    [Fact]
    public async Task Liveness_returns_healthy()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = new TestApiFactory(await postgres.CreateDatabaseAsync(ct));
        using var client = factory.CreateClient();

        var response = await client.GetAsync(new Uri("/health/live", UriKind.Relative), ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync(ct));
    }

    [Fact]
    public async Task Readiness_is_healthy_when_database_is_reachable()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = new TestApiFactory(await postgres.CreateDatabaseAsync(ct));
        using var client = factory.CreateClient();

        var response = await client.GetAsync(new Uri("/health/ready", UriKind.Relative), ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Readiness_is_unhealthy_but_liveness_stays_healthy_when_database_is_down()
    {
        var ct = TestContext.Current.CancellationToken;
        // Port 1 on localhost: nothing listens, connection fails fast.
        await using var factory = new TestApiFactory("Host=127.0.0.1;Port=1;Database=x;Username=x;Password=x;Timeout=2");
        using var client = factory.CreateClient();

        var ready = await client.GetAsync(new Uri("/health/ready", UriKind.Relative), ct);
        var live = await client.GetAsync(new Uri("/health/live", UriKind.Relative), ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
    }

    [Fact]
    public async Task Unknown_route_returns_problem_details()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = new TestApiFactory(await postgres.CreateDatabaseAsync(ct));
        using var client = factory.CreateClient();

        var response = await client.GetAsync(new Uri("/does-not-exist", UriKind.Relative), ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Unhandled_exception_returns_500_problem_details_with_trace_id_and_no_internals()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var baseFactory = new TestApiFactory(await postgres.CreateDatabaseAsync(ct));
        await using var factory = baseFactory.WithWebHostBuilder(b =>
            b.ConfigureServices(s => s.AddTransient<IStartupFilter, ThrowingEndpointFilter>()));
        using var client = factory.CreateClient();

        var response = await client.GetAsync(new Uri(ThrowPath, UriKind.Relative), ct);
        var body = await response.Content.ReadAsStringAsync(ct);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain("top-secret", body, StringComparison.Ordinal);
        using var json = JsonDocument.Parse(body);
        Assert.True(json.RootElement.TryGetProperty("traceId", out _));
    }

    [Fact]
    public async Task Startup_fails_when_connection_string_is_missing()
    {
        await using var factory = new TestApiFactory(string.Empty);

        Assert.ThrowsAny<Exception>(() => factory.CreateClient());
    }

    /// <summary>Adds a test-only endpoint after the app pipeline, so the app's exception handler wraps it.</summary>
    private sealed class ThrowingEndpointFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            app.Map(ThrowPath, branch => branch.Run(_ =>
                throw new InvalidOperationException("top-secret internal detail")));
        };
    }
}
