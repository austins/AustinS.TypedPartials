# AGENTS.md

* After code changes, run `dotnet test -c Release` from the repository root. Both suites
  must pass on .NET 11. Use `--treenode-filter` for focused TUnit runs.
* Write internal sealed test classes with public test methods and TUnit assertions.
  Mark Arrange, Act and Assert sections and pass the test's `CancellationToken` to
  cancellable operations.
* Keep generator dependencies private and the package free of runtime dependencies.
  For Roslyn upgrades, [test the package with the oldest supported SDK](DEVELOPMENT.md#try-the-nuget-package).
* When adding a diagnostic, record its ID, category and severity in
  [AnalyzerReleases.Unshipped.md](src/AustinS.TypedPartials/AnalyzerReleases.Unshipped.md).
* When generated APIs, discovery rules, setup or diagnostics change, update the [README](README.md),
  [typed-partials skill](skills/typed-partials/SKILL.md) and affected [examples](src/AustinS.TypedPartials.ExampleWebApp/).
* Follow [DEVELOPMENT.md](DEVELOPMENT.md) for builds, packaging, incremental generation and
  skill testing. Update it when those steps or SDK requirements change.
