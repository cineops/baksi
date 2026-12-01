param(
    [Parameter(Mandatory = $false)]
    [string]$VersionTag = "v1.1.0",

    [Parameter(Mandatory = $false)]
    [string]$IdentityName = "CineOPS.CineOPSBAKSI",

    [Parameter(Mandatory = $false)]
    [string]$PublisherCn = "CN=3B4EE415-1B02-4C7E-A4B6-2EF5B22A5D22",

    [Parameter(Mandatory = $false)]
    [string]$PublisherDisplayName = "CineOPS",

    [Parameter(Mandatory = $false)]
    [string]$DisplayName = "CineOPS BAKSI",

    [Parameter(Mandatory = $false)]
    [string]$OutputMsix = ""
)

$ErrorActionPreference = "Stop"

$repoRoot = Resolve-Path (Join-Path $PSScriptRoot "..\..")
$msixTemplateDir = $PSScriptRoot

# Normalize version to 4-part Microsoft Store format (Major.Minor.Build.0)
$cleanVer = $VersionTag.Trim() -replace '^[vV]', '' -replace '-.*$', ''
$parts = $cleanVer.Split('.')
while ($parts.Count -lt 3) { $parts += "0" }
$storeVersion = "$($parts[0]).$($parts[1]).$($parts[2]).0"

if ([string]::IsNullOrWhiteSpace($OutputMsix)) {
    $artifactsDir = Join-Path $repoRoot "artifacts"
    New-Item -ItemType Directory -Force -Path $artifactsDir | Out-Null
    $OutputMsix = Join-Path $artifactsDir "CINEOPS-BAKSI-$VersionTag-win-x64.msix"
} else {
    $parentDir = Split-Path -Parent $OutputMsix
    if ($parentDir) { New-Item -ItemType Directory -Force -Path $parentDir | Out-Null }
}

if (-not $PublisherCn.StartsWith("CN=", [System.StringComparison]::OrdinalIgnoreCase)) {
    $PublisherCn = "CN=$PublisherCn"
}

Write-Host "============================================================" -ForegroundColor Cyan
Write-Host "  Building Microsoft Store MSIX Package ($storeVersion)" -ForegroundColor Cyan
Write-Host "  Identity Name : $IdentityName"
Write-Host "  Publisher CN  : $PublisherCn"
Write-Host "  Display Name  : $DisplayName ($PublisherDisplayName)"
Write-Host "============================================================" -ForegroundColor Cyan

# 1. Locate Windows 10/11 SDK tools (makepri.exe + makeappx.exe)
$sdkBinRoot = Join-Path ${env:ProgramFiles(x86)} "Windows Kits\10\bin"
if (-not (Test-Path $sdkBinRoot)) {
    throw "Windows SDK directory not found at: $sdkBinRoot"
}

$makeAppx = Get-ChildItem -Path $sdkBinRoot -Filter "makeappx.exe" -Recurse |
    Where-Object { $_.FullName -match "\\x64\\makeappx\.exe$" } |
    Sort-Object FullName -Descending |
    Select-Object -First 1

$makePri = Get-ChildItem -Path $sdkBinRoot -Filter "makepri.exe" -Recurse |
    Where-Object { $_.FullName -match "\\x64\\makepri\.exe$" } |
    Sort-Object FullName -Descending |
    Select-Object -First 1

if (-not $makeAppx -or -not $makePri) {
    throw "Could not find x64 makeappx.exe / makepri.exe under $sdkBinRoot"
}

Write-Host "Using MakePri : $($makePri.FullName)"
Write-Host "Using MakeAppx: $($makeAppx.FullName)"

# 2. Publish self-contained win-x64 layout (PublishSingleFile=false for MSIX / Store WACK compliance)
$publishMsixDir = Join-Path $repoRoot "publish\BAKSI-msix-publish"
if (Test-Path $publishMsixDir) { Remove-Item -Recurse -Force $publishMsixDir }

$csproj = Join-Path $repoRoot "src\CineOPS.Baksi\CineOPS.Baksi.csproj"
dotnet publish $csproj `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=false `
    -o $publishMsixDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish for MSIX failed ($LASTEXITCODE)" }

# 3. Prepare clean PRI resource staging folder (AppxManifest + Assets + Strings only)
$workRoot = Join-Path $repoRoot "publish\msix-work"
if (Test-Path $workRoot) { Remove-Item -Recurse -Force $workRoot }
$priStage  = Join-Path $workRoot "pri-stage"
$msixStage = Join-Path $workRoot "msix-layout"
New-Item -ItemType Directory -Force -Path $priStage | Out-Null
New-Item -ItemType Directory -Force -Path $msixStage | Out-Null

# Escape XML special characters in user-supplied manifest fields
function Escape-XmlAttr([string]$s) {
    return [System.Security.SecurityElement]::Escape($s)
}

$manifestRaw = Get-Content -Path (Join-Path $msixTemplateDir "AppxManifest.xml.template") -Raw -Encoding UTF8
$manifestXml = $manifestRaw `
    -replace '__IDENTITY_NAME__',          (Escape-XmlAttr $IdentityName) `
    -replace '__PUBLISHER_CN__',           (Escape-XmlAttr $PublisherCn) `
    -replace '__PUBLISHER_DISPLAY_NAME__', (Escape-XmlAttr $PublisherDisplayName) `
    -replace '__DISPLAY_NAME__',           (Escape-XmlAttr $DisplayName) `
    -replace '__APP_VERSION__',            (Escape-XmlAttr $storeVersion)

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText((Join-Path $priStage "AppxManifest.xml"), $manifestXml, $utf8NoBom)

Copy-Item -Path (Join-Path $msixTemplateDir "Assets")  -Destination (Join-Path $priStage "Assets")  -Recurse -Force
Copy-Item -Path (Join-Path $msixTemplateDir "Strings") -Destination (Join-Path $priStage "Strings") -Recurse -Force

$priConfig = Join-Path $workRoot "priconfig.xml"
& $makePri.FullName createconfig /cf "$priConfig" /dq en-US /pv 10.0.0 /o
if ($LASTEXITCODE -ne 0) { throw "makepri createconfig failed ($LASTEXITCODE)" }

$priOutFile = Join-Path $workRoot "resources.pri"
& $makePri.FullName new /pr "$priStage" /cf "$priConfig" /mn (Join-Path $priStage "AppxManifest.xml") /of "$priOutFile" /o
if ($LASTEXITCODE -ne 0) { throw "makepri new failed ($LASTEXITCODE)" }

# 4. Assemble final MSIX layout (published app + MSIX visual assets + AppxManifest.xml + resources.pri)
Copy-Item -Path (Join-Path $publishMsixDir "*") -Destination $msixStage -Recurse -Force
Get-ChildItem -Path $msixStage -Filter "*.pdb" -Recurse | Remove-Item -Force

$stageAssets = Join-Path $msixStage "Assets"
New-Item -ItemType Directory -Force -Path $stageAssets | Out-Null
Copy-Item -Path (Join-Path $msixTemplateDir "Assets\*.png") -Destination $stageAssets -Force
Copy-Item -Path (Join-Path $priStage "AppxManifest.xml") -Destination (Join-Path $msixStage "AppxManifest.xml") -Force
Copy-Item -Path $priOutFile -Destination (Join-Path $msixStage "resources.pri") -Force

# 5. Pack unsigned MSIX (Microsoft Store signs automatically upon submission)
& $makeAppx.FullName pack /d "$msixStage" /p "$OutputMsix" /o
if ($LASTEXITCODE -ne 0) { throw "makeappx pack failed ($LASTEXITCODE)" }

$msixItem = Get-Item $OutputMsix
$sizeMb = [Math]::Round($msixItem.Length / 1MB, 2)
Write-Host "[OK] MSIX package created: $($msixItem.FullName) ($sizeMb MB)" -ForegroundColor Green
