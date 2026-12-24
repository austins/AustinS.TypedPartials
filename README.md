# AustinS.TypedPartials

TypedPartials generates C# methods for ASP.NET Core Razor Pages and MVC partial views.
Pick a partial in IntelliSense instead of typing its path. The compiler checks the method
name and the model you pass.

## Render a partial

Suppose `Pages/Shared/_Alert.cshtml` takes a string:

```razor
@model string

<p>@Model</p>
```

In a Razor page or view, use `@await` to render it:

```razor
@await Html.Partials.Pages.Shared.AlertAsync("Saved")
```

To return the partial from a Razor Pages handler or MVC action, use `this.Partials`.
The helper returns a `PartialViewResult`. You can declare that return type directly or
use `IActionResult`, as this handler does:

```csharp
public IActionResult OnGetAlert()
{
    return this.Partials.Pages.Shared.Alert("Saved");
}
```

## Installation

TypedPartials requires the .NET 10 SDK or later, C# 14 or later and the Razor SDK's default
source generator. Run this command in your web project:

```sh
dotnet package add AustinS.TypedPartials
```

Set `PrivateAssets="all"` on the package reference. Import the namespace where you use it:

* For Razor pages and views, add `@using AustinS.TypedPartials` to `_ViewImports.cshtml`.
* For page models and controllers, add `using AustinS.TypedPartials;` to the C# file.

To import the namespace everywhere instead, add this to your `.csproj`:

```xml
<ItemGroup>
    <Using Include="AustinS.TypedPartials" />
</ItemGroup>
```

There's nothing to register at runtime.

## Partial discovery

By default, TypedPartials generates helpers for `.cshtml` files whose names start with
`_`, in any folder. A `.cshtml.cs` file doesn't affect discovery.

Each folder becomes a property. The method name drops one leading `_` and the `.cshtml`
extension. Razor helpers add `Async`. For example, `Areas/Admin/Views/Shared/_Notice.cshtml`
becomes `Html.Partials.Areas.Admin.Views.Shared.NoticeAsync(...)`.

Invalid identifier characters become `_`. The generator escapes C# keywords with `@`,
so `_class.cshtml` becomes `@class` in handlers and actions and `classAsync` in Razor.

Linked files use the Razor SDK's `TargetPath`. Without a valid `TargetPath`, TypedPartials
uses the project-relative path for local files and reports `ATP005` if it can't resolve the path.

### Include or exclude views

Set `typedpartials.include` in your web project's `.editorconfig`. This example includes
views in `Pages/Books` even without a leading `_`, except for `_Internal.cshtml`:

```ini
[Pages/Books/*.cshtml]
typedpartials.include = true

[Pages/Books/_Internal.cshtml]
typedpartials.include = false
```

Paths are relative to the `.editorconfig` file. Put exceptions after broader rules.
Use `unset` to restore the filename convention.

Even with `true`, the generator skips files with `@page`, `_ViewStart.cshtml`,
`_ViewImports.cshtml` and layouts that call `RenderBody()` or `IgnoreBody()` directly
or through `this` or `base`. Imports still apply to partials in the same folder and its subfolders.

## Model arguments

Pass one argument matching the partial's `@model` type. A nullable model still requires an
argument, so pass `null` explicitly when there's no value. For an untyped partial, omit the
argument. In Razor, a parameterless call inherits the caller's model.

A tuple counts as one argument. For example, if `_Alert.cshtml` declares
`@model (string Message, bool Important)`, pass the tuple like this:

```razor
@await Html.Partials.Pages.Shared.AlertAsync(("Saved", false))
```

Normal C# conversions apply. Use a specific type instead of `object` or `dynamic` for
compile-time checks. The [.NET 11 example app](https://github.com/austins/AustinS.TypedPartials/tree/main/src/AustinS.TypedPartials.ExampleWebApp)
also shows generic records, nested collections and a C# 15 union.

### Inherited models

With `@inherits`, the helper uses the model type from `RazorPage<T>` in the inheritance
chain. If the chain reaches non-generic `RazorPage` without passing through `RazorPage<T>`,
the helper takes no argument. Both `@model` and `@inherits` can come from `_ViewImports.cshtml`.

Razor substitutes the view's model for the exact suffix `<TModel>`, as in
`@inherits CustomPage<TModel>`. An implicit `dynamic` model needs no argument.
An explicit `RazorPage<dynamic>` still requires one.

## Rendering behavior

Helpers use the full app-relative path, so the caller's folder doesn't affect which file
renders. In Razor, `Html.Partials` methods return `Task<IHtmlContent>`. The partial shares
`ModelState` with its caller but gets a copy of `ViewData`. Changes reach nested partials
without affecting the caller.

Use [ASP.NET Core's partial view APIs](https://learn.microsoft.com/aspnet/core/mvc/views/partial)
for runtime lookup by name, custom `ViewData`, an explicit model on an untyped partial
or streaming with `RenderPartialAsync`. To run a view component's logic, use
`Component.InvokeAsync` rather than rendering its template directly.

## Diagnostics

| Code | What to check |
| --- | --- |
| `ATP001` | Check imports or fully qualify the type in `@model` or `@inherits`. Static classes can't be models, array elements or generic arguments. Types emitted by other generators in the same compilation aren't visible. |
| `ATP002` | Rename or exclude views that generate the same member, such as `Alert.cshtml` and `_Alert.cshtml`. Check duplicate links and paths that differ only by case. MVC ignores case even on Linux. |
| `ATP003` | Use C# 14 or later for extension properties. |
| `ATP004` | Set `typedpartials.include` to `true`, `false` or `unset`. Invalid values fall back to the filename convention. |
| `ATP005` | Check the skipped file's project link so the Razor SDK supplies a valid `TargetPath`. |

## Optional coding agent skill

The `typed-partials` skill helps coding agents replace string-based calls with typed helpers
and troubleshoot generator diagnostics.

[Download SKILL.md](https://raw.githubusercontent.com/austins/AustinS.TypedPartials/main/skills/typed-partials/SKILL.md)
and save it in a `typed-partials` folder in your agent's skills directory.

Alternatively, run this command from your project directory:

```sh
npx skills add austins/AustinS.TypedPartials --skill typed-partials
```
