# Building and testing

The plugin targets Windows x64, .NET Framework 4.8 and WPF. The build uses the .NET Framework compiler and a reference to `QuickLook.Common.dll`. No QuickLook or PureRef binaries are stored in this repository.

## Local build

Run PowerShell 7 in the repository root. The default path is the current user's QuickLook installation. For a portable installation, pass the directory containing `QuickLook.Common.dll` to both scripts.

```powershell
$ql = "$env:LOCALAPPDATA\Programs\QuickLook"
$build = & .\build.ps1 -QuickLookDir $ql
$build.Package
```

For tests, use Python 3.11 or newer with SQLite serialization support and Pillow. Use a Windows session where WPF can create hidden windows.

```powershell
python -m pip install Pillow
.\test.ps1 -QuickLookDir $ql -Package $build.Package
```

The test script generates its own boards under `verification/`. The complete local integration suite also accepts a compatible sample via `-SamplePath`, a 1.2.7 comparison package via `-BaselinePackage`, optional saved fixtures and `-LargeScene`. Those inputs are kept outside the repository. Avoid committing personal boards or verification output.

## Releases

The [workflow](../.github/workflows/release.yml) builds on pushes to main, pull requests to main and version tags. You can also run it manually. The Windows job verifies the [QuickLook 4.5.0 portable archive](https://github.com/QL-Win/QuickLook/releases/tag/4.5.0), extracts only the reference DLL, builds the package, and runs four synthetic suites against the packaged DLL. The release job checks the SHA-256 digest and publishes the exact tested package without rebuilding it.

1. Update `QuickLook.Plugin.Metadata.config`, the changelog and version-specific comparison fixtures as needed.
2. Test locally with `./scripts/Build-Release.ps1 -QuickLookDir $ql`. Omitting the directory downloads the pinned official archive.
3. Push the reviewed commit to main. Once the Windows job passes, tag that commit and push the tag.

```powershell
$version = ([xml](Get-Content ./QuickLook.Plugin.Metadata.config -Raw)).Metadata.Version
git tag -a "v$version" -m "PureRef for QuickLook $version"
git push origin "v$version"
```

Only a tag matching the metadata version can publish a GitHub Release. The assets are `QuickLook.Plugin.PureRef.qlplugin` and `SHA256.txt`. The stable filename keeps the download link in both READMEs current. Existing published tags and releases are left intact.

[English guide](../README.md) · [简体中文](../README.zh-CN.md) · [Rendering notes in Chinese](../FORMAT.md)
