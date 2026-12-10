<#
.SYNOPSIS
    Publishes WakeDashboard as a standalone single-file executable for Windows 11 (win-x64)
    and bundles an Install-OnWindows11.ps1 shortcut installer into publish/win-x64/.
#>
[CmdletBinding()]
param(
    [string]$OutputDir
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$repoRoot = Resolve-Path (Join-Path $PSScriptRoot "..")
if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $repoRoot "publish\win-x64"
}
$projectPath = Join-Path $repoRoot "src\WakeDashboard\WakeDashboard.csproj"
$resolvedOut = [System.IO.Path]::GetFullPath($OutputDir)

Write-Host "Publishing WakeDashboard (self-contained win-x64 single-file)..." -ForegroundColor Cyan
if (Test-Path $resolvedOut) {
    Get-ChildItem -Path $resolvedOut -Filter "*.pdb" -ErrorAction SilentlyContinue | Remove-Item -Force
}

dotnet publish $projectPath `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    -o $resolvedOut

if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

$installScript = @'
<#
.SYNOPSIS
    Installs WakeDashboard.exe into %LocalAppData%\WakeDashboard on your Windows 11 PC
    and creates Start Menu and Desktop shortcuts.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = "Stop"
$installDir = Join-Path $env:LocalAppData "WakeDashboard"
New-Item -ItemType Directory -Path $installDir -Force | Out-Null

$sourceExe = Join-Path $PSScriptRoot "WakeDashboard.exe"
if (-not (Test-Path $sourceExe)) {
    throw "WakeDashboard.exe not found next to this script."
}

$targetExe = Join-Path $installDir "WakeDashboard.exe"
Copy-Item -Path $sourceExe -Destination $targetExe -Force

# If windows-pc-config.json is alongside the installer and no settings exist yet, seed %AppData%\WakeDashboard\settings.json
$configSource = Join-Path $PSScriptRoot "windows-pc-config.json"
$appDataDir = Join-Path $env:AppData "WakeDashboard"
$settingsTarget = Join-Path $appDataDir "settings.json"
if ((Test-Path $configSource) -and -not (Test-Path $settingsTarget)) {
    New-Item -ItemType Directory -Path $appDataDir -Force | Out-Null
    Copy-Item -Path $configSource -Destination $settingsTarget -Force
    Write-Host "Imported windows-pc-config.json into $settingsTarget" -ForegroundColor Green
}

$shell = New-Object -ComObject WScript.Shell
$startMenuDir = Join-Path $env:AppData "Microsoft\Windows\Start Menu\Programs"
foreach ($shortcutDir in @($startMenuDir, [Environment]::GetFolderPath("Desktop"))) {
    $shortcutPath = Join-Path $shortcutDir "Wake-on-LAN Dashboard.lnk"
    $shortcut = $shell.CreateShortcut($shortcutPath)
    $shortcut.TargetPath = $targetExe
    $shortcut.IconLocation = "$targetExe,0"
    $shortcut.WorkingDirectory = $installDir
    $shortcut.Description = "Wake-on-LAN Dashboard for windows-pc"
    $shortcut.Save()
}

Write-Host "Installed WakeDashboard to $targetExe with Start Menu & Desktop shortcuts!" -ForegroundColor Green
Start-Process -FilePath $targetExe
'@

Set-Content -Path (Join-Path $resolvedOut "Install-OnWindows11.ps1") -Value $installScript -Encoding UTF8

Write-Host "Publish complete: $resolvedOut" -ForegroundColor Green
