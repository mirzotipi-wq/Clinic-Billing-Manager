using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace ClinicBilling.Api.Tests;

public sealed class HealthEndpointTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    [Theory]
    [InlineData("/api/health", "", HttpStatusCode.OK, "ok")]
    [InlineData("/api/ready", "", HttpStatusCode.ServiceUnavailable, "unconfigured")]
    [InlineData("/api/health", "invalid-connection-string", HttpStatusCode.OK, "ok")]
    [InlineData("/api/ready", "invalid-connection-string", HttpStatusCode.ServiceUnavailable, "unavailable")]
    [InlineData("/api/ready", "Server=127.0.0.1,1;Connect Timeout=1;ConnectRetryCount=0", HttpStatusCode.ServiceUnavailable, "unavailable")]
    public async Task GetReturnsExpectedStatus(
        string path, string connectionString, HttpStatusCode expectedCode, string expectedStatus)
    {
        using var application = factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:ClinicBilling"] = connectionString
                })));
        using var client = application.CreateClient();
        using var response = await client.GetAsync(path);

        Assert.Equal(expectedCode, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        using var payload = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var status = Assert.Single(payload.RootElement.EnumerateObject());
        Assert.Equal("status", status.Name);
        Assert.Equal(expectedStatus, status.Value.GetString());
    }
}
