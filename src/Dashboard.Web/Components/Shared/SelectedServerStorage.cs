using Microsoft.JSInterop;

namespace Dashboard.Web.Components.Shared;

/// <summary>One shared localStorage slot for "which server is selected", read/written the same
/// way by every page that has its own server dropdown (Overview, Models &amp; Recipes, Logs,
/// Playground) -- a single app-wide preference, not a separate memory per page, so switching
/// server on one page is reflected everywhere else too, and a dashboard restart (a fresh Blazor
/// circuit, which always re-runs each page's own OnInitializedAsync default-to-first-server
/// logic) can't silently leave one page pointed at a different server than the others. Plain
/// localStorage, not a DB/cookie round trip, since it's a per-browser UI convenience: every page
/// using this runs @rendermode InteractiveServer (a live circuit), not static SSR with enhanced
/// nav swapping in a fresh render, so this doesn't hit the Blazor-starter-template's "localStorage
/// alone isn't enough for a per-user preference" gotcha (that's about that swap).</summary>
public static class SelectedServerStorage
{
    private const string Key = "vllm-dashboard:selected-server-id";

    public static async Task<int?> TryReadAsync(IJSRuntime js)
    {
        try
        {
            var stored = await js.InvokeAsync<string?>("localStorage.getItem", Key);
            return int.TryParse(stored, out var id) ? id : null;
        }
        catch
        {
            // JS/localStorage unavailable -- caller keeps whatever it already defaulted to.
            return null;
        }
    }

    public static async Task SaveAsync(IJSRuntime js, int id)
    {
        try
        {
            await js.InvokeVoidAsync("localStorage.setItem", Key, id.ToString());
        }
        catch
        {
            // Best-effort only -- losing the remembered selection isn't worth surfacing an error.
        }
    }
}
