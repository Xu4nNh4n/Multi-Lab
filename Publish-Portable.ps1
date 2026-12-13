param([switch]$SkipVerification)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    # Public Microsoft build/runtime packages only. No application user data is
    # copied, enumerated or embedded anywhere in this packaging workflow.
    dotnet restore RobloxMultiLab.csproj -r win-x64 -p:SelfContained=true -p:PublishSingleFile=true --source https://api.nuget.org/v3/index.json --disable-parallel
    if ($LASTEXITCODE) { throw 'Portable dependency restore failed' }

    $assetMap = Get-Content -LiteralPath 'obj\project.assets.json' -Raw | ConvertFrom-Json -AsHashtable
    $noticesDirectory = Join-Path $PSScriptRoot 'assets\notices'
    [void][IO.Directory]::CreateDirectory($noticesDirectory)
    foreach ($packageName in @('Microsoft.NETCore.App.Runtime.win-x64', 'Microsoft.WindowsDesktop.App.Runtime.win-x64')) {
        $runtimeDependency = @($assetMap.project.frameworks.Values | ForEach-Object { $_.downloadDependencies } | Where-Object { $_.name -eq $packageName })
        if ($runtimeDependency.Count -ne 1) { throw "Expected one runtime package for $packageName" }
        $runtimeVersion = ([string]$runtimeDependency[0].version).Trim('[', ']').Split(',')[0].Trim()
        $relativePackage = $packageName.ToLowerInvariant() + '/' + $runtimeVersion
        $packageDirectory = $null
        foreach ($packageRoot in $assetMap.packageFolders.Keys) {
            $candidateDirectory = Join-Path $packageRoot $relativePackage
            if (Test-Path -LiteralPath $candidateDirectory) { $packageDirectory = $candidateDirectory; break }
        }
        if (-not $packageDirectory) { throw "Runtime package missing: $packageName" }
        foreach ($noticeName in @('LICENSE.TXT', 'LICENSE', 'THIRD-PARTY-NOTICES.TXT')) {
            $noticeSource = Join-Path $packageDirectory $noticeName
            if (Test-Path -LiteralPath $noticeSource) {
                $noticeDestination = Join-Path $noticesDirectory ($packageName + '-' + $noticeName + '.txt')
                Copy-Item -LiteralPath $noticeSource -Destination $noticeDestination
            }
        }
    }

    [xml]$projectData = Get-Content -LiteralPath 'RobloxMultiLab.csproj' -Raw
    $releaseVersion = [string]$projectData.Project.PropertyGroup.Version
    $stagingDirectory = Join-Path $PSScriptRoot ('release\.staging-' + [Guid]::NewGuid().ToString('N'))
    dotnet publish RobloxMultiLab.csproj -c Release -r win-x64 --self-contained true --no-restore -p:PublishProfile=PortableWinX64 -o $stagingDirectory
    if ($LASTEXITCODE) { throw 'Portable publish failed' }
    $publishedFiles = @(Get-ChildItem -LiteralPath $stagingDirectory -File)
    if ($publishedFiles.Count -ne 1 -or $publishedFiles[0].Name -ne 'RobloxMultiLab.exe') {
        throw 'Expected exactly one EXE. Inspect portable staging output before release.'
    }

    $verificationReport = Join-Path $PSScriptRoot ('artifacts\portable-self-tests-' + $releaseVersion + '.txt')
    if (-not $SkipVerification) {
        # The fresh directory contains only the EXE. For this child process and
        # its own test workers, point .NET host discovery to an empty directory.
        # Self-contained startup must succeed without the machine's .NET install.
        $verificationStart = [Diagnostics.ProcessStartInfo]::new($publishedFiles[0].FullName)
        $verificationStart.UseShellExecute = $false
        $verificationStart.CreateNoWindow = $true
        $verificationStart.WindowStyle = [Diagnostics.ProcessWindowStyle]::Hidden
        $verificationStart.WorkingDirectory = $stagingDirectory
        [void]$verificationStart.ArgumentList.Add('--self-test')
        [void]$verificationStart.ArgumentList.Add($verificationReport)
        $missingRuntime = Join-Path $stagingDirectory 'no-global-dotnet'
        $verificationStart.Environment['DOTNET_ROOT'] = $missingRuntime
        $verificationStart.Environment['DOTNET_ROOT_X64'] = $missingRuntime
        $verificationStart.Environment['DOTNET_MULTILEVEL_LOOKUP'] = '0'
        $verificationStart.Environment['DOTNET_ROLL_FORWARD'] = 'Disable'
        $verificationProcess = [Diagnostics.Process]::Start($verificationStart)
        try {
            if (-not $verificationProcess.WaitForExit(60000)) { throw 'Portable verification exceeded 60 seconds; inspect its process/report.' }
            if ($verificationProcess.ExitCode) { throw "Portable verification failed. See $verificationReport" }
        } finally { $verificationProcess.Dispose() }
    }

    $releaseDirectory = Join-Path $PSScriptRoot ('release\' + $releaseVersion + '-win-x64')
    [void][IO.Directory]::CreateDirectory($releaseDirectory)
    $releaseExe = Join-Path $releaseDirectory 'RobloxMultiLab.exe'
    Copy-Item -LiteralPath $publishedFiles[0].FullName -Destination $releaseExe
    $digest = (Get-FileHash -LiteralPath $releaseExe -Algorithm SHA256).Hash.ToLowerInvariant()
    $manifest = [ordered]@{
        Version = $releaseVersion; RuntimeIdentifier = 'win-x64'; SelfContained = $true; SingleFile = $true
        File = $releaseExe; Bytes = (Get-Item -LiteralPath $releaseExe).Length; Sha256 = $digest
        RuntimePackages = @($assetMap.project.frameworks.Values | ForEach-Object { $_.downloadDependencies } | Where-Object { $_.name -match '^Microsoft\.(NETCore|WindowsDesktop)\.App\.Runtime\.win-x64$' } | ForEach-Object { $_.name + '/' + $_.version })
        PersonalUserDataIncluded = $false; Verification = if ($SkipVerification) { 'Skipped' } else { $verificationReport }
    }
    $manifest | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $PSScriptRoot ('artifacts\portable-release-' + $releaseVersion + '.json')) -Encoding UTF8
    "$digest  RobloxMultiLab.exe" | Set-Content -LiteralPath (Join-Path $PSScriptRoot ('artifacts\portable-release-' + $releaseVersion + '.sha256')) -Encoding ASCII
    if (-not $SkipVerification) { Get-Content -LiteralPath $verificationReport -Tail 2 }
    Write-Output "Portable EXE: $releaseExe"
    Write-Output ('Size: {0:N1} MiB' -f ((Get-Item -LiteralPath $releaseExe).Length / 1MB))
} finally { Pop-Location }
