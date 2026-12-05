using Dashboard.Infrastructure.Persistence.V2;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Dashboard.E2E.Tests;

/// <summary>S1.8's manual read-through, made permanent: the real dashboard in a real browser,
/// with a Strata instance, proving the recipe editor and Overview page never show a flag or a
/// number Strata never reported -- every absence has a reason attached instead.</summary>
[Collection("E2E")]
public class StrataRecipeEditorE2ETests
{
    private readonly DashboardAppFixture _fixture;
    public StrataRecipeEditorE2ETests(DashboardAppFixture fixture) => _fixture = fixture;

    private async Task SeedStrataInstanceAndModelAsync()
    {
        using var db = _fixture.NewDbContext();
        await db.DeploymentsV2.ExecuteDeleteAsync();
        await db.RecipesV2.ExecuteDeleteAsync();
        await db.ModelsV2.ExecuteDeleteAsync();
        await db.InstancesV2.ExecuteDeleteAsync();
        await db.ServersV2.ExecuteDeleteAsync();

        var server = new Server { Label = "srv-strata", ModelsDir = "/models", GpuMemGb = 32 };
        db.ServersV2.Add(server);
        await db.SaveChangesAsync();
        db.InstancesV2.Add(new Instance
        {
            ServerId = server.Id, Label = "strata-primary", ProxySlug = "slug-strata", Engine = "strata",
        });
        db.ModelsV2.Add(new Model
        {
            ServerId = server.Id, Name = "strata-model", SourceType = "local", Path = "/models/strata-model",
        });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task RecipeEditor_ForAStrataInstance_ShowsNoArgvToken_AndARegardingCallout()
    {
        await SeedStrataInstanceAndModelAsync();
        var page = await _fixture.NewLoggedInPageAsync();
        await page.GotoAsync(_fixture.BaseUrl + "/models-recipes", new PageGotoOptions { WaitUntil = WaitUntilState.NetworkIdle });

        await page.ClickAsync("tr:has-text('strata-model') button:has-text('New recipe')");
        var dialog = page.Locator("dialog[open]");
        await dialog.Locator("text=New recipe").WaitForAsync();

        var markup = await dialog.InnerHTMLAsync();
        foreach (var flag in new[] { "--max-model-len", "--served-model-name", "--alias", "--ctx-size" })
            Assert.DoesNotContain(flag, markup);

        await dialog.Locator("text=Strata's dials aren't edited here yet").WaitForAsync();
        Assert.Empty(await dialog.Locator("#rc-max-len").AllAsync());
    }

    [Fact]
    public async Task Overview_ForAStrataInstance_ShowsAReasonBearingCallout_NotABlankOrAZero()
    {
        // S5.1 (replacing the earlier static placeholder): this seeded instance has
        // neither Host nor AdminUrl set, so StrataExpertMap's real probe can't reach it --
        // the real reason, not the old "not probed yet" text this test used to wait for.
        await SeedStrataInstanceAndModelAsync();
        var page = await _fixture.NewLoggedInPageAsync();
        await page.GotoAsync(_fixture.BaseUrl + "/", new PageGotoOptions { WaitUntil = WaitUntilState.NetworkIdle });

        await page.Locator("text=This instance has no host configured yet.").WaitForAsync();
        var markup = await page.ContentAsync();
        Assert.DoesNotContain("Neuron map", markup);
    }
}
