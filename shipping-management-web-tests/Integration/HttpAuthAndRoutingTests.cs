using System.Net;
using BTLWebVanChuyen.Tests.Infrastructure;

namespace BTLWebVanChuyen.Tests.Integration;

public class HttpAuthAndRoutingTests
{
    [Fact]
    public async Task Unauthenticated_OrderDetails_RedirectsToAuthLogin_NotIdentityAccountLogin()
    {
        await using var factory = new TestWebApplicationFactory();
        var data = await factory.SeedBasicScenarioAsync();
        using var client = factory.CreateNoRedirectClient();

        var response = await client.GetAsync($"/Order/Details/{data.OrderId}");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.NotNull(response.Headers.Location);
        var location = response.Headers.Location!.ToString();
        Assert.Contains("/Auth/Login", location, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("/Identity/Account/Login", location, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Unauthenticated_PublicDetails_WithValidTrackingCode_Returns200WithoutPii()
    {
        await using var factory = new TestWebApplicationFactory();
        var data = await factory.SeedBasicScenarioAsync();
        using var client = factory.CreateNoRedirectClient();

        var response = await client.GetAsync($"/Order/PublicDetails?trackingCode={Uri.EscapeDataString(data.TrackingCode)}");
        var html = await response.Content.ReadAsStringAsync();
        var decodedHtml = WebUtility.HtmlDecode(html);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(data.TrackingCode, decodedHtml);
        Assert.Contains("Hà Nội", decodedHtml);
        Assert.Contains("Hồ Chí Minh", decodedHtml);

        // Must NOT expose PII or internal notes/prices
        Assert.DoesNotContain("Nguyen Van Khach PII", decodedHtml);
        Assert.DoesNotContain("Tran Thi Nguoi Nhan PII", decodedHtml);
        Assert.DoesNotContain("0987654321", decodedHtml);
        Assert.DoesNotContain("0912345678", decodedHtml);
        Assert.DoesNotContain("10 Secret Pickup Addr", decodedHtml);
        Assert.DoesNotContain("20 Secret Delivery Addr", decodedHtml);
        Assert.DoesNotContain("43,000", decodedHtml);
        Assert.DoesNotContain("43.000", decodedHtml);
        Assert.DoesNotContain("thông tin nội bộ nhạy cảm", decodedHtml);
    }

    [Theory]
    [InlineData("/Order/PublicDetails/1")]
    [InlineData("/Order/PublicDetails")]
    [InlineData("/Order/PublicDetails?trackingCode=MVD_DOES_NOT_EXIST")]
    public async Task Unauthenticated_PublicDetails_BySequentialIdOrInvalidCode_RedirectsToTrackingWithoutDumpingPii(string url)
    {
        await using var factory = new TestWebApplicationFactory();
        await factory.SeedBasicScenarioAsync();
        using var client = factory.CreateNoRedirectClient();

        var response = await client.GetAsync(url);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.NotNull(response.Headers.Location);
        Assert.Contains("/Order/Tracking", response.Headers.Location!.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("/Price/Create")]
    [InlineData("/Price/Edit/1")]
    [InlineData("/Price/Delete/1")]
    public async Task Customer_AccessingPriceManagementEndpoints_IsForbidden(string pathTemplate)
    {
        await using var factory = new TestWebApplicationFactory();
        var data = await factory.SeedBasicScenarioAsync();
        var path = pathTemplate.Replace("/1", $"/{data.PriceTableId}");

        using var customerClient = await factory.CreateAuthenticatedClientAsync("customer@test.local", "Customer@1234");

        // Browser navigation redirects to /Auth/AccessDenied
        var browserResponse = await customerClient.GetAsync(path);
        Assert.Equal(HttpStatusCode.Redirect, browserResponse.StatusCode);
        Assert.NotNull(browserResponse.Headers.Location);
        Assert.Contains("/Auth/AccessDenied", browserResponse.Headers.Location!.ToString(), StringComparison.OrdinalIgnoreCase);

        // Ajax/API request receives 403 Forbidden directly
        using var ajaxRequest = new HttpRequestMessage(HttpMethod.Get, path);
        ajaxRequest.Headers.Add("X-Requested-With", "XMLHttpRequest");
        var ajaxResponse = await customerClient.SendAsync(ajaxRequest);
        Assert.Equal(HttpStatusCode.Forbidden, ajaxResponse.StatusCode);
    }

    [Fact]
    public async Task Admin_AccessingShipmentBatchDetailsAndEdit_ReturnsOkWithoutServerError()
    {
        await using var factory = new TestWebApplicationFactory();
        var data = await factory.SeedBasicScenarioAsync();
        using var adminClient = await factory.CreateAuthenticatedClientAsync("admin@test.local", "Admin@1234");

        var detailsResponse = await adminClient.GetAsync($"/ShipmentBatch/Details/{data.ShipmentBatchId}");
        var detailsHtml = await detailsResponse.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, detailsResponse.StatusCode);
        Assert.Contains("LO_261130_TEST01", detailsHtml);

        var editResponse = await adminClient.GetAsync($"/ShipmentBatch/Edit/{data.ShipmentBatchId}");
        var editHtml = await editResponse.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, editResponse.StatusCode);
        Assert.Contains("LO_261130_TEST01", editHtml);
    }

    [Fact]
    public async Task ReportIndex_RedirectsCleanlyToSummaryReport_AndRenders200ForAdmin()
    {
        await using var factory = new TestWebApplicationFactory();
        await factory.SeedBasicScenarioAsync();
        using var adminClient = await factory.CreateAuthenticatedClientAsync("admin@test.local", "Admin@1234");

        var indexResponse = await adminClient.GetAsync("/Report");
        Assert.Equal(HttpStatusCode.Redirect, indexResponse.StatusCode);
        Assert.NotNull(indexResponse.Headers.Location);
        var redirectPath = indexResponse.Headers.Location!.ToString();
        Assert.Contains("/Report/SummaryReport", redirectPath, StringComparison.OrdinalIgnoreCase);

        var summaryResponse = await adminClient.GetAsync(redirectPath);
        Assert.Equal(HttpStatusCode.OK, summaryResponse.StatusCode);
    }
}
