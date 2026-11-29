# TraceKite development and release guide

[Türkçe](development-and-release.tr.md) · [Home](../README.en.md)

## Build and verify

Use PowerShell 7 and a .NET 10 SDK compatible with `global.json` on Windows x64. UI checks require Microsoft Edge WebView2 Runtime and an interactive Windows session.

```powershell
dotnet restore TraceKite.slnx --locked-mode
dotnet build TraceKite.slnx -c Release --no-restore
dotnet run --project src/TraceKite.Desktop -c Release --no-build
```

```powershell
dotnet run --project tests/TraceKite.Checks -c Release --no-build -- .test-artifacts/checks
dotnet run --project tests/TraceKite.Checks -c Release --no-build -- --workbench-ui .test-artifacts/workbench
```

The repository’s Windows workflow restores locked dependencies, builds the solution, packages the ZIP, and runs portable update checks. Use the local UI command for interactive WebView2 checks and screenshots.

## Project structure

| Directory | Responsibility |
| --- | --- |
| `src/TraceKite.Desktop` | WPF window, WebView2 workspace, English/Turkish interface, and updates |
| `src/TraceKite.Application` | Gaia version parsing, catalog, PCAP/PCAPNG reading, and use cases |
| `src/TraceKite.Domain` | Device profiles and query data models |
| `src/TraceKite.Infrastructure` | SSH, SCP/SFTP, local storage, and model client |
| `catalog`, `tests` | Shipped catalog data and local checks |

## Build Windows Release assets

After a Release build, run the script below. It reads the version from the executable, places the payload under `TraceKite/` in the ZIP, and writes a SHA-256 file alongside it.

```powershell
pwsh -File ./tools/New-TraceKiteRelease.ps1 -BuildDirectory ./src/TraceKite.Desktop/bin/Release/net10.0-windows -OutputDirectory ./artifacts/release
```

Check that the generated ZIP can be applied and rolled back.

```powershell
dotnet run --project tests/TraceKite.Checks -c Release --no-build -- --portable-update .test-artifacts/updates ./artifacts/release/TraceKite-1.0-Windows.zip ./catalog/guide-packs/TraceKite-Rehberler-r2.json
```

## Add to GitHub

1. Extract `TraceKite-1.0-Source.zip` and open its `TraceKite` folder. Create an empty GitHub repository under the intended owner and visibility.
2. Run these commands from the extracted source directory. Replace `GITHUB_OWNER` with your GitHub account or organization.

```powershell
git init -b main
git add .
git status --short
git commit -m "Initial TraceKite 1.0 release"
git remote add origin https://github.com/GITHUB_OWNER/TraceKite.git
git push -u origin main
```

3. Under **Releases → Draft a new release**, tag the verified commit on `main` as `v1.0`. Set the title to **TraceKite 1.0** and add the [bilingual release notes](releases/v1.0.md).
4. Attach `TraceKite-1.0-Windows.zip`, its matching `TraceKite-1.0-Windows.zip.sha256`, and optionally `TraceKite-Rehberler-r2.json`. Check the version, commit, and asset names before publishing. [GitHub code import](https://docs.github.com/en/migrations/importing-source-code/using-the-command-line-to-import-source-code/adding-locally-hosted-code-to-github) · [GitHub Release management](https://docs.github.com/en/repositories/releasing-projects-on-github/managing-releases-in-a-repository)

The source archive includes the catalogs required for the build and dependency notices. The repository owner chooses the TraceKite project license and repository visibility. [Third-party notices](../THIRD-PARTY-NOTICES.md#english)

## GitHub Pages product site

1. Upload the full source archive to `main`. The Turkish entry page is `docs/index.html`, the English page is `docs/index.en.html`, and screenshots are in `docs/media/`.
2. Open **Settings → Pages → Deploy from a branch**. Select `main` and `/docs`, then save.
3. Open the site address shown in Pages. Check the language switch and the published `v1.0` Windows ZIP and SHA-256 buttons. [GitHub Pages publishing settings](https://docs.github.com/en/pages/getting-started-with-github-pages/configuring-a-publishing-source-for-your-github-pages-site)

On standard `github.io` addresses, download links are derived from the repository address. For a custom domain or Release assets in a separate repository, set `data-repository=""` in both HTML files to `OWNER/REPOSITORY`. The site demonstrates the workflows in both languages using screenshots from a local example session.
