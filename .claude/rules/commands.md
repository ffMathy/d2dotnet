# Commands

- The .NET 10 SDK is at `~/.dotnet`: `export DOTNET_ROOT=~/.dotnet && ~/.dotnet/dotnet ...`.
- Wrap every command in `timeout`. The full test suite takes about 23 minutes (the `D2Dotnet.Tests.Maps` oracles are
  slow); filter tests to what changed, for example `--filter "FullyQualifiedName!~D2Dotnet.Tests.Maps"`.
- While the bot runs, its `bin` folder is locked: build to another folder with `-o` to check that it compiles.
- The game's tables (skills, monstats, levels, missiles, items...) are inside the game's CASC storage, not loose files:
  never look for them with `find /` (it walks every file on every drive, for minutes). Read them in about 2 seconds with
  the tools' data commands: `DOTNET_ROOT=$(cygpath -w ~/.dotnet) src/D2Dotnet.Tools/bin/Debug/net10.0-windows/D2Dotnet.Tools.exe
  data rows "skills:skill,delay,localdelay"` (`data columns <table>` lists a table's columns).
