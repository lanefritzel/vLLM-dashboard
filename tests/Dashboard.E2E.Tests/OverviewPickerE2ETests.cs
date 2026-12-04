using Dashboard.Infrastructure.Persistence.V2;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Dashboard.E2E.Tests;

/// <summary>Regression for the bug where Overview silently always showed the first
/// server's first instance with no way to switch -- a second server's instance (e.g.
/// a newly hosted Strata one) was simply unreachable from this page, including its
/// "Pick a recipe" button, which only ever opened the swap ceremony scoped to
/// whichever instance Overview had silently picked. Now a picker appears once
/// there's more than one server/instance, same pattern as the Models &amp; Recipes
/// and Playground pages.</summary>
[Collection("E2E")]
public class OverviewPickerE2ETests
{
    private readonly DashboardAppFixture _fixture;

    public OverviewPickerE2ETests(DashboardAppFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task TwoServers_ShowsAPicker_AndSwitchingScopesTheCeremonyToTheOtherServer()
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

        db.ModelsV2.Add(new Model { ServerId = serverA.Id, Name = "a-model", Path = "/models/a-model", SourceType = "local" });
        db.ModelsV2.Add(new Model { ServerId = serverB.Id, Name = "b-model", Path = "/other-models/b-model", SourceType = "local" });
        await db.SaveChangesAsync();

        var page = await _fixture.NewLoggedInPageAsync();
        await page.GotoAsync(_fixture.BaseUrl + "/", new PageGotoOptions { WaitUntil = WaitUntilState.NetworkIdle });

        await page.Locator("text=No active model — instance is idle.").WaitForAsync();

        await page.ClickAsync("button:has-text('Pick a recipe')");
        var modelSelect = page.Locator(".modal-dialog-custom select").First;
        await modelSelect.Locator("option:has-text('a-model')")
            .WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Attached });
        Assert.Equal(0, await modelSelect.Locator("option:has-text('b-model')").CountAsync());
        await page.ClickAsync("button:has-text('Cancel')");

        await page.Locator("select#ov-server").SelectOptionAsync(new SelectOptionValue { Label = "b-server" });
        await page.Locator("text=No active model — instance is idle.").WaitForAsync();

        await page.ClickAsync("button:has-text('Pick a recipe')");
        await modelSelect.Locator("option:has-text('b-model')")
            .WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Attached });
        Assert.Equal(0, await modelSelect.Locator("option:has-text('a-model')").CountAsync());
    }
}
