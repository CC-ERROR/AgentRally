[CmdletBinding()]
param(
    [ValidateSet('win-x64', 'win-arm64', 'osx-arm64', 'osx-x64', 'linux-x64', 'linux-arm64')]
    [string]$Rid = 'win-x64',
    [ValidatePattern('^8\.0\.\d+$')][string]$RuntimeVersion,
    [switch]$ZipOnly
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$isWinTarget = $Rid.StartsWith('win-')
$isMacTarget = $Rid.StartsWith('osx-')
$isLinuxTarget = $Rid.StartsWith('linux-')

Push-Location $PSScriptRoot
try {
    # A new staging directory prevents old builds and local data from entering a release.
    $stage = Join-Path $PSScriptRoot ('.local/package-' + [guid]::NewGuid())
    $bundle = Join-Path $stage 'bundle'
    New-Item -ItemType Directory -Path $bundle -Force | Out-Null

    $options = @('-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true',
                 '-p:EnableCompressionInSingleFile=true', '-p:DebugType=None')
    if ($RuntimeVersion) { $options += "-p:RuntimeFrameworkVersion=$RuntimeVersion" }

    $cliExe = if ($isWinTarget) { 'agent-rally-cli.exe' } else { 'agent-rally-cli' }
    $appExe = if ($isWinTarget) { 'AgentRally.exe' } else { 'AgentRally' }

    foreach ($project in 'Cli', 'Desktop') {
        $out = Join-Path $stage $project
        $projOptions = @($options)
        if ($project -eq 'Desktop') {
            $cliHash = (Get-FileHash -LiteralPath (Join-Path $bundle $cliExe) -Algorithm SHA256).Hash
            $projOptions += "-p:PublishedCliHash=$cliHash"
        }
        dotnet publish $project -c Release -r $Rid --self-contained true @projOptions -o $out
        if ($LASTEXITCODE) { throw "Publish failed: $project" }
        $exe = if ($project -eq 'Desktop') { $appExe } else { $cliExe }
        Move-Item -LiteralPath (Join-Path $out $exe) -Destination $bundle
    }

    Copy-Item -LiteralPath LICENSE -Destination $bundle
    $noticeFiles = @(
        'notices/Avalonia.txt', 'notices/LobeIcons.txt', 'notices/Toolkit.md', 'notices/Toolkit.txt',
        'notices/README.md', 'notices/Markdig.txt', 'notices/Apache-2.0.txt', 'notices/Microsoft.Data.Sqlite.txt')
    foreach ($file in $noticeFiles) {
        $dest = Join-Path $bundle $file
        New-Item -ItemType Directory -Path (Split-Path $dest) -Force | Out-Null
        Copy-Item -LiteralPath $file -Destination $dest
    }

    $assets = Get-Content Desktop/obj/project.assets.json -Raw | ConvertFrom-Json
    function Find-RuntimePack([string]$name) {
        $pack = $assets.project.frameworks.PSObject.Properties.Value.downloadDependencies | Where-Object name -EQ $name
        if (!$pack) { return $null }
        $version = $pack.version.TrimStart('[').Split(',')[0]
        foreach ($base in $assets.packageFolders.PSObject.Properties.Name) {
            $path = [IO.Path]::Combine($base, $name.ToLowerInvariant(), $version)
            if (Test-Path -LiteralPath $path) { return $path }
        }
        return $null
    }
    $core = Find-RuntimePack "Microsoft.NETCore.App.Runtime.$Rid"
    if ($core) {
        Copy-Item "$core/LICENSE.TXT" "$bundle/notices/dotnet.txt"
        Copy-Item "$core/THIRD-PARTY-NOTICES.TXT" "$bundle/notices/dotnet-third-party.txt"
    }

    if ($isLinuxTarget) {
        # Resolve the portable application path after extraction.
        $installer = @'
#!/bin/sh
set -eu
dir=$(CDPATH= cd -P -- "$(dirname -- "$0")" && pwd)
test -x "$dir/AgentRally" && test -x "$dir/agent-rally-cli" || exit 1
case "$dir" in
    *[[:cntrl:]]*) echo "Unsupported installation path." >&2; exit 1 ;;
esac
apps=${XDG_DATA_HOME:-"$HOME/.local/share"}/applications
mkdir -p "$apps"
# Escape field codes, the quoted Exec argument and desktop-entry backslashes.
exe=$(printf '%s' "$dir/AgentRally" | sed 's/%/%%/g; s/["$`\\]/\\&/g; s/\\/\\\\/g')
tmp=$(mktemp "$apps/.agentrally.XXXXXX")
trap 'rm -f "$tmp"' EXIT
{
    printf '%s\n' '[Desktop Entry]' 'Type=Application' 'Name=AgentRally'
    printf 'Exec="%s"\n' "$exe"
    printf '%s\n' 'Terminal=false' 'Categories=Development;Utility;'
} > "$tmp"
mv -f "$tmp" "$apps/AgentRally.desktop"
'@
        [IO.File]::WriteAllText((Join-Path $bundle 'install-desktop.sh'), $installer.Replace("`r", "") + "`n")
    }

    if ($isMacTarget) {
        $appRoot = Join-Path $stage 'AgentRally.app'
        $macOsDir = Join-Path $appRoot 'Contents/MacOS'
        New-Item -ItemType Directory -Path $macOsDir -Force | Out-Null
        foreach ($item in Get-ChildItem -LiteralPath $bundle) {
            Move-Item -LiteralPath $item.FullName -Destination $macOsDir
        }
        $ver = ([xml](Get-Content Directory.Build.props)).Project.PropertyGroup.Version
        @"
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>AgentRally</string>
  <key>CFBundleDisplayName</key><string>AgentRally</string>
  <key>CFBundleIdentifier</key><string>io.github.cc-error.agentrally</string>
  <key>CFBundleVersion</key><string>$ver</string>
  <key>CFBundleShortVersionString</key><string>$ver</string>
  <key>CFBundleExecutable</key><string>AgentRally</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>NSHighResolutionCapable</key><true/>
</dict>
</plist>
"@ | Set-Content (Join-Path $appRoot 'Contents/Info.plist') -Encoding utf8
        Move-Item -LiteralPath $appRoot -Destination $bundle
    }

    $archiveName = "AgentRally-$Rid.zip"
    [IO.Compression.ZipFile]::CreateFromDirectory($bundle, "$stage/$archiveName", 'NoCompression', $false)
    New-Item -ItemType Directory -Path dist -Force | Out-Null
    $hash = (Get-FileHash "$stage/$archiveName" -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $archiveName" | Set-Content "$stage/$archiveName.sha256" -Encoding ascii

    # Replace only package-owned files. Keep any unrelated portable-folder contents.
    $dist = (Resolve-Path -LiteralPath dist).Path
    $portable = Join-Path $dist "AgentRally-$Rid"
    $outputs = [ordered]@{}
    function Assert-PlainPath([string]$path) {
        if ((Test-Path -LiteralPath $path) -and ((Get-Item -LiteralPath $path -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Unexpected link at $path"
        }
    }
    Assert-PlainPath $dist
    if (!$ZipOnly) {
        Assert-PlainPath $portable
        $bundlePrefix = $bundle.TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
        foreach ($file in Get-ChildItem -LiteralPath $bundle -File -Recurse) {
            $relative = $file.FullName.Substring($bundlePrefix.Length)
            $targetPath = Join-Path $portable $relative
            New-Item -ItemType Directory -Path (Split-Path $targetPath) -Force | Out-Null
            $outputs[$targetPath] = $file.FullName
        }
    }
    $outputs["$dist/$archiveName"] = "$stage/$archiveName"
    $outputs["$dist/$archiveName.sha256"] = "$stage/$archiveName.sha256"
    $replaced = [Collections.Generic.Stack[object]]::new()
    try {
        foreach ($dest in $outputs.Keys) {
            Assert-PlainPath $dest
            $src = $outputs[$dest]
            $expected = (Get-FileHash -LiteralPath $src).Hash
            $backup = $null
            if ([IO.File]::Exists($dest)) {
                if ((Get-FileHash -LiteralPath $dest).Hash -eq $expected) { continue }
                $backup = Join-Path $stage ([guid]::NewGuid().ToString())
                [IO.File]::Replace($src, $dest, $backup)
            } else {
                [IO.File]::Move($src, $dest)
            }
            $replaced.Push(@{ Path = $dest; Backup = $backup; Source = $src })
            if ((Get-FileHash -LiteralPath $dest).Hash -ne $expected) { throw "Verification failed: $dest" }
        }
    } catch {
        while ($replaced.Count) {
            $item = $replaced.Pop()
            if ($item.Backup) { [IO.File]::Replace($item.Backup, $item.Path, $item.Source) }
            else { [IO.File]::Move($item.Path, $item.Source) }
        }
        throw
    }
    if (!$ZipOnly) { Write-Host "Updated and verified $portable" }
    Write-Host "Created dist/$archiveName ($hash)"
    # Only delete the temporary directory created in this invocation.
    $resolved = (Resolve-Path -LiteralPath $stage).Path
    if ((Split-Path $resolved) -eq (Join-Path $PSScriptRoot '.local') -and
        (Split-Path $resolved -Leaf) -match '^package-[0-9a-f-]{36}$') {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
} finally { Pop-Location }
