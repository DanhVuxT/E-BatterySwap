using System.Net;
using Xunit;

namespace EBatterySwap.IntegrationTests;

public sealed class Stage5SimulatorCorsTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task Browser_preflight_allows_configured_simulator_origin_and_station_headers()
    {
        using var client = fixture.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/api/simulator/stations/1/heartbeat");
        request.Headers.Add("Origin", "http://localhost:5500");
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "content-type,x-station-key-id,x-station-secret");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("http://localhost:5500", response.Headers.GetValues("Access-Control-Allow-Origin").Single());
        var headers = response.Headers.GetValues("Access-Control-Allow-Headers").Single();
        Assert.Contains("x-station-key-id", headers, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("x-station-secret", headers, StringComparison.OrdinalIgnoreCase);
    }
}
