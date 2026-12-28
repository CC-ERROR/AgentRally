[CmdletBinding()]
param([ValidatePattern('^8\.0\.\d+$')][string]$RuntimeVersion, [switch]$ZipOnly)

$ErrorActionPreference = 'Stop'
if ([Environment]::OSVersion.Platform -ne 'Win32NT') { throw 'Packaging the WPF application requires Windows.' }
Add-Type -AssemblyName System.IO.Compression.FileSystem
Push-Location $PSScriptRoot
try {
    # A new staging directory prevents old builds and local data from entering a release.
    $stage = Join-Path $PSScriptRoot ('.local/package-' + [guid]::NewGuid())
    $bundle = Join-Path $stage 'bundle'
    New-Item -ItemType Directory -Path $bundle -Force | Out-Null
    $options = @('-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true',
                 '-p:EnableCompressionInSingleFile=true', '-p:DebugType=None')
    if ($RuntimeVersion) { $options += "-p:RuntimeFrameworkVersion=$RuntimeVersion" }
    foreach ($project in 'Cli','Desktop') {
        $out = Join-Path $stage $project
        if ($project -eq 'Desktop') {
            $cliHash = (Get-FileHash -LiteralPath "$bundle/agent-rally-cli.exe" -Algorithm SHA256).Hash
            $options += "-p:PublishedCliHash=$cliHash"
        }
        dotnet publish $project -c Release -r win-x64 --self-contained true @options -o $out
        if ($LASTEXITCODE) { throw "Publish failed: $project" }
        $exe = if ($project -eq 'Desktop') { 'AgentRally.exe' } else { 'agent-rally-cli.exe' }
        Move-Item -LiteralPath (Join-Path $out $exe) -Destination $bundle
    }

    Copy-Item -LiteralPath LICENSE -Destination $bundle
    $files = @(
        'notices/WPF-UI.md','notices/WPF-UI.txt','notices/Toolkit.md','notices/Toolkit.txt',
        'notices/README.md','notices/Markdig.txt','notices/Apache-2.0.txt','notices/Microsoft.Data.Sqlite.txt')
    foreach ($file in $files) {
        $dest = Join-Path $bundle $file
        New-Item -ItemType Directory -Path (Split-Path $dest) -Force | Out-Null
        Copy-Item -LiteralPath $file -Destination $dest
    }

    $assets = Get-Content Desktop/obj/project.assets.json -Raw | ConvertFrom-Json
    function Find-RuntimePack([string]$name) {
        $pack = $assets.project.frameworks.PSObject.Properties.Value.downloadDependencies | Where-Object name -EQ $name
        if (!$pack) { throw "Runtime pack not found: $name" }
        $version = $pack.version.TrimStart('[').Split(',')[0]
        foreach ($base in $assets.packageFolders.PSObject.Properties.Name) {
            $path = [IO.Path]::Combine($base, $name.ToLowerInvariant(), $version)
            if (Test-Path -LiteralPath $path) { return $path }
        }
        throw "Missing runtime notices for $name"
    }
    $core = Find-RuntimePack 'Microsoft.NETCore.App.Runtime.win-x64'
    $wpf = Find-RuntimePack 'Microsoft.WindowsDesktop.App.Runtime.win-x64'
    Copy-Item "$core/LICENSE.TXT" "$bundle/notices/dotnet.txt"
    Copy-Item "$core/THIRD-PARTY-NOTICES.TXT" "$bundle/notices/dotnet-third-party.txt"
    Copy-Item "$wpf/LICENSE" "$bundle/notices/windowsdesktop.txt"

    $name = 'AgentRally-win-x64.zip'
    [IO.Compression.ZipFile]::CreateFromDirectory($bundle, "$stage/$name", 'NoCompression', $false)
    New-Item -ItemType Directory -Path dist -Force | Out-Null
    $hash = (Get-FileHash "$stage/$name" -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $name" | Set-Content "$stage/$name.sha256" -Encoding ascii

    # Replace only package-owned files. Keep any unrelated portable-folder contents.
    $dist = (Resolve-Path -LiteralPath dist).Path
    $portable = Join-Path $dist 'AgentRally-win-x64'
    $outputs = [ordered]@{}
    function Assert-PlainPath([string]$path) {
        if ((Test-Path -LiteralPath $path) -and ((Get-Item -LiteralPath $path -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Unexpected link at $path"
        }
    }
    Assert-PlainPath $dist
    if (!$ZipOnly) {
        Assert-PlainPath $portable
        Assert-PlainPath "$portable/notices"
        New-Item -ItemType Directory -Path "$portable/notices" -Force | Out-Null
        $bundlePrefix = $bundle.TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
        foreach ($file in Get-ChildItem -LiteralPath $bundle -File -Recurse) {
            $relative = $file.FullName.Substring($bundlePrefix.Length)
            $outputs[(Join-Path $portable $relative)] = $file.FullName
        }
    }
    $outputs["$dist/$name"] = "$stage/$name"
    $outputs["$dist/$name.sha256"] = "$stage/$name.sha256"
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
    Write-Host "Created dist/$name ($hash)"
    # Only delete the temporary directory created in this invocation.
    $resolved = (Resolve-Path -LiteralPath $stage).Path
    if ((Split-Path $resolved) -eq (Join-Path $PSScriptRoot '.local') -and
        (Split-Path $resolved -Leaf) -match '^package-[0-9a-f-]{36}$') {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
} finally { Pop-Location }
