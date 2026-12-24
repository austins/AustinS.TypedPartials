---
name: typed-partials
description: >
  Use for ASP.NET Core Razor Pages and MVC partial views (.cshtml): extracting
  markup, rendering a partial, returning PartialViewResult, or migrating <partial>,
  Html.PartialAsync, Partial() or PartialView() calls. Also use for installing
  AustinS.TypedPartials, choosing model arguments for Html.Partials or this.Partials,
  configuring typedpartials.include, missing helpers and ATP001 through ATP005.
---

# Typed partials

Check the web project's package and analyzer references for AustinS.TypedPartials.
If it's absent, follow the project's partial view conventions unless the user asks to
[install it](#install-typedpartials).

When the project uses TypedPartials, prefer generated helpers for partials with a fixed
path. Before replacing a framework call, check [when to keep it](#migrate-a-partial).
The generator supplies the `Partials` extension properties and methods. Change the Razor
file or project settings rather than editing generated code.

## Choose the call

Find the target `.cshtml` file and read its directives and applicable `_ViewImports.cshtml` files.
Use the app-relative path (the Razor SDK's `TargetPath` for linked files). Keep every
folder, including `Areas` and the area name. Drop one leading `_` and the `.cshtml`
extension. Append `Async` only for `Html.Partials`.
Replace invalid identifier characters with `_`. Escape reserved C# keywords with `@` after
adding any method suffix. For example, `_class.cshtml` becomes `@class` on page models and
controllers, but `classAsync` in Razor.

For `Pages/Shared/_Alert.cshtml` with `@model string`, render in Razor with:

```razor
@await Html.Partials.Pages.Shared.AlertAsync("Saved")
```

In Razor Pages handlers and MVC actions, return the result synchronously. Prefer
`IActionResult` when writing a handler. Keep a `PartialViewResult` signature if the
method already uses it.

```csharp
public IActionResult OnGetAlert()
{
    return this.Partials.Pages.Shared.Alert("Saved");
}
```

### Choose the model argument

* Pass one argument matching `@model` or the effective `RazorPage<T>` model from `@inherits`.
  Pass a tuple as one argument, as in `AlertAsync(("Saved", false))`. For a nullable model
  with no value, pass `null` explicitly.
* Omit the argument for untyped partials. In Razor, this passes the caller's model.
  This includes partials that inherit from `RazorPage` without a `RazorPage<T>` in the chain.
* For `@inherits CustomPage<TModel>`, Razor substitutes the view's model only for an exact
  `<TModel>` suffix. Without `@model`, an implicit `dynamic` takes no argument. An explicit
  `RazorPage<dynamic>` requires one. In nested or multi-argument types, resolve `TModel`
  as a literal type name.

## Migrate a partial

Resolve the file selected by `<partial>`, `Html.PartialAsync`, `Partial` or `PartialView` at each call
site. Generated calls use a fixed app-relative path. For example, if `_Alert` resolves to
`Pages/Shared/_Alert.cshtml`, replace `<partial name="_Alert" model="Model.Message" />`
with `@await Html.Partials.Pages.Shared.AlertAsync(Model.Message)`.

Keep the framework call when behavior depends on runtime view lookup, custom `ViewData`,
`for` field prefixes, an explicit model on an untyped partial or `RenderPartialAsync` streaming.
Keep `Component.InvokeAsync` when the component's logic must run. A typed call to its template
only renders the view.

## Install TypedPartials

For a requested installation, check for the .NET 10 SDK or later, C# 14 or later and the
Razor SDK's default source generator. Run `dotnet package add AustinS.TypedPartials` in the
web project and set `PrivateAssets="all"` on the reference. No runtime registration is needed.

### Import the namespace

Add `@using AustinS.TypedPartials` to the applicable `_ViewImports.cshtml` and
`using AustinS.TypedPartials;` to page models and controllers that use `this.Partials`.
A project-wide `<Using Include="AustinS.TypedPartials" />` in an `<ItemGroup>` covers both.

## Find a missing helper

If `Partials` itself is missing, check the project reference and [namespace imports](#import-the-namespace).
For a missing folder or method, check the virtual path and filename. By default only
`.cshtml` files starting with `_` get helpers, even in `Shared`. A code-behind file doesn't
affect discovery.

Even an explicit opt-in skips files with `@page`, `_ViewStart.cshtml`, `_ViewImports.cshtml`
and layouts that call `RenderBody()` or `IgnoreBody()` directly or through `this` or `base`.

Use the narrowest matching rule in `.editorconfig`. Paths are relative to that file.
For example, include views in `Pages/Books` except `_Internal.cshtml`:

```ini
[Pages/Books/*.cshtml]
typedpartials.include = true

[Pages/Books/_Internal.cshtml]
typedpartials.include = false
```

Use `[*.cshtml]` with `true` only when all eligible views should get helpers, including MVC
action views. Put exceptions after the general rule. `unset` restores the filename convention.
Excluded `_ViewImports.cshtml` files still supply imports.

## Resolve build diagnostics

* `ATP001`: Check the reported `@model` or `@inherits` against Razor imports. Try a fully qualified type.
  A static class can contain a model type but can't itself be a model, array element or generic argument.
  Types emitted by other generators in the same compilation aren't visible.
* `ATP002`: Compare the conflicting paths. `Alert.cshtml` and `_Alert.cshtml` produce the same
  name, and invalid identifier characters become `_`. Rename or exclude one conflicting view.
  Rename paths that differ only by case because MVC treats them as the same view.
  Check for a sibling folder named `get_Orders` or a parameterless method named `get_Orders()`
  that conflicts with the getter for `Orders`.
  If the virtual paths match, check the two physical files for duplicate project links.
* `ATP003`: Check the effective C# language version. Extension properties require C# 14 or later.
* `ATP004`: Set `typedpartials.include` to `true`, `false` or `unset`. Each distinct invalid
  value produces one warning and falls back to the filename convention.
* `ATP005`: Check the skipped file's project link so the Razor SDK supplies a valid `TargetPath`.
  Preserve literal `..` segments in Razor's virtual path. Only the project-relative disk path
  fallback rejects `..`.

## Verify the change

Build every target framework of the consuming web project. For each migrated call, check
that it renders the same view with the same model and form field names.
