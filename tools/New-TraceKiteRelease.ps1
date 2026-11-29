[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $BuildDirectory,
    [string] $OutputDirectory = 'artifacts/release'
)

$ErrorActionPreference = 'Stop'
$build = (Resolve-Path -LiteralPath $BuildDirectory).Path
$exe = Join-Path $build 'TraceKite.exe'
$assembly = Join-Path $build 'TraceKite.dll'
$exeInfo = [Diagnostics.FileVersionInfo]::GetVersionInfo($exe)
$assemblyInfo = [Diagnostics.FileVersionInfo]::GetVersionInfo($assembly)
$version = ($exeInfo.ProductVersion -split '\+', 2)[0]
if ($exeInfo.ProductName -ne 'TraceKite' -or $assemblyInfo.ProductName -ne 'TraceKite' -or
    $exeInfo.FileVersion -ne $assemblyInfo.FileVersion -or $version -notmatch '\A\d+\.\d+(?:\.\d+)?\z') {
    throw 'Expected matching TraceKite Windows release binaries.'
}

$files = [Collections.Generic.SortedDictionary[string, string]]::new([StringComparer]::Ordinal)
foreach ($file in (Get-ChildItem -LiteralPath $build -File)) {
    if ($file.Name -match '\A(?:TraceKite\.exe|TraceKite\.(?:deps|runtimeconfig)\.json|[A-Za-z0-9_.-]+\.dll)\z') {
        $files.Add($file.Name, $file.FullName)
    }
}
foreach ($file in (Get-ChildItem -LiteralPath (Join-Path $build 'TerminalAssets') -File -Recurse)) {
    $relative = [IO.Path]::GetRelativePath($build, $file.FullName).Replace('\', '/')
    if ($relative -notmatch '\ATerminalAssets/(?:vendor/)?[A-Za-z0-9_-]{1,64}\.(?:html|js|css|png|LICENSE)\z') {
        throw "Unsupported portable package asset: $relative"
    }
    $files.Add($relative, $file.FullName)
}
foreach ($architecture in @('x64', 'x86', 'arm64')) {
    $relative = "runtimes/win-$architecture/native/WebView2Loader.dll"
    $files.Add($relative, (Get-Item -LiteralPath (Join-Path $build $relative)).FullName)
}
foreach ($required in @('TraceKite.exe', 'TraceKite.dll', 'TraceKite.deps.json', 'TraceKite.runtimeconfig.json',
    'TerminalAssets/workbench.html', 'TerminalAssets/workbench-language.js', 'TerminalAssets/workbench-triage-en.js',
    'TerminalAssets/vendor/SSH-NET.LICENSE', 'TerminalAssets/vendor/WebView2.LICENSE')) {
    if (-not $files.ContainsKey($required)) { throw "Missing release file: $required" }
}

$output = $PSCmdlet.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
[void][IO.Directory]::CreateDirectory($output)
$zip = Join-Path $output "TraceKite-$version-Windows.zip"
$temporary = Join-Path $output ('.package-' + [Guid]::NewGuid().ToString('N'))
$digestTemporary = $temporary + '.sha256'
try {
    $archive = [IO.Compression.ZipFile]::Open($temporary, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($pair in $files.GetEnumerator()) {
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                $archive, $pair.Value, "TraceKite/$($pair.Key)", [IO.Compression.CompressionLevel]::Optimal)
        }
    }
    finally { $archive.Dispose() }

    $archive = [IO.Compression.ZipFile]::OpenRead($temporary)
    try {
        if ($archive.Entries.Count -ne $files.Count) { throw 'The generated ZIP file list is incomplete.' }
        foreach ($pair in $files.GetEnumerator()) {
            $entry = $archive.GetEntry("TraceKite/$($pair.Key)")
            if ($null -eq $entry) { throw "Missing ZIP entry: $($pair.Key)" }
            $stream = $entry.Open()
            try { $archivedHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)) }
            finally { $stream.Dispose() }
            if ($archivedHash -ne (Get-FileHash -LiteralPath $pair.Value -Algorithm SHA256).Hash) {
                throw "ZIP entry does not match the build: $($pair.Key)"
            }
        }
    }
    finally { $archive.Dispose() }

    $hash = (Get-FileHash -LiteralPath $temporary -Algorithm SHA256).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText($digestTemporary, $hash + [Environment]::NewLine, [Text.Encoding]::ASCII)
    [IO.File]::Move($temporary, $zip, $true)
    [IO.File]::Move($digestTemporary, "$zip.sha256", $true)
    Write-Output $zip
    Write-Output "$zip.sha256"
}
finally {
    [IO.File]::Delete($temporary)
    [IO.File]::Delete($digestTemporary)
}
