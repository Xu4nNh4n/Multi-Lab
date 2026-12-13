$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    dotnet restore RobloxMultiLab.csproj --configfile NuGet.Config
    if ($LASTEXITCODE) { throw 'Restore failed' }
    dotnet build RobloxMultiLab.csproj -c Release --no-restore
    if ($LASTEXITCODE) { throw 'Build failed' }
    $output = Join-Path $PSScriptRoot 'bin\Release\net10.0-windows'
    $report = Join-Path $PSScriptRoot 'artifacts\self-tests.txt'
    $test = Start-Process -FilePath (Join-Path $output 'RobloxMultiLab.exe') -ArgumentList @('--self-test', ('"' + $report + '"')) -WindowStyle Hidden -Wait -PassThru
    if ($test.ExitCode) { throw "Tests failed. See $report" }
    $hash = (Get-FileHash (Join-Path $output 'RobloxMultiLab.dll') -Algorithm SHA256).Hash.Substring(0, 8).ToLower()
    [xml]$projectFile = Get-Content (Join-Path $PSScriptRoot 'RobloxMultiLab.csproj') -Raw
    $version = [string]$projectFile.Project.PropertyGroup.Version
    $dist = Join-Path $PSScriptRoot ('dist\' + $version + '-' + $hash)
    dotnet publish RobloxMultiLab.csproj -c Release --no-restore --self-contained false -o $dist
    if ($LASTEXITCODE) { throw 'Publish failed' }
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'THIRD-PARTY-NOTICES.md') -Destination $dist
    $shortcutUpdate = Start-Process -FilePath (Join-Path $dist 'RobloxMultiLab.exe') -ArgumentList '--update-desktop-shortcut' -WindowStyle Hidden -Wait -PassThru
    if ($shortcutUpdate.ExitCode) { Write-Warning 'Desktop shortcut was not updated; use Settings > Update desktop icon.' }
    @('@echo off', ('start "" "%~dp0dist\' + $version + '-' + $hash + '\RobloxMultiLab.exe"')) | Set-Content (Join-Path $PSScriptRoot 'Run.cmd') -Encoding ASCII
    @('@echo off', ('start "" "%~dp0dist\' + $version + '-' + $hash + '\RobloxMultiLab.exe" --memory')) | Set-Content (Join-Path $PSScriptRoot 'Memory.cmd') -Encoding ASCII
    @('@echo off', ('start "" "%~dp0dist\' + $version + '-' + $hash + '\RobloxMultiLab.exe" --accounts')) | Set-Content (Join-Path $PSScriptRoot 'Accounts.cmd') -Encoding ASCII
    @('@echo off', ('start "" "%~dp0dist\' + $version + '-' + $hash + '\RobloxMultiLab.exe" --preview')) | Set-Content (Join-Path $PSScriptRoot 'Preview.cmd') -Encoding ASCII
    @('@echo off', ('start "" "%~dp0dist\' + $version + '-' + $hash + '\RobloxMultiLab.exe" --anti-afk')) | Set-Content (Join-Path $PSScriptRoot 'AntiAfk.cmd') -Encoding ASCII
    @('@echo off', ('start "" "%~dp0dist\' + $version + '-' + $hash + '\RobloxMultiLab.exe" --anti-afk-background')) | Set-Content (Join-Path $PSScriptRoot 'BackgroundAfk.cmd') -Encoding ASCII
    Get-ChildItem $dist -File | Get-FileHash -Algorithm SHA256 | Format-Table Hash, Path -AutoSize | Out-String -Width 260 | Set-Content (Join-Path $PSScriptRoot 'artifacts\sha256.txt')
    Get-Content $report
    Write-Output "Packaged $dist"
} finally { Pop-Location }
