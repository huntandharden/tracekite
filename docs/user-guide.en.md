# TraceKite 1.0 user guide

[Türkçe](user-guide.tr.md) · [Home](../README.en.md)

## Install on Windows

Install .NET 10 Desktop Runtime on Windows x64. The full interface requires Microsoft Edge WebView2 Runtime. A basic compatibility interface opens if WebView2 is unavailable. [Microsoft .NET downloads](https://dotnet.microsoft.com/download/dotnet/10.0) · [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/)

1. Download the Windows ZIP and SHA-256 file for the same version from the GitHub Release assets.
2. From the folder containing both files, run this PowerShell check.

```powershell
$zip = '.\TraceKite-1.0-Windows.zip'
$expected = (Get-Content -LiteralPath "$zip.sha256" -Raw).Trim()
$actual = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash
if ($actual -ne $expected) { throw 'SHA-256 mismatch.' }
```

3. Extract the ZIP to a writable folder and launch `TraceKite\TraceKite.exe`. Check the running version in **About**.
4. Select **Türkçe / English** in the top-right corner. Use **Devices → Sample Query** to start without a device connection.

## Connect to a device

In **Devices → New Profile**, save the address, port, and SSH user. Choose an authentication method.

| Method | What to do |
| --- | --- |
| SSH password | Enter the password in the connection form. A user key is optional. On first connection, verify the server fingerprint against a trusted source and confirm the match. |
| SSH key | Add the device’s OpenSSH host public key to the profile. Store the user key in the `.ssh` directory in your Windows user folder. Enter the passphrase when connecting if the key is encrypted. |

**Connect** opens Gaia Clish. Select **Enter Expert** to open the device password prompt, then enter the Expert password in the terminal. Select **Return to Clish** to switch back. Ctrl+C stops a running command. **Save Session** exports the current or most recently closed terminal transcript.

## Troubleshoot and save output

1. In **Troubleshooting**, search for a symptom such as `MTU`, `VLAN`, `Multi-Queue`, or `session drops`.
2. Open a workflow. Use **Run Check** or **Use My Own Evidence** to proceed.
3. Select the observed result. The app shows the next check or suggested action.
4. Open **Command Records** to export a single output or the entire list. The most recent 100 command records remain available while the app is open.

[![VPN path MTU check with the available observations](media/vpn-mtu-en.png)](media/vpn-mtu-en.png)

*Example workflow. A stalling large VPN transfer is investigated by checking path MTU.*

Filter **Commands and guides** by topic and Clish or Expert shell. Direct catalog queries have a 40-second timeout and a 128 KiB output limit. [Catalog coverage and sources](../catalog/README.en.md)

## Files, PCAP, and model review

- In **Files and PCAP**, enter the full device path. Use SCP or SFTP to upload or download with a suitable account. Open a local or remote PCAP/PCAPNG and filter by IP, port, or protocol. The inspector supports files up to 128 MiB and the first 50,000 packets.
- **Ask a Model** takes terminal text or command output into **Model Review**. Edit the text to share, verify the model address, and select **Send to Model**. The context limit is 24,000 characters.

[![Example TCP SYN packet list and the selected packet’s details](media/files-pcap-en.png)](media/files-pcap-en.png)

## Update and roll back

1. Export any output you want to keep and close the SSH session.
2. Open **Updates**. Use **Choose SHA-256 File** and **Choose Windows Package** for the same release.
3. Check the pending version and select **Restart TraceKite**. Keep using the main shortcut in the existing installation folder.
4. If needed, select **Restore Previous Release** and restart. If the updated app fails to open, run `TraceKite.exe --skip-update` from the base folder.

**Choose Guide Pack** imports a newer case collection. New cases appear in related workflows. Profiles, version history, and language preference are stored under `%LOCALAPPDATA%\TraceKite`.

### Migrate from the 2.3 preview

Extract 1.0 to a temporary folder and close the existing 2.3 app. Substitute your own paths in this command. Open your existing shortcut after migration.

```powershell
& ".\temp\TraceKite\TraceKite.exe" --migrate-preview "C:\Path\ExistingTraceKite" ".\TraceKite-1.0-Windows.zip" ".\TraceKite-1.0-Windows.zip.sha256"
```
