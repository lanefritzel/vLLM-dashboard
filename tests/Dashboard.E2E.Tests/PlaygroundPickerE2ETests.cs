using Dashboard.Infrastructure.Persistence.V2;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Dashboard.E2E.Tests;

/// <summary>Regression for the bug where Playground silently always targeted
/// <c>ListAsync()</c>'s first server's first instance, with no way to switch --
/// a second server's instance was simply unreachable from this page (confirmed
/// live: with a vLLM server and a Strata server both registered, Playground kept
/// sending every request to the vLLM instance even once that engine was stopped,
/// producing a "Connection refused"/502 with no way to pick the Strata one
/// instead). Now a picker appears once there's more than one server/instance,
/// same pattern as the Models &amp; Recipes page's own picker.</summary>
[Collection("E2E")]
public class PlaygroundPickerE2ETests
{
    private readonly DashboardAppFixture _fixture;

    public PlaygroundPickerE2ETests(DashboardAppFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task TwoServers_ShowsAPicker_AndSwitchingTargetsTheOtherServersInstance()
    {
        using var db = _fixture.NewDbContext();
        await db.DeploymentsV2.ExecuteDeleteAsync();
        await db.RecipesV2.ExecuteDeleteAsync();
        await db.ModelsV2.ExecuteDeleteAsync();
        await db.InstancesV2.ExecuteDeleteAsync();
        await db.ServersV2.ExecuteDeleteAsync();

        var serverA = new Server { Label = "a-server", ModelsDir = "/models" };
        var serverB = new Server { Label = "b-server", ModelsDir = "/other-models" };
        db.ServersV2.AddRange(serverA, serverB);
        await db.SaveChangesAsync();

        db.InstancesV2.Add(new Instance { ServerId = serverA.Id, Label = "a-primary", ProxySlug = $"slug-{Guid.NewGuid():N}" });
        db.InstancesV2.Add(new Instance { ServerId = serverB.Id, Label = "b-primary", ProxySlug = $"slug-{Guid.NewGuid():N}" });
        await db.SaveChangesAsync();

        var page = await _fixture.NewLoggedInPageAsync();
        await page.GotoAsync(_fixture.BaseUrl + "/playground", new PageGotoOptions { WaitUntil = WaitUntilState.NetworkIdle });

        await page.Locator("h1:has-text('a-primary')").WaitForAsync();

        await page.Locator("select#pg-server").SelectOptionAsync(new SelectOptionValue { Label = "b-server" });

        await page.Locator("h1:has-text('b-primary')").WaitForAsync();
    }
}
