# The README and the docs site move with every change

The repository's `README.md` and the GitHub Pages site (`docs/`, built by `.github/workflows/docs.yml`, its pages listed
in `docs/toc.yml`) always tell what the code does now:

- Every change updates them in the same commit: what the character does (`docs/explanation/how-the-character-plays.md`, the README's "What
  the character does"), the bot's flags and settings (`src/SampleBot/README.md`), a role, option or type a reader would use (its
  guide, the diagram in the README and `docs/explanation/layers.md`), and a sample in `docs/samples` where one shows it.
- A change that alters nothing a reader sees says so in its commit ("docs: nothing to change").
- Before calling work finished, read the README and the pages it touched against the code: no claim the code no longer
  holds, no flag, type or behaviour left out. `DocsTests` must pass (every page listed, no dead link).
- The pages speak as the panel does (`panel.md`): what the character does and why, in a player's words.

## How the site is built

- DocFX (`docs/docfx.json`) over `D2Dotnet`, `D2Dotnet.Automation`, `D2Dotnet.Extensions.DependencyInjection` and
  `D2Dotnet.Automation.Windows`; CI runs it with warnings as errors, so a broken `cref` fails. `docs/_site` and `docs/api`
  are not committed.
- Articles by Diátaxis: getting started, how-to, explanation (layers, safe points and interrupts, scopes and state, maps,
  memory, design, one article per hard encounter), and the generated reference.
- No sample is written twice and every one is compiled: `docs/samples` is a project of the solution; articles include its
  regions (`HowTo`), the API reference shows them (`Roles`), and `DocsTests` checks that every page's code is in it.
- The README shows first a whole bot (a compiled sample), then the one diagram of the system (the same in
  `docs/explanation/layers.md`, of types that exist), then the highlights and the link to the site. The packages' README
  (`src/PACKAGE.md`) has no mermaid and only absolute links.
