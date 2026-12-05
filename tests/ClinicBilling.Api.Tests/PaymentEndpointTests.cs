using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace ClinicBilling.Api.Tests;

public sealed class PaymentEndpointTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    [Theory]
    [InlineData("/api/payments/import", "{")]
    [InlineData("/api/payments/import", "null")]
    [InlineData("/api/payments/import", """{"providerReference":"PAY","amountCents":"80"}""")]
    [InlineData("/api/payments/import", """{"providerReference":"PAY","amountCents":0}""")]
    [InlineData("/api/payments/import", """{"providerReference":"PAY","amountCents":1,"invoiceReference":""}""")]
    [InlineData("/api/payments/bad.id/match", """{"invoiceReference":"INV","reason":"Verified"}""")]
    [InlineData("/api/payments/PAY/match", """{"invoiceReference":"INV","reason":" "}""")]
    public async Task InvalidRequestsReturnStableErrorBeforeDatabaseAccess(string path, string body)
    {
        using var application = factory.WithValidationStaff();
        using var client = application.CreateClient();
        await StaffTestRequests.RefreshCsrfAsync(client);
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var response = await client.PostAsync(path, content);
        await AssertError(response, HttpStatusCode.BadRequest, "invalid_request");
    }

    [Theory]
    [InlineData("application/x-www-form-urlencoded")]
    [InlineData("text/plain")]
    public async Task PaymentImportRequiresJson(string contentType)
    {
        using var application = factory.WithValidationStaff();
        using var client = application.CreateClient();
        await StaffTestRequests.RefreshCsrfAsync(client);
        using var body = new StringContent("providerReference=PAY&amountCents=1", Encoding.UTF8, contentType);
        using var response = await client.PostAsync("/api/payments/import", body);
        await AssertError(response, HttpStatusCode.UnsupportedMediaType, "invalid_request");
    }

    [Fact]
    public async Task PaymentImportDoesNotGrantCrossOriginBrowserAccess()
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/api/payments/import");
        request.Headers.Add("Origin", "https://example.invalid");
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "content-type");
        using var response = await client.SendAsync(request);
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Theory]
    [InlineData("/api/invoices", "", null)]
    [InlineData("/api/payments", "invalid-connection-string", null)]
    [InlineData("/api/invoices", "Server=127.0.0.1,1;Connect Timeout=1;ConnectRetryCount=0", null)]
    [InlineData("/api/payments/import", "", """{"providerReference":"PAY","amountCents":1}""")]
    [InlineData("/api/payments/PAY/match", "", """{"invoiceReference":"INV","reason":"Verified"}""")]
    [InlineData("/api/payments/PAY/audit", "", null)]
    public async Task UnavailableDatabaseIsReportedForValidRequests(string path, string connectionString, string? body)
    {
        using var authenticated = factory.WithValidationStaff();
        using var application = authenticated.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:ClinicBilling"] = connectionString
                })));
        using var client = application.CreateClient();
        if (body is not null) await StaffTestRequests.RefreshCsrfAsync(client);
        using var request = new HttpRequestMessage(body is null ? HttpMethod.Get : HttpMethod.Post, path);
        if (body is not null)
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");

        using var response = await client.SendAsync(request);
        await AssertError(response, HttpStatusCode.ServiceUnavailable, "database_unavailable");
    }

    private static async Task AssertError(HttpResponseMessage response, HttpStatusCode expected, string code)
    {
        Assert.Equal(expected, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var field = Assert.Single(body.RootElement.EnumerateObject());
        Assert.Equal("code", field.Name);
        Assert.Equal(code, field.Value.GetString());
    }
}
