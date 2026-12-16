# The README and the docs site move with every change

The repository's `README.md` and the GitHub Pages site (`docs/`, built by `.github/workflows/docs.yml`, its pages listed
in `docs/toc.yml`) always tell what the code does now:

- Every change updates them in the same commit: what she does (`docs/explanation/how-she-plays.md`, the README's "What
  she does"), the bot's flags and settings (`src/SampleBot/README.md`), a role, option or type a reader would use (its
  guide, the diagrams in the README and `docs/architecture/`), and a sample in `docs/samples` where one shows it.
- A change that alters nothing a reader sees says so in its commit ("docs: nothing to change").
- Before calling work finished, read the README and the pages it touched against the code: no claim the code no longer
  holds, no flag, type or behaviour left out. `DocsTests` must pass (every page listed, no dead link).
- The pages speak as the panel does (`panel.md`): what she does and why, in a player's words.
