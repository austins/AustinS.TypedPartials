using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AustinS.TypedPartials.ExampleWebApp.Pages;

/// <summary>Demonstrates typed alerts on the home page.</summary>
public sealed class IndexPage : PageModel
{
    /// <summary>Adds a model error for the validation alert to display.</summary>
    public void OnGet()
    {
        ModelState.AddModelError(string.Empty, "Example validation message");
    }

    /// <summary>Renders an alert from a Razor Pages handler.</summary>
    /// <returns>The alert without the rest of the home page.</returns>
    public IActionResult OnGetAlert()
    {
        return this.Partials.Pages.Shared.Alert("Hello from a page handler");
    }
}
