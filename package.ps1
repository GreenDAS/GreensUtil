# Builds Release and zips what a player or modder needs:
#   GreensUtil.dll, GreensUtil.xml (the code comments, for modders' editors), 0Harmony.dll,
#   README.txt, LICENSE.txt, THIRD-PARTY-NOTICES.txt, 0Harmony-LICENSE.txt, built-for.txt
# Output: dist\GreensUtil_v<version>.zip
param([string]$Version = "1.0.0")
$ErrorActionPreference = "Stop"
$repo = $PSScriptRoot
$name = "GreensUtil"

dotnet build $repo -c Release --nologo -v q
if ($LASTEXITCODE -ne 0) { throw "Release build failed" }

$dist = Join-Path $repo "dist"
$stage = Join-Path $dist "stage"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force $stage | Out-Null

Copy-Item (Join-Path $repo "bin\Release\$name.dll") $stage
Copy-Item (Join-Path $repo "bin\Release\$name.xml") $stage
Copy-Item (Join-Path $repo "bin\Release\0Harmony.dll") $stage
Copy-Item (Join-Path $repo "README.md") (Join-Path $stage "README.txt")
Copy-Item (Join-Path $repo "LICENSE") (Join-Path $stage "LICENSE.txt")
Copy-Item (Join-Path $repo "THIRD-PARTY-NOTICES.txt") $stage
# Harmony is MIT: its licence text must travel with 0Harmony.dll.
Copy-Item (Join-Path $repo "tools\0Harmony-LICENSE.txt") $stage

# The game build the DLL was compiled against, for the Plugin Hub's "built for" grouping.
$props = Join-Path $repo "Game2Dir.local.props"
if (Test-Path $props) {
    $game2 = ([xml](Get-Content $props -Raw)).Project.PropertyGroup.Game2Dir
    $sim = Join-Path $game2 "Game2.Simulation.dll"
    if (Test-Path $sim) {
        Set-Content (Join-Path $stage "built-for.txt") (Get-Item $sim).VersionInfo.FileVersion -Encoding ascii
    }
}

$zip = Join-Path $dist "${name}_v$Version.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
# Forward-slash entry names (Compress-Archive in PowerShell 5.1 writes backslashes).
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$stageFull = (Get-Item $stage).FullName
$archive = [IO.Compression.ZipFile]::Open($zip, 'Create')
try {
    foreach ($f in Get-ChildItem $stageFull -Recurse -File) {
        $entry = $f.FullName.Substring($stageFull.Length + 1).Replace('\', '/')
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $f.FullName, $entry) | Out-Null
    }
} finally { $archive.Dispose() }
Remove-Item $stage -Recurse -Force
Write-Host "Package created: $zip"
