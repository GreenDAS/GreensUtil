# Publishes a GitHub Release of greensutil, so players and modders can download GreensUtil.dll
# ready to use. The README's download link (releases/latest/download/GreensUtil.zip) always points
# at the newest release.
#
# Usage, in PowerShell in this folder:
#   .\publish-release.ps1 -Version 1.2.0            build, zip and publish release v1.2.0
#   .\publish-release.ps1 -Version 1.2.0 -ZipOnly   only make dist\GreensUtil.zip (nothing uploaded)
#
# Commit and push your code first. The release is tagged on the commit that is on GitHub, so the
# DLL in the release always matches the source there; the script stops if they differ.
#
# The zip holds: GreensUtil.dll, GreensUtil.xml (the /// comments, for modders' editors),
# 0Harmony.dll, README.txt, LICENSE.txt, THIRD-PARTY-NOTICES.txt, 0Harmony-LICENSE.txt and
# built-for.txt (the game build it was compiled against). No game files, ever.
#
# The plugins' own publish-release.ps1 copy ..\GreensUtil\bin\Release\GreensUtil.dll into their
# zips, so after this script runs they ship the same build as this release.
param(
    [Parameter(Mandatory = $true)][string]$Version,
    [switch]$ZipOnly
)
$ErrorActionPreference = "Stop"
$repo = $PSScriptRoot
$name = "GreensUtil"

# Notes in the zip are plain .txt files (players may have nothing that shows Markdown).
function ConvertTo-PlainText([string]$markdown) {
    $lines = foreach ($line in ($markdown -replace "`r`n", "`n") -split "`n") {
        if ($line -match '^\s*```') { continue }
        $line = [regex]::Replace($line, '\[([^\]]+)\]\((#[^)]*)\)', '$1')
        $line = [regex]::Replace($line, '\[([^\]]+)\]\(([^)]+)\)', '$1 ($2)')
        $line = $line.Replace('**', '').Replace('`', '')
        if ($line -match '^(#{1,6})\s+(.*)$') {
            $title = $Matches[2]
            $title
            $(if ($Matches[1].Length -eq 1) { '=' } else { '-' }) * $title.Length
        } else { $line }
    }
    return ($lines -join "`r`n")
}

if (-not $ZipOnly) {
    if (git -C $repo status --porcelain) { throw "There are uncommitted changes. Commit and push them first." }
    git -C $repo fetch -q origin main
    if ((git -C $repo rev-parse HEAD) -ne (git -C $repo rev-parse origin/main)) {
        throw "This folder and GitHub's main branch differ. Push (or pull) first."
    }
}

# 1. Build Release.
dotnet build $repo -c Release --nologo -v q
if ($LASTEXITCODE -ne 0) { throw "Release build failed" }
$bin = Join-Path $repo "bin\Release"

# 2. Collect the files in an empty temporary folder.
$dist = Join-Path $repo "dist"
$stage = Join-Path $dist "release-stage"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory $stage | Out-Null

Copy-Item (Join-Path $bin "$name.dll") $stage
Copy-Item (Join-Path $bin "$name.xml") $stage
Copy-Item (Join-Path $bin "0Harmony.dll") $stage
$harmonyLicense = Join-Path $repo "tools\0Harmony-LICENSE.txt"
if (-not (Test-Path $harmonyLicense)) { throw "tools\0Harmony-LICENSE.txt is missing; it must ship with 0Harmony.dll." }
Copy-Item $harmonyLicense $stage
$readme = ConvertTo-PlainText (Get-Content (Join-Path $repo "README.md") -Raw -Encoding UTF8)
[IO.File]::WriteAllText((Join-Path $stage "README.txt"), $readme, (New-Object Text.UTF8Encoding $false))
Copy-Item (Join-Path $repo "LICENSE") (Join-Path $stage "LICENSE.txt")
Copy-Item (Join-Path $repo "THIRD-PARTY-NOTICES.txt") $stage

$props = Join-Path $repo "Game2Dir.local.props"
if (Test-Path $props) {
    $game2 = ([xml](Get-Content $props -Raw)).Project.PropertyGroup.Game2Dir
    $sim = Join-Path $game2 "Game2.Simulation.dll"
    if (Test-Path $sim) {
        Set-Content (Join-Path $stage "built-for.txt") (Get-Item $sim).VersionInfo.FileVersion -Encoding ascii
    }
}

# 3. Never publish game files.
$gameFiles = Get-ChildItem $stage -File | Where-Object { $_.Name -match '^(Game2|VRage|Avalonia|SpaceEngineers)' }
if ($gameFiles) { throw "Game files found - they must never be published: $($gameFiles.Name -join ', ')" }

# 4. Zip with plain entry names.
$zip = Join-Path $dist "$name.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::Open($zip, 'Create')
try {
    foreach ($f in Get-ChildItem $stage -File) {
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $f.FullName, $f.Name) | Out-Null
    }
} finally { $archive.Dispose() }
Write-Host "$zip made with:"
Get-ChildItem $stage -File | ForEach-Object { Write-Host ("  {0,-24} {1,9:N0} bytes" -f $_.Name, $_.Length) }
$builtFor = if (Test-Path (Join-Path $stage "built-for.txt")) { (Get-Content (Join-Path $stage "built-for.txt")).Trim() } else { "" }
Remove-Item $stage -Recurse -Force
if ($ZipOnly) { return }

# 5. Publish, signing in with the GitHub sign-in git already saved on this PC.
$remote = git -C $repo remote get-url origin
if ($remote -notmatch 'github\.com[/:]([^/]+/[^/]+?)(\.git)?$') { throw "origin is not a GitHub repo: $remote" }
$slug = $Matches[1]

$request = [IO.Path]::GetTempFileName()
[IO.File]::WriteAllText($request, "protocol=https`nhost=github.com`n`n", (New-Object Text.ASCIIEncoding))
$cred = cmd /c "git credential fill < `"$request`""
Remove-Item $request
$token = ($cred | Where-Object { $_ -like 'password=*' } | Select-Object -First 1) -replace '^password=', ''
if (-not $token) { throw "No saved GitHub sign-in found. Push once with git so it signs you in, then try again." }

[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$headers = @{ Authorization = "token $token"; Accept = "application/vnd.github+json"; "User-Agent" = "$name-publish-release" }
$tag = "v$Version"
$builtLine = if ($builtFor) { " (game build $builtFor)" } else { "" }
$body = @{
    tag_name         = $tag
    target_commitish = (git -C $repo rev-parse HEAD)
    name             = "$name $tag"
    body             = "Ready to use: download **$name.zip** below, unzip it, and follow the steps in README.txt.`n`n" +
                       "greensutil is the shared helper plugin every GreenDAS plugin needs. Put **GreensUtil.dll first** in the game's ``-plugins:`` launch option, before the plugins that use it. Every GreenDAS plugin zip also includes a copy.`n`n" +
                       "Built for the Space Engineers 2 multiplayer playtest$builtLine. Not tested in game yet."
} | ConvertTo-Json
$release = Invoke-RestMethod -Method Post -Uri "https://api.github.com/repos/$slug/releases" -Headers $headers -Body $body -ContentType "application/json"
Invoke-RestMethod -Method Post -Uri "https://uploads.github.com/repos/$slug/releases/$($release.id)/assets?name=$name.zip" `
    -Headers $headers -InFile $zip -ContentType "application/zip" | Out-Null
Write-Host "Published $($release.html_url)"
