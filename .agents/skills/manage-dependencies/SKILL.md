---
name: manage-dependencies
description: Adds, updates, or removes NuGet packages under this repo's no-CPM model (inline Version in each csproj, EF Core pinned in both projects). Use when touching PackageReference entries, bumping EF Core or xUnit, or bumping the DDD.BaseModels package Version.
---

# Manage Dependencies

There is **no Central Package Management and no lock file**: no
`Directory.Packages.props`, no `packages.lock.json`, no `nuget.config` in the repo.
Every `PackageReference` carries `Version=` inline in its own `.csproj`. Do not
introduce a central version file — versions live only in the two `.csproj` files:

- `DDD.BaseModels/Src/DDD.BaseModels/DDD.BaseModels.csproj` — library (package v1.8.0)
- `DDD.BaseModels/Src/Test/Test.csproj` — tests

## 1. Current pinned versions (keep in sync manually)

| Package | Project | Version |
|---|---|---|
| `Microsoft.EntityFrameworkCore` | library | 8.0.19 |
| `Microsoft.EntityFrameworkCore.Sqlite` | tests | 8.0.19 |
| `Microsoft.NET.Test.Sdk` | tests | 17.12.0 |
| `xunit` / `xunit.runner.visualstudio` | tests | 2.9.2 / 2.8.2 |
| `coverlet.collector` | tests | 6.0.2 |

EF Core rule: the library pins `Microsoft.EntityFrameworkCore` and tests pin
`Microsoft.EntityFrameworkCore.Sqlite` at the **same** version. Bump them together
in one change, or the test provider and library core can drift apart.

## 2. Add a package

1. Decide the owning project: production code → library `.csproj`; test-only →
   `Test.csproj`. Never add a test package to the library or vice versa.
2. Add with an explicit version, e.g. edit the csproj:

   ```xml
   <PackageReference Include="Some.Package" Version="1.2.3" />
   ```

   (`dotnet add <csproj> package Some.Package --version 1.2.3` does the same edit —
   then inspect the resulting diff; keep the tab indentation used in the library csproj.)
3. Check what it pulls in transitively. The library ships as a NuGet package
   (`GeneratePackageOnBuild` = `True`), so every direct library dependency becomes
   a consumer dependency — prefer abstractions (`Microsoft.Extensions.*.Abstractions`
   already arrive via EF Core) over implementations.
4. Restore, build, test (commands below). If restore hits NU1900 (unreachable
   private NuGet source from user config), that is environmental — packages already
   in the local cache still restore; report it, don't "fix" it by editing config.

## 3. Update a package

1. Edit `Version=` in the owning `.csproj` (and its pair, for EF Core).
2. For EF Core bumps: bump `8.0.19` → new version in **both** csproj files in the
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
in `Src/DDD.BaseModels/DDD.BaseModels.csproj` (currently `1.8.0`) in the same
change, and update the README class reference. Builds then produce the new
`.nupkg` via `GeneratePackageOnBuild`. Test-only changes and internal refactors
don't need a bump. Do not edit the version anywhere else — there is no other
place it lives (README text mentioning v1.7.0 is stale prose, not a version source).

## 6. Verify

Run from `DDD.BaseModels/`:

```bash
dotnet restore DDD.BaseModels.sln
dotnet build DDD.BaseModels.sln
dotnet test DDD.BaseModels.sln
```

## Checklist

- [ ] Package added/updated in the correct `.csproj` only, explicit `Version=`
- [ ] EF Core pair bumped together (library + Sqlite) when applicable
- [ ] Transitive surface checked; nothing transitively-only relied upon in new code
- [ ] Library `<Version>` bumped for public-API changes; README updated if needed
- [ ] Restore/build/full test suite green; no lock file or central props introduced
