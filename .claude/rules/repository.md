# A clean repository

- The root holds only what tools or readers look for there: the solution, `README.md`, `LICENSE`, the notices,
  `CLAUDE.md`, and the `.editorconfig`, `.gitignore`, `global.json` and `Directory.Build.props` files. Nothing else is
  added to it.
- Everything else has a folder: code in `src`, tests and their data in `tests`, documents in `docs`, the build's own rules
  in `analyzers` (the lists of banned members and native imports in `analyzers/rules`).
- Logs, dumps, screenshots, notes and other things made by a run are never committed: they go to the scratch folder or
  to `%LOCALAPPDATA%\D2Dotnet`.
