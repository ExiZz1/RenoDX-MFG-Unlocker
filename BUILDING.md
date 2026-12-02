# Build and nonvisual checks

These instructions are for maintainers and others whose authorization covers building the application. See [LICENSE](LICENSE).

Use Windows x64, .NET SDK 8.0.426 (or a patch allowed by `global.json`) and PowerShell 7.4+. Restore may need access to the Windows Desktop and runtime packs. The application declares no external NuGet package references.

```powershell
dotnet restore .\RenoDXMfgUnlocker\RenoDXMfgUnlocker.csproj -r win-x64
dotnet publish .\RenoDXMfgUnlocker\RenoDXMfgUnlocker.csproj -c Release -r win-x64 --self-contained true --no-restore -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -p:DebugSymbols=false -p:OwnerDevelopmentBuild=true -o .\artifacts\local-build
pwsh -File .\tools\Test-NonVisual.ps1
```

The `OwnerDevelopmentBuild=true` property selects the distribution configuration used for the official EXE. It removes the isolated signed-rules test implementation and test assembly access. The regular test build uses separate output and can exercise the test implementation with ephemeral keys. No private release key or test grant is included. The embedded production public key and signed Settings Catalog R2 are public build inputs.

The test command uses [the named nonvisual selection](tools/NonVisualChecks.json). Some integration checks require genuine vendor inputs or privileges supplied by the maintainers. Skips and missing evidence are reported separately from passes. Keep the supplied source fixtures, including `.inl` members. For the windowless update integration tests, use the test harness with mock transport and isolated temporary application copies.

The publisher signs official archives independently after building. End users and authorized builders do not need signing credentials.
