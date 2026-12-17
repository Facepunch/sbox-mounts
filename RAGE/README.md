# GTA IV RAGE mount

This project adds initial, source-only GTA IV archive access to the s&box mounts repository.
It reads a user's installed game in place and contains no GTA IV assets, extracted files, or converted models.

## Current support

- Steam installation detection for GTA IV (App ID 12210).
- Selected unencrypted IMG3 entries and RPF2 archives under `pc/data`, `pc/models/cdimages`, and their `update` equivalents.
- RPF2 TOC/name/directory parsing, compressed binary reads, RSC5 raw-byte access, and encrypted TOC/file-body reads using the user's `GTAIV.exe` key.
- Map/world paths, placement resources, and nested IMG/RPF archives are excluded.

The mount registers developer-only `ResourceType.Binary` resources. It does not convert RSC5 resources into s&box models, textures, animations, or audio. RPF3, encrypted IMG3, and the s&box editor runtime are not verified yet. It does not load Liberty City or include any game files.

## Standalone parser checks

From this directory, run:

```powershell
dotnet run --project tests/Rpf2CompatibilityChecks.csproj
```

For read-only checks against a local GTA IV installation:

```powershell
$env:GTAIV_TEST_ROOT = "C:\path\to\Grand Theft Auto IV\GTAIV"
dotnet run --project tests/Rpf2CompatibilityChecks.csproj
```

The tests use synthetic archives and never copy game assets into this repository.
