# Commands

- The .NET 10 SDK is at `~/.dotnet`: `export DOTNET_ROOT=~/.dotnet && ~/.dotnet/dotnet ...`.
- Wrap every command in `timeout`. The full test suite takes about 23 minutes (the `D2Dotnet.Tests.Maps` oracles are
  slow); filter tests to what changed, for example `--filter "FullyQualifiedName!~D2Dotnet.Tests.Maps"`.
- While the bot runs, its `bin` folder is locked: build to another folder with `-o` to check that it compiles.
