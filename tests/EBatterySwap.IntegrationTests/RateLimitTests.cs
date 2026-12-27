using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace EBatterySwap.IntegrationTests;
public sealed class RateLimitTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task Default_auth_quota_rejects_eleventh_request_with_retry_after()
    {
        using var app=fixture.WithWebHostBuilder(builder=>builder.ConfigureAppConfiguration((_,configuration)=>
            configuration.AddInMemoryCollection(new Dictionary<string,string?> { ["AuthRateLimit:PermitLimit"]=null })));
        using var client=app.CreateClient(new(){BaseAddress=new Uri("https://localhost")});
        for(var i=0;i<10;i++) Assert.Equal(HttpStatusCode.Unauthorized,(await client.PostAsJsonAsync("/api/auth/login",new{email="unknown-rate@test.local",password="12345678"})).StatusCode);
        var response=await client.PostAsJsonAsync("/api/auth/login",new{email="unknown-rate@test.local",password="12345678"});
        Assert.Equal(HttpStatusCode.TooManyRequests,response.StatusCode);
        Assert.True(response.Headers.RetryAfter?.Delta>TimeSpan.Zero);
    }
}
