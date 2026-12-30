# Development

Use the .NET 11 SDK to build and test this repository. Web projects that use the package
need the .NET 10 SDK or later and C# 14 or later. The generator targets `netstandard2.0`
and runs inside the web project's compiler.

## Build and test

Run `dotnet test -c Release` from the repository root to build the solution and run both
test suites. To skip the tests, use `dotnet build -c Release`. Both commands run analyzers
and treat warnings as errors by default.

To start the example app, run:

```sh
dotnet run --project src/AustinS.TypedPartials.ExampleWebApp
```

Integration tests compile consumer code against ASP.NET Core and render the app in memory with
[TUnit's `TestWebApplicationFactory`](https://tunit.dev/docs/examples/aspnet/).

## Incremental generation

### Razor edits

The generator compares file paths and Razor directives before it collects views.
Editing markup can move a diagnostic without changing the helpers. Changing a view's
directives makes the generator recompute that view's model scope. A change to
`_ViewImports.cshtml` can affect every view in its directory and subdirectories.

To resolve a model type, the generator creates a C# field called a probe. Views with
the same scope, `@model` and `@inherits` share a probe. The generator binds probes
together when they share a namespace and imports. It can reuse the parsed field if the
probe index, `@model`, `@inherits` and C# parse options stay the same. A scope change
still requires binding because the same type name can resolve to a different type.

Each probe tracks which files supplied `@model` and `@inherits`. If binding fails,
the generator checks the type substituted for `TModel` to decide which directive to
flag. It looks up the directive in the source file because multiple files can share
a virtual path.

### C# edits

`ModelBindingComparer` skips unchanged syntax trees and asks Roslyn to compare
declarations in the trees that changed. An edit inside a method can reuse the model
bindings. Changes to declarations, references or compilation options trigger rebinding.

Roslyn's declaration comparison ignores preprocessor directives, so the generator
checks them separately. It allows regions, `#pragma warning` and a single unchanged
`#nullable` before the first token. Other directives in a changed file, including
`#if` and mid-file `#nullable`, trigger rebinding.

For each version of the file, the generator counts statements in blocks and
`switch` sections that contain directives. If the total exceeds 256, it searches
the remaining text for `#` instead of creating a syntax node for every statement.
It checks each matching token once, even if a comment contains many `#` characters.
The generator rebinds the models if the text is unavailable or the search would
visit more than 256 tokens and trivia items (such as comments and whitespace) in total.

### Helper generation and tests

Roslyn reuses the helpers if the successfully bound views stay in the same order
and keep the same virtual paths, physical paths and resolved model types. Order
matters because it affects how the generator handles name collisions. Model errors
and their locations update independently.

When changing the pipeline, check `ModelScope`, `ProbeField`, `Prepare`, `Bind` and
`Helpers` in the [incremental generation tests](tests/AustinS.TypedPartials.Tests.Unit/TypedPartialsGeneratorTests.IncrementalGeneration.cs).
The tests check which steps Roslyn reused and how much memory the generator
allocated during edits inside large methods.

## Benchmark the generator

Benchmarks are separate from the required test run. Run them only on request.
Start with the affected edit and an ordinary C# method-body edit as a control.
For a full comparison, cover the scenarios below. Look at previous performance
PRs for examples of project sizes, benchmark settings and how to report results.

### Set up the comparison

1. Record the baseline commit. Build that revision and the candidate in Release
   into separate directories. Use BenchmarkDotNet and Roslyn in a temporary
   console project outside the repository. Run each generator in a separate
   process on the same machine with the same runtime, dependencies and inputs.
2. For each incremental case, run `CSharpGeneratorDriver` once before the edit.
   Keep the returned driver and apply one edit. Measure `RunGenerators` starting
   from that same pre-edit state each time. For clean generation, start with a
   driver that has never run. Keep input construction outside the timed operation.
3. Before timing, compare the candidate's incremental output with a fresh run
   and the baseline. Check the generated source and diagnostic IDs, messages and
   locations. Investigate any unexpected difference before interpreting timings.
4. Use `MemoryDiagnoser` and report mean time and allocated bytes per generator
   run. Repeat apparent regressions in reverse order. Record the versions and
   settings with the results. These measurements exclude the rest of the build.

### Scenarios

Vary the number of partials. Test projects where each partial has its own model
and projects where several partials share a model.

* Edit a C# method body without directives. Repeat the edit with `#region`, an
  unchanged `#nullable` header, `#pragma warning` and `#if`, one at a time.
* Change a method signature.
* Change only Razor markup, then test a separate edit to one `@model`.
* Add an unused `@using` to one view. Run once with views that share a model
  interleaved and once with those views grouped together.
* Add an unused `@using` to `_ViewImports.cshtml`.
* Run clean generation.

For directive changes, also test fresh and incrementally updated C# trees.
Try nested blocks and unbraced `switch` sections just below and above the
statement limit, then repeat with much larger methods. Include a late
`#nullable restore` and a long comment list with many `#` characters. Measure
the whole generator: skipping a syntax walk can cost more if it forces every
model to bind again.

## Try the NuGet package

The example app references the generator project and supplies the Razor parser separately.
To test the package itself, pack the generator and install it in a separate web project:

```sh
dotnet pack src/AustinS.TypedPartials -c Release -p:Version=1.0.0-local
```

Check that the package contains `AustinS.TypedPartials.dll` and
`Microsoft.AspNetCore.Razor.Language.dll` under `analyzers/dotnet/cs`. Add the absolute
path to `src/AustinS.TypedPartials/bin/Release` as a local NuGet source in the web project.
Reference `AustinS.TypedPartials` version `1.0.0-local` and follow the
[README installation steps](README.md#installation) for imports. Use a different version
for each rebuild so NuGet doesn't reuse a cached package.

When upgrading Roslyn, run `dotnet --version` in the web project to confirm it uses the
oldest supported SDK. Build the project and use a generated helper to render a partial.
A generator built against a newer Roslyn version can fail to load with `CS9057` even
when both test suites pass on the development SDK.

## Publish to NuGet

Publishing a GitHub release starts the deploy workflow. The workflow strips an optional
leading `v` and validates the tag before running tests. Both `v0.1.0-preview` and
`0.1.0-preview` publish NuGet version `0.1.0-preview`. NuGet uses the version suffix
to identify prereleases. The GitHub prerelease checkbox has no effect on NuGet.

## Coding agent skill

The `npx` command in the README downloads the skill from GitHub. To try local edits, copy
[`skills/typed-partials`](skills/typed-partials/) into the web project's `.github/skills/`
directory. Ask Copilot to render a partial by filename without mentioning TypedPartials.
Check that it chooses the generated helper. Then try migrating a string-based call.
Build the project and check that the typed call renders the same view with the same model.
