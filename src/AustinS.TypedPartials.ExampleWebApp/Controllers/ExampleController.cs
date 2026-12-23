using Microsoft.AspNetCore.Mvc;

namespace AustinS.TypedPartials.ExampleWebApp.Controllers;

/// <summary>Demonstrates returning a typed partial from an MVC action.</summary>
[Route("example")]
public sealed class ExampleController : Controller
{
    /// <summary>Renders the notice from the Admin area.</summary>
    /// <returns>The notice without a surrounding page.</returns>
    [HttpGet]
    public IActionResult Example()
    {
        return this.Partials.Areas.Admin.Views.Shared.Notice("Hello from MVC");
    }
}
