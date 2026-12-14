# 11. Docs site and README

- **DocFX 2.82** with `docs/docfx.json` (the .NET 10 SDK pinned in `global.json` is what 2.82 needs), installed as
  a local tool. The metadata step covers `D2Dotnet`, `D2Dotnet.Automation`, `D2Dotnet.Extensions.DependencyInjection`
  and `D2Dotnet.Automation.Windows`, with `EnableWindowsTargeting=true` on the Linux runner. `docs/_site` and
  `docs/api` are gitignored. CI runs `docfx --warningsAsErrors`, so a broken `cref` fails the build.
- **Articles, by Diátaxis**: *Getting started* (a bot for any class in 15 lines); *How-to* (inject an attack
  strategy, add a class profile, write a quest with `QuestSteps`, add a town task, add a boss tactic, use
  `GameAgent` from a script); *Explanation* (layers, safe points and interrupts, scopes and state, plus the existing
  `design.md`, `maps.md`, `memory.md`, and one article per encounter: Duriel, Mephisto's moat, the seals, the
  Ancients, the Baal waves); *Reference* (the generated API).
- Every role interface carries `<summary>`, `<remarks>` naming its defaults, and an `<example>` with `<code>`. The example
  is `<code source="..." region="...">`: a region, named as the interface, of `docs/samples/Roles`.
- **No sample is written twice, and all are compiled**: `docs/samples` is a project of the solution, whose regions the
  articles include (`HowTo`) and the API reference shows (`Roles`). `maps.md`, `memory.md` and `design.md` are read on GitHub
  too, so they hold their code, and `Library.cs` compiles the same. `DocsTests` checks all of it.
- `.github/workflows/docs.yml`: build (every push and pull request) and deploy (`main` only) jobs, `actions/setup-dotnet` with `global-json-file: global.json`,
  `actions/upload-pages-artifact` and `actions/deploy-pages`, with Pages set to "GitHub Actions".
- **README**, show first: a whole bot (Getting started's, a sample that is compiled), then the mermaid diagram of section 10
  (the same source renders on GitHub and in DocFX's modern template), then five highlight bullets, the main types with one
  line each, two more samples, what the SampleBot does, and the link to the site. The NuGet packages have a README of their
  own (`src/PACKAGE.md`), with no mermaid and only absolute links.
