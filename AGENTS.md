# AGENTS.md

* After code changes, run `dotnet test -c Release` from the repository root. Both suites
  must pass on .NET 11. Use `--treenode-filter` for focused TUnit runs.
* Run benchmarks only when the user explicitly requests them. Follow
  [Benchmark the generator](DEVELOPMENT.md#benchmark-the-generator) and report
  output differences, time and allocations against the baseline.
* Write internal sealed test classes with public test methods and TUnit assertions.
  Mark Arrange, Act and Assert sections and pass the test's `CancellationToken` to
  cancellable operations.
* Keep generator dependencies private and the package free of runtime dependencies.
  For Roslyn upgrades, [test the package with the oldest supported SDK](DEVELOPMENT.md#try-the-nuget-package).
* During development, track new and removed diagnostics and changes to category, default
  severity or enabled-by-default status in
  [AnalyzerReleases.Unshipped.md](src/AustinS.TypedPartials/AnalyzerReleases.Unshipped.md)
  using [Roslyn's release tracking format](https://github.com/dotnet/roslyn/blob/main/src/RoslynAnalyzers/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md).
* After each NuGet release, append `## Release <package version>` to
  [AnalyzerReleases.Shipped.md](src/AustinS.TypedPartials/AnalyzerReleases.Shipped.md)
  and move all unshipped entries under it. Leave earlier releases unchanged and the
  unshipped file completely empty.
* When generated APIs, discovery rules, setup or diagnostics change, update the [README](README.md),
  [typed-partials skill](skills/typed-partials/SKILL.md) and affected [examples](src/AustinS.TypedPartials.ExampleWebApp/).
* Follow [DEVELOPMENT.md](DEVELOPMENT.md) for builds, packaging, incremental generation and
  skill testing. Update it when those steps, benchmarks or SDK requirements change.
