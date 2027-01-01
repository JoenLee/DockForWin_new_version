param([switch]$Settings, [switch]$Rebuild)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$dotnetDir = Join-Path $projectRoot 'tools\dotnet'
$srcDir = Join-Path $projectRoot 'src\DockForWindows'
$dataDir = Join-Path $projectRoot 'data'
$env:DOCKFORWINDOWS_DATA = $dataDir
$env:DOTNET_ROOT = $dotnetDir
$outDir = Join-Path $srcDir 'bin\Release\net10.0-windows'
$exePath = Join-Path $outDir 'DockForWindows.exe'
$dllPath = Join-Path $outDir 'DockForWindows.dll'

function Test-NeedsBuild([string]$targetFile, [string]$sourceRoot) {
    if (-not (Test-Path $targetFile)) { return $true }
    $builtTime = (Get-Item $targetFile).LastWriteTimeUtc
    $newer = Get-ChildItem -Path $sourceRoot -Recurse -File -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' -and $_.LastWriteTimeUtc -gt $builtTime } |
        Select-Object -First 1
    return $null -ne $newer
}

function Stop-RunningDock([string]$exeToSignal, [string]$dllToSignal, [string]$dotnetPath) {
    $runningExe = @(Get-Process -Name 'DockForWindows' -ErrorAction SilentlyContinue)
    $runningDotnet = @(Get-CimInstance Win32_Process -Filter "Name='dotnet.exe'" -ErrorAction SilentlyContinue | Where-Object { $_.CommandLine -like '*DockForWindows.dll*' })
    if ($runningExe.Count -eq 0 -and $runningDotnet.Count -eq 0) { return }
    if (Test-Path $exeToSignal) {
        try { Start-Process -FilePath $exeToSignal -ArgumentList '--shutdown' -WorkingDirectory $projectRoot -NoNewWindow -Wait -ErrorAction SilentlyContinue } catch {}
    } elseif (Test-Path $dllToSignal) {
        try { Start-Process -FilePath $dotnetPath -ArgumentList @($dllToSignal, '--shutdown') -WorkingDirectory $projectRoot -WindowStyle Hidden -Wait -ErrorAction SilentlyContinue } catch {}
    }
    $deadline = (Get-Date).AddSeconds(3)
    while ((Get-Date) -lt $deadline) {
        $leftExe = @(Get-Process -Name 'DockForWindows' -ErrorAction SilentlyContinue)
        $leftDotnet = @(Get-CimInstance Win32_Process -Filter "Name='dotnet.exe'" -ErrorAction SilentlyContinue | Where-Object { $_.CommandLine -like '*DockForWindows.dll*' })
        if ($leftExe.Count -eq 0 -and $leftDotnet.Count -eq 0) { return }
        Start-Sleep -Milliseconds 120
    }
    Get-Process -Name 'DockForWindows' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    foreach ($p in @(Get-CimInstance Win32_Process -Filter "Name='dotnet.exe'" -ErrorAction SilentlyContinue | Where-Object { $_.CommandLine -like '*DockForWindows.dll*' })) {
        Stop-Process -Id $p.ProcessId -Force -ErrorAction SilentlyContinue
    }
    Start-Sleep -Milliseconds 250
}

$hasPkg = $false
try { $hasPkg = $null -ne (Get-AppxPackage -Name 'DockForWindows.Desktop' -ErrorAction SilentlyContinue) } catch {}
$dotnetExe = Join-Path $dotnetDir 'dotnet.exe'

if ($hasPkg) {
    $isRunning = $null -ne (Get-Process -Name 'DockForWindows' -ErrorAction SilentlyContinue)
    $needsBuild = $Rebuild -or (-not ($Settings -and $isRunning -and (Test-Path $exePath)) -and (Test-NeedsBuild $exePath $srcDir))
    if ($needsBuild) {
        Stop-RunningDock $exePath $dllPath $dotnetExe
        $env:DOTNET_CLI_HOME = Join-Path $projectRoot 'tools\.cli'
        $env:NUGET_PACKAGES = Join-Path $projectRoot 'tools\.nuget'
        $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
        $env:DOTNET_NOLOGO = '1'
        & (Join-Path $PSScriptRoot 'Compile-Shaders.ps1')
        & $dotnetExe build (Join-Path $srcDir 'DockForWindows.csproj') -c Release -p:UseAppHost=true --nologo
        if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
    }
    $runArguments = @('--data-directory', $dataDir)
    if ($Settings) { $runArguments += '--settings' }
    Start-Process -FilePath $exePath -ArgumentList $runArguments -WorkingDirectory $projectRoot
} else {
    $isRunning = (@(Get-CimInstance Win32_Process -Filter "Name='dotnet.exe'" -ErrorAction SilentlyContinue | Where-Object { $_.CommandLine -like '*DockForWindows.dll*' }).Count -gt 0)
    $needsBuild = $Rebuild -or (-not ($Settings -and $isRunning -and (Test-Path $dllPath)) -and (Test-NeedsBuild $dllPath $srcDir))
    if ($needsBuild) {
        Stop-RunningDock $exePath $dllPath $dotnetExe
        & (Join-Path $PSScriptRoot 'Build.ps1') -Configuration Release
    }
    $runArguments = @($dllPath, '--data-directory', $dataDir)
    if ($Settings) { $runArguments += '--settings' }
    Start-Process -FilePath $dotnetExe -ArgumentList $runArguments -WorkingDirectory $projectRoot -WindowStyle Hidden
}
