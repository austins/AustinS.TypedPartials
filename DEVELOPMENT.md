# Development

Use the .NET 11 SDK for this repository. The generator targets `netstandard2.0` and runs
inside the consumer's compiler. Web projects that use the package need the .NET 10 SDK
or later and C# 14 or later.

## Build and test

From the repository root, run `dotnet test -c Release` to build the solution and run both
test suites. The build runs analyzers and treats warnings as errors by default.
Use `dotnet build -c Release` to build without running tests.

To start the example app, run:

```sh
dotnet run --project src/AustinS.TypedPartials.ExampleWebApp
```

Integration tests compile consumer code against ASP.NET Core and render the app in memory with
[TUnit's `TestWebApplicationFactory`](https://tunit.dev/docs/examples/aspnet/).

## Incremental generation

The generator compares paths and Razor directives before collecting views. A markup-only
edit can move a diagnostic without changing the generated helpers. Editing a view's
directives recomputes its model scope. Editing an import can affect every view beneath it.

The generator groups identical model declarations and binds distinct types together
when they share a namespace and imports. Each probe tracks where `@model` and `@inherits`
came from. If binding fails, the generator checks the substituted `TModel` argument to
decide which directive to flag. It looks up the directive's position in the source file
because multiple files can share a virtual path.

For C# edits, `ModelBindingComparer` skips unchanged syntax trees and asks Roslyn to
compare declarations in changed trees. Method-body edits can reuse the bindings.
Changed files containing preprocessor directives are rebound because the comparison
ignores directives such as `#nullable`. Changes to declarations, references or compilation
options also trigger binding. Roslyn reuses the helpers if the bindings haven't changed.

When changing the pipeline, check the `ModelScope`, `Prepare`, `Bind` and `Helpers` steps in
[TypedPartialsGeneratorTests.IncrementalGeneration.cs](tests/AustinS.TypedPartials.Tests.Unit/TypedPartialsGeneratorTests.IncrementalGeneration.cs).
The tests check which steps Roslyn reused rather than how long the build took.

## Try the NuGet package

The example app references the generator project and supplies the Razor parser separately.
To test what consumers receive, pack the generator and use the package in a separate web
project:

```sh
dotnet pack src/AustinS.TypedPartials -c Release -p:Version=1.0.0-local
```

Check that the package contains `AustinS.TypedPartials.dll` and
`Microsoft.AspNetCore.Razor.Language.dll` under `analyzers/dotnet/cs`. Add the absolute
path to `src/AustinS.TypedPartials/bin/Release` as a local NuGet source in the web project.
Reference `AustinS.TypedPartials` version `1.0.0-local` and follow the
[README installation steps](README.md#installation) for imports. Use a different version
for each rebuild so NuGet doesn't reuse a cached package.

For Roslyn upgrades, run `dotnet --version` in the web project to confirm it uses the
oldest supported SDK. Build and render a partial using one of the generated helpers.
A generator built against a newer Roslyn version can fail to load with `CS9057` even
when both test suites pass on the development SDK.

## Publish to NuGet

Publishing a GitHub release starts the deploy workflow. It strips an optional leading `v`
and validates the tag before running tests. Both `v0.1.0-preview` and `0.1.0-preview`
publish NuGet version `0.1.0-preview`. The suffix, not the GitHub prerelease checkbox,
determines whether NuGet treats the package as a prerelease.

## Coding agent skill

The `npx` command in the README downloads the skill from GitHub. To try local edits, copy
[`skills/typed-partials`](skills/typed-partials/) into the web project's `.github/skills/`
directory. Ask Copilot to render a partial by filename without mentioning TypedPartials.
Check that it chooses the generated helper. Then try migrating a string-based call.
Build the project and check that the typed call renders the same view with the same model.
