# One-click installer

Player instructions: [简体中文](../README.md) · [English](../README.en.md). This page covers the scripts and how to package them.

| File | What it is |
| --- | --- |
| `INSTALL.bat` | Starts `install.ps1`, preferring `pwsh` over `powershell`. Accepts `-GameDir` and returns the installer's exit code after the pause. |
| `install.ps1` | Finds the game, backs up the saves, installs the BepInEx loader and copies the plugin in, then checks the result. |
| `UPDATE.bat` / `update.ps1` | Updates an existing installation from the latest stable release of `JadeWithinInk/Silksong-Multiplayer`. |
| `INSTALL.txt` | Offline player guide in Chinese, included in the release ZIP. |

## Building a release archive

The archive a player receives is **not** these scripts on their own — `install.ps1` refuses to run without the
two things below, and neither belongs in this repository:

```
<archive root>/
    INSTALL.bat
    INSTALL.txt
    install.ps1
    UPDATE.bat
    update.ps1
    BepInEx_win_x64_<version>/        <- third-party binaries, not in this repo
    SSMP/
        SSMP.dll                      <- build output, not in this repo
        BouncyCastle.Cryptography.dll <- build output, not in this repo
```

Everything sits flat beside `install.ps1`, which locates both by pattern: a `BepInEx*` folder holding the loader
(BepInEx's release, unpacked) or a `BepInEx*.zip` next to it is accepted, and every `*.dll` in `SSMP/` is copied into
`BepInEx/plugins/SSMP`. The loader travels unpacked because Nexus Mods quarantines an upload that holds another
archive; `pack-npm.ps1` unpacks it from the release zip, whose hash it checks. Build the plugin with
`dotnet build SSMP/SSMP.csproj -c Release -p:LangVersion=preview` and take the DLLs from `bin/Release/`.

Verify the hash of `SSMP/SSMP.dll` inside the finished archive against the one you just built. A stale DLL in a
freshly named archive looks exactly like a fix that did not work.

### Cloak colours

The build embeds the [cloak shader bundle](../SSMP/Resource/Cloak/cloak.bundle) in `SSMP.dll`.
All packages use that same DLL. The installer and updater leave existing third-party mods and their settings alone.

## Two things to keep this way

**Console output is English on purpose.** Windows PowerShell 5.1 reads a UTF-8 file without a BOM as ANSI, so any
other language turns into mojibake on a machine that has not been set up for it. `INSTALL.txt` carries the readable
explanation instead, and is Chinese on purpose.

**Keep the full play instructions in `INSTALL.txt`.** If the first-session flow changes, update the quick starts in both repository READMEs as well.

## Pull request checks

[PR Checks](../.github/workflows/build.yml) checks whitespace on every pull request. The format job
sets up .NET only for added, modified or renamed C# files. The build job combines checks for both
sides of a rename. The summary shows failures, skipped checks and the NuGet cache result. Timed
commands report elapsed seconds, including any restore they perform. A dash means no timing was
recorded. The format job reports C# timing separately.

| Change | Checks |
| --- | --- |
| SSMP or ProtocolCheck | Build SSMP and run protocol regressions |
| MMS or tools | Build MMS or run the Python tool tests, respectively |
| Feedback Python files | Loopback tests with simulated GitHub and mail services |
| Nexus workflow, packaging or sync code and tests | Offline packaging and sync tests |
| Release log scripts, upload scripts, GitHub notes template or historical changelog | PowerShell changelog tests, including simulated backfill |
| GitHub uploader or ZIP test | Repack an isolated fixture and compare ZIP hashes |
| Root `CHANGELOG.md` | Always run protocol regressions. Skip the changelog tests only when the edit stays within `Unreleased` and no other change requires them. |
| Shared build configuration or unclassified paths | Full solution including MMS, protocol regressions, selection rules and all test groups above |

Keep linked C# files in [LinkedSources.props](../ProtocolCheck/LinkedSources.props). This file only lists
sources. Keep package references and restore settings in
[ProtocolCheck.csproj](../ProtocolCheck/ProtocolCheck.csproj), which contributes to the NuGet cache key
along with the SSMP lock file and NuGet configuration. Update the `main` push paths with any changes
to those inputs. Changes to either project file or source list run the selection tests and protocol
regressions. The first build after moving the source list uses a new cache key.

The solution builds SSMP and MMS. After a successful solution build, CI reuses SSMP and still builds
ProtocolCheck before running regressions. A standalone protocol check builds its own dependencies.
These checks never publish a release.

## Publishing a version

Record player-facing changes under `Unreleased` in [CHANGELOG.md](../CHANGELOG.md). For a new release, move those
entries into a dated `## [X.Y.Z] - YYYY-MM-DD` section and set `<Version>` in `SSMP/SSMP.csproj` to `X.Y.Z.0`.
Use third-level headings for categories and `- ` for each entry. GitHub keeps the headings and links, and Nexus
uses the entry text. Releases from before 0.5.27 use the [historical archive](CHANGES.txt).

Run `pwsh -NoProfile -File installer/test-release-changelog.ps1` from the repository root to check notes and
backfill behavior locally.

After the change is merged, tag that commit with `vX.Y.Z` and push the new tag to the fork. Assuming `origin` points
to the fork and `origin/main` is the intended release commit, run the following.

```
git tag vX.Y.Z origin/main
git push origin refs/tags/vX.Y.Z
```

The [Release workflow](../.github/workflows/publish.yml) checks the tag against the project version and
the dated changelog before setting up .NET or downloading BepInEx. If preflight fails, check the tagged
commit and its release section before retrying. The uploader repeats the changelog check before publishing.
The workflow summary shows the tag, commit and status of each release stage.

After preflight, the workflow builds the tagged commit, stages the installer and
publishes `silksong-coop-mod-X.Y.Z.zip` under [JadeWithinInk/Silksong-Multiplayer Releases](https://github.com/JadeWithinInk/Silksong-Multiplayer/releases). Players close the game and
run `UPDATE.bat` from the fork package to update the plugin. Players with an older offline package can
install the new ZIP with `INSTALL.bat` once and use its updater for later releases.

The updater checks the exact release asset URL. After a repository rename, check both the feed and the download URL. Packages through 0.7.15 require a one-time manual upgrade.

## Syncing to Nexus Mods

[Sync Nexus Mods](https://github.com/JadeWithinInk/Silksong-Multiplayer/actions/workflows/nexus.yml) runs from `main` after
the tag-triggered **Release** workflow succeeds. The job uses a read-only GitHub token and the
`NEXUSMODS_API_KEY` secret from the `nexus-release` environment, restricted to the `main` branch.
Keep the Nexus key out of repository files, command arguments and build jobs.

The job checks the latest stable tag and commit against the triggering run, downloads its GitHub ZIP,
and verifies the asset size, SHA-256 and plugin build stamp. The Nexus package contains the two DLLs,
their licences and bilingual instructions under `BepInEx/plugins/SSMP/`. Players install BepInEx 5 x64
separately. The ZIP omits the loader, third-party mods, scripts and nested archives.

Only [mod 1482](https://www.nexusmods.com/hollowknightsilksong/mods/1482) and its existing main file
`8580039` are eligible. The job archives the previous version, preserves manual downloads and the
requirements prompt, and checks the new version, size and scan result. It updates recognised version
references in the description without copying the spoiler-containing release notes. Screenshots, credits,
requirements, AI disclosures and other page content remain editorial decisions.

Use **Actions → Sync Nexus Mods → Run workflow** on `main` to check the latest release without writing.
The summary distinguishes a proposed upload, a verified existing version and a completed upload.
Even a read-only check requires the current file to have cleared scanning before proposing an upgrade.
The client retries a disconnected or timed-out GET, an incomplete response or HTTP 502/503/504
up to twice, after one and two seconds. A `Retry-After` header stops automatic retries.
Writes are sent once. If the outcome of a write is unclear, inspect the Files tab and run a read-only
check before selecting **publish** to retry. A repeated version skips upload and checks the existing file.
A different size, older version, changed file identity or unresolved scan needs review. Check the Nexus
Files tab after a timeout. A Nexus failure leaves the GitHub release intact.

### Legacy local tooling

The old `pack-nexus.ps1` and `upload-nexus.ps1` flow targets a different package layout with a bundled
loader, selects a saved or interactive destination, and can backfill full changelogs.
Keep it separate from this fork's plugin-only page.

| File | What it is |
| --- | --- |
| `upload-nexus.ps1` | Checks the newest zip in `dist-nexus/`, adds it as the main file version, and fills missing changelog entries through that version. Stops without uploading when the file already has the version or a newer one. `-DryRun` shows the plan. |
| `nexus-file-description.txt` | The description each new version gets under it on the Files tab. |

## Putting a release on GitHub

The uploader sorts ZIP paths in ordinal order and timestamps each entry at 2000-01-01 00:00.
With identical staged bytes and the same compression runtime, changing file modification times
does not affect the ZIP hash. A different DLL or compression runtime can still change it.

Run `pwsh -NoProfile -File installer/test-release-zip.ps1` to test timestamps, file order, exclusions
and content changes using temporary files. Add `-PluginPath bin/Release/netstandard2.1/SSMP.dll` to
exercise the uploader with `-DryRun` and a built DLL that has a corresponding release entry.
The remaining files are fixtures. This checks ZIP generation without installing or uploading anything.

To inspect the fork's ZIP locally, stage it with `pack-npm.ps1` and run a dry run. The ZIP is written to
`dist-github/`.

```
pwsh -NoProfile -File installer/upload-github.ps1 -Repo JadeWithinInk/Silksong-Multiplayer -DryRun
```

| File | What it is |
| --- | --- |
| `upload-github.ps1` | Verifies the installer, updater, loader, dependencies and staged `SSMP.dll` inside the ZIP. The script attaches the ZIP to a draft and then publishes it. Rerunning the workflow can finish a draft from an interrupted release. |
| `github-release-notes.md` | The release description template. The script fills in `{version}` and `{changes}` from the matching changelog section. |

It borrows the login git already has for github.com from git's credential helper (Git Credential Manager), the way
git asks for it before a push, or takes `GITHUB_TOKEN` when that is set. The token is never printed, and is kept only
in git's credential store, where a push keeps it too. The owner has a second GitHub account, so the script stops
before changing anything when the login belongs to another account, and says how to make git forget it. In GitHub
Actions it takes the token GitHub gives the run, as `GITHUB_TOKEN`, which can release in that repository only and
can't be asked whose it is, so there it checks the repository instead of the account.
`SSMP_GITHUB_API_URL` points the script at a stand-in of the API for testing; git's login only goes to GitHub itself or
to a stand-in on this machine. None of these files is shipped to players.

## What it touches

The offline installer writes to the game folder, plus one backup of the save folder into `save-backups/` beside the script (the newest `$KeepBackups`
are kept; only files matching the name this script writes, in the folder this script made, are ever removed). No
registry writes, no system settings, no background services, and no network access at all: the loader comes with the
package, and the script stops if it is missing.
