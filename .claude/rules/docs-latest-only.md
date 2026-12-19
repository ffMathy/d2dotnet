# The docs site tells the latest version only

The user, 19 December 2026: "In the GitHub pages site, never include delta changes such as the document for moving to
2.0. Always just keep the latest version, and the docs reflecting the latest, not the transitions and decisions between
them, which is not interesting to a consumer."

- The site (`docs/`, the README, `src/PACKAGE.md`, `src/SampleBot/README.md`) describes the library as it is now, as if it
  had always been so. No migration guide, no "moving to N.0", no changelog, no "what's new", no list of what was removed
  or renamed, no "used to", "no longer", "was replaced by" or "since version N".
- When the code changes, the pages are rewritten to the new shape (`docs-current.md`); the old shape is not kept beside
  it or explained.
- Why one version became the next, and what was weighed and turned down, belongs in the commit messages and in
  `.claude/rules` (`rejected-designs.md`), never on the site.
