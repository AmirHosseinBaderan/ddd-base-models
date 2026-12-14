---
name: manage-dependencies
description: Adds, updates, or removes NuGet packages under Central Package Management (versions in Directory.Packages.props, no Version= in csproj files). Use when touching PackageReference/PackageVersion entries, bumping EF Core or xUnit, or bumping the DDD.BaseModels package Version.
---

# Manage Dependencies

Central Package Management is **on**: `DDD.BaseModels/Directory.Packages.props` holds
every `PackageVersion`; `.csproj` files carry bare `PackageReference` elements with no
`Version=`. `DDD.BaseModels/nuget.config` pins restore to nuget.org. Versions live only in
the central file:

- `DDD.BaseModels/Src/DDD.BaseModels/DDD.BaseModels.csproj` — library (package v1.8.0)
- `DDD.BaseModels/Src/Test/Test.csproj` — tests

## 1. Current pinned versions (keep in sync manually)

| Package | Project | Version |
|---|---|---|
| `Microsoft.EntityFrameworkCore` (+ `.Relational`) | library | 8.0.19 |
| `Microsoft.SourceLink.GitHub` | library (build-time) | 8.0.0 |
| `Microsoft.EntityFrameworkCore.Sqlite` | tests | 8.0.19 |
| `Microsoft.NET.Test.Sdk` | tests | 17.12.0 |
| `xunit` / `xunit.runner.visualstudio` | tests | 2.9.2 / 2.8.2 |
| `coverlet.collector` | tests | 6.0.2 |

EF Core rule: bump the `Microsoft.EntityFrameworkCore` and
`Microsoft.EntityFrameworkCore.Sqlite` entries together in
`Directory.Packages.props`, or the test provider and library core can drift apart.

## 2. Add a package

1. Decide the owning project: production code → library `.csproj`; test-only →
   `Test.csproj`. Never add a test package to the library or vice versa.
2. Add a `PackageVersion` entry in `Directory.Packages.props` and a bare
   `PackageReference` (no `Version=`) in the owning `.csproj`:

   ```xml
   <!-- Directory.Packages.props -->
   <PackageVersion Include="Some.Package" Version="1.2.3" />
   <!-- owning .csproj -->
   <PackageReference Include="Some.Package" />
   ```
3. Check what it pulls in transitively. The library ships as a NuGet package
   (`GeneratePackageOnBuild` = `True`), so every direct library dependency becomes
   a consumer dependency — prefer abstractions (`Microsoft.Extensions.*.Abstractions`
   already arrive via EF Core) over implementations.
4. Restore, build, test (commands below). If restore hits NU1900 (unreachable
   private NuGet source from user config), that is environmental — packages already
   in the local cache still restore; report it, don't "fix" it by editing config.

## 3. Update a package

1. Edit the `PackageVersion` entry in `Directory.Packages.props` (and its pair, for EF Core).
2. For EF Core bumps: bump `8.0.19` → new version in **both** central entries in the
   same commit. Watch for provider behavior changes (transactions, conventions)
   and re-run the full suite — `BaseCudTests`, `FluentCudTests`, `QueryTests` are
   the canaries. SQLite in-memory supports real transactions, so tx tests are meaningful.
3. For xUnit/Test.Sdk bumps: keep `xunit.runner.visualstudio` compatible with
   `Microsoft.NET.Test.Sdk`; check `Newtonsoft.Json` usage in
   `Src/Test/Dto/DtoTest.cs` still resolves — it currently arrives **transitively**
   via `Microsoft.NET.Test.Sdk` with no direct reference. A Test.Sdk upgrade that
   drops it will break `DtoTest.cs`; if so, either add a direct `Newtonsoft.Json`
   reference or (preferred) switch the test to `System.Text.Json`.

## 4. Remove a package

Remove the `PackageReference`, grep the project for usages
(`grep -rn "<Namespace>" Src/`), restore/build/test, and confirm no transitive
consumer depended on it (especially in the library, where consumers inherit it).

## 5. Bump the library package version

Any public-API change (new interface member, new public type) → bump `<Version>`
in `Src/DDD.BaseModels/DDD.BaseModels.csproj` (currently `1.10.0`) in the same
change, update the README header/version references, and add a `CHANGELOG.md`
entry. Builds then produce the new `.nupkg` via `GeneratePackageOnBuild`.
Test-only changes and internal refactors don't need a bump.

## 6. Verify

Run from `DDD.BaseModels/`:

```bash
dotnet restore DDD.BaseModels.sln
dotnet build DDD.BaseModels.sln
dotnet test DDD.BaseModels.sln
```

## Checklist

- [ ] `PackageVersion` edited centrally; owning `.csproj` has a bare `PackageReference` (no `Version=`)
- [ ] EF Core pair bumped together (library + Sqlite) when applicable
- [ ] Transitive surface checked; nothing transitively-only relied upon in new code
- [ ] Library `<Version>` bumped for public-API changes; README updated if needed
- [ ] Restore/build/full test suite green; no `Version=` on any `PackageReference`
