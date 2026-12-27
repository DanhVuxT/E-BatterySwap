using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EBatterySwap.Domain.Entities;
using EBatterySwap.Domain.Enums;
using EBatterySwap.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Xunit;
namespace EBatterySwap.IntegrationTests;
public sealed class HandoverFilterTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task Handover_filters_apply_before_paging_and_reject_invalid_ranges()
    {
        var email=$"history-{Guid.NewGuid():N}@test.local";long actor=0,vehicle=0,customer=0,battery=0;
        await fixture.InDatabase(async db=>{
            await new AdminBootstrapper(db,new PasswordService()).CreateAsync(email,"12345678",default);
            actor=await db.Users.Where(x=>x.Email==email.ToUpper()).Select(x=>x.UserId).SingleAsync();
            var v=await db.Vehicles.FirstAsync();vehicle=v.VehicleId;customer=v.UserId;
            for(var i=0;i<2;i++){
                var b=new Battery{SerialNumber=Guid.NewGuid().ToString("N"),LocationType=BatteryLocationType.Storage,OperationalStatus=BatteryOperationalStatus.Normal,CreatedAt=DateTime.UtcNow};db.Batteries.Add(b);await db.SaveChangesAsync();battery=b.BatteryId;
                db.BatteryAssignments.Add(new BatteryAssignment{BatteryId=battery,VehicleId=vehicle,AssignedAt=DateTime.UtcNow.AddHours(-2-i),EndedAt=DateTime.UtcNow.AddHours(-1),AssignmentSource=AssignmentSource.InitialHandover,RecordedByUserId=actor});await db.SaveChangesAsync();
            }
        });
        using var client=fixture.CreateClient(new(){BaseAddress=new Uri("https://localhost")});var login=await client.PostAsJsonAsync("/api/auth/login",new{email,password="12345678"});
        client.DefaultRequestHeaders.Authorization=new("Bearer",(await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("accessToken").GetString());
        var from=Uri.EscapeDataString(DateTimeOffset.UtcNow.AddHours(-4).ToString("O"));var to=Uri.EscapeDataString(DateTimeOffset.UtcNow.ToString("O"));
        var query=$"recordedByUserId={actor}&customerId={customer}&vehicleId={vehicle}&from={from}&to={to}";
        var first=await client.GetFromJsonAsync<JsonElement>("/api/handovers?"+query+"&pageSize=1");var second=await client.GetFromJsonAsync<JsonElement>("/api/handovers?"+query+"&pageSize=1&page=2");
        Assert.Equal(2,first.GetProperty("data").GetProperty("totalCount").GetInt32());Assert.Equal(2,second.GetProperty("data").GetProperty("totalCount").GetInt32());
        Assert.NotEqual(first.GetProperty("data").GetProperty("items")[0].GetProperty("assignmentId").GetInt64(),second.GetProperty("data").GetProperty("items")[0].GetProperty("assignmentId").GetInt64());
        var filtered=await client.GetFromJsonAsync<JsonElement>("/api/handovers?"+query+$"&batteryId={battery}");Assert.Equal(1,filtered.GetProperty("data").GetProperty("totalCount").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest,(await client.GetAsync($"/api/handovers?from={to}&to={from}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await client.GetAsync("/api/handovers?batteryId=0")).StatusCode);
    }
}
