# TraceKite 1.0

[Türkçe](README.md) · **English** · [Product page](docs/index.en.html)

TraceKite is an independent Windows diagnostic tool for Check Point Gaia. It brings SSH, symptom-driven troubleshooting, command records, and packet inspection into one workspace.

Start with a symptom on a Gaia firewall or management server. TraceKite shows the first check and guides you to the next step based on what you observe. Save individual command output and terminal transcripts, and download the PCAP you want to examine.

[![Route query output and the Save Session button in a connected example Gaia terminal](docs/media/gaia-terminal-en.png)](docs/media/gaia-terminal-en.png)

*The TraceKite 1.0 terminal. Screenshots use a local example Gaia session.*

## What you can do

- **Gaia terminal** — Sign in with a password or SSH key, switch between Clish and Expert, and export the session as text.
- **Troubleshooting** — Follow 52 guided workflows across seven topics. Choose each next check based on the evidence and save individual command output.
- **Files and PCAP** — Transfer files over SCP or SFTP. Inspect PCAP and PCAPNG captures locally.
- **Model review** — Review selected output before sending it to the model endpoint you configure.
- **English and Turkish** — Switch languages in the top-right corner. The main interface, Help, About, and guided workflows are bilingual. Device output and catalog source entries retain their original language.

| Example | What to do in TraceKite | Screenshot |
| --- | --- | --- |
| Small VPN packets pass but large transfers stall | Search for the symptom, check path MTU, and follow the observed result. | [VPN workflow](docs/media/vpn-mtu-en.png) |
| You need to share evidence from a query | Export individual command output in **Command Records**. | [Command record](docs/media/command-records-en.png) |
| You have a capture of a TCP connection | Open the PCAP, filter for the connection, and inspect packet details. | [Packet inspector](docs/media/files-pcap-en.png) |
| You want help interpreting command output | Review the text and send it to your selected model endpoint. | [Model Review](docs/media/model-review-en.png) |

## Get started

1. Open **Releases → v1.0** on GitHub and download `TraceKite-1.0-Windows.zip` and its matching `.sha256` file.
2. Verify the SHA-256 value as shown in the [user guide](docs/user-guide.en.md). Extract the ZIP to a writable Windows folder.
3. Launch `TraceKite.exe`. **Devices → Sample Query** demonstrates the basic workflow without connecting to a device.

The portable package targets Windows x64 and uses .NET 10 Desktop Runtime. The full interface requires Microsoft Edge WebView2 Runtime. Building from source requires the .NET 10 SDK.

## Documentation

| Topic | English | Türkçe |
| --- | --- | --- |
| Installation, workflows, and updates | [User guide](docs/user-guide.en.md) | [Kullanım kılavuzu](docs/user-guide.tr.md) |
| Build, checks, and GitHub Releases | [Development and release](docs/development-and-release.en.md) | [Geliştirme ve yayın](docs/development-and-release.tr.md) |
| Catalog sources and coverage | [Catalog](catalog/README.en.md) | [Katalog](catalog/README.md) |
| Release notes | [v1.0 release notes](docs/releases/v1.0.md#english) | [v1.0 sürüm notları](docs/releases/v1.0.md#türkçe) |
| Security and third-party notices | [Security](SECURITY.md#english) · [Notices](THIRD-PARTY-NOTICES.md#english) | [Güvenlik](SECURITY.md#türkçe) · [Bildirimler](THIRD-PARTY-NOTICES.md#türkçe) |

Release checks cover the Windows build, WebView2 UI, simulated Gaia sessions, and portable updates locally. Command availability depends on the Gaia release, Jumbo Hotfix level, device role, and account privileges.
