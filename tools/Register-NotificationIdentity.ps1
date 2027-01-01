param(
    [switch]$Signed,
    [switch]$BuildOnly
)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$env:DOTNET_CLI_HOME = Join-Path $projectRoot 'tools\.cli'
$env:NUGET_PACKAGES = Join-Path $projectRoot 'tools\.nuget'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$dotnetExe = Join-Path $projectRoot 'tools\dotnet\dotnet.exe'
$srcDir = Join-Path $projectRoot 'src\DockForWindows'
$outDir = Join-Path $srcDir 'bin\Release\net10.0-windows'
$manifest = Join-Path $outDir 'Package\AppxManifest.xml'
$exe = Join-Path $outDir 'DockForWindows.exe'

function Stop-RunningDock {
    $runningExe = @(Get-Process -Name 'DockForWindows' -ErrorAction SilentlyContinue)
    $runningDotnet = @(Get-CimInstance Win32_Process -Filter "Name='dotnet.exe'" -ErrorAction SilentlyContinue | Where-Object { $_.CommandLine -like '*DockForWindows.dll*' })
    if ($runningExe.Count -eq 0 -and $runningDotnet.Count -eq 0) { return }
    if (Test-Path $exe) {
        try { Start-Process -FilePath $exe -ArgumentList '--shutdown' -WorkingDirectory $projectRoot -NoNewWindow -Wait -ErrorAction SilentlyContinue } catch {}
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

function Find-SdkTool([string]$toolName) {
    $cmd = Get-Command $toolName -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    $searchRoots = @(
        'C:\Program Files (x86)\Windows Kits\10\bin',
        (Join-Path $env:USERPROFILE '.nuget\packages\microsoft.windows.sdk.buildtools')
    )
    foreach ($drive in @('C:', 'D:', 'E:')) {
        $vsNuget = Join-Path $drive 'VS\Shared\NuGetPackages\microsoft.windows.sdk.buildtools'
        if (Test-Path $vsNuget) { $searchRoots += $vsNuget }
    }
    foreach ($root in $searchRoots) {
        if (-not (Test-Path $root)) { continue }
        $hit = Get-ChildItem -Path $root -Recurse -Filter $toolName -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match '\\x64\\' } |
            Sort-Object FullName -Descending |
            Select-Object -First 1
        if ($hit) { return $hit.FullName }
    }
    return $null
}

Stop-RunningDock
& (Join-Path $PSScriptRoot 'Compile-Shaders.ps1')
& $dotnetExe build (Join-Path $srcDir 'DockForWindows.csproj') -c Release -p:UseAppHost=true --nologo
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }

if (!(Test-Path -LiteralPath $manifest) -or !(Test-Path -LiteralPath $exe)) {
    throw "Missing manifest or DockForWindows.exe in $outDir"
}

$devMode = 0
try { $devMode = [int](Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock' -ErrorAction SilentlyContinue).AllowDevelopmentWithoutDevLicense } catch {}

if ($Signed -or $devMode -ne 1) {
    $makeappx = Find-SdkTool 'makeappx.exe'
    $signtool = Find-SdkTool 'signtool.exe'
    if ($makeappx -and $signtool) {
        $pkgWorkDir = Join-Path $srcDir 'obj\SparsePackage'
        $stageDir = Join-Path $pkgWorkDir 'stage'
        $certDir = Join-Path $projectRoot 'data\cert'
        $msixPath = Join-Path $outDir 'Package\DockForWindows.Sparse.msix'
        $cerPath = Join-Path $certDir 'DockForWindows.cer'
        $pfxPath = Join-Path $certDir 'DockForWindows.pfx'

        New-Item -ItemType Directory -Force -Path $stageDir, (Join-Path $stageDir 'Assets'), $certDir | Out-Null
        Copy-Item -LiteralPath $manifest -Destination (Join-Path $stageDir 'AppxManifest.xml') -Force
        Copy-Item -LiteralPath (Join-Path $outDir 'Assets\PackageLogo.png') -Destination (Join-Path $stageDir 'Assets\PackageLogo.png') -Force

        Write-Host "Packing signed Sparse MSIX ($msixPath) ..."
        & $makeappx pack /d $stageDir /p $msixPath /nv /o
        if ($LASTEXITCODE -ne 0) { throw "makeappx failed with exit code $LASTEXITCODE" }

        $cert = Get-ChildItem Cert:\CurrentUser\My | Where-Object { $_.Subject -eq 'CN=DockForWindows' -and $_.HasPrivateKey -and $_.NotAfter -gt (Get-Date).AddDays(30) } | Sort-Object NotAfter -Descending | Select-Object -First 1
        if (-not $cert) {
            Write-Host "Generating local code-signing certificate (CN=DockForWindows) ..."
            $cert = New-SelfSignedCertificate -Type Custom -Subject 'CN=DockForWindows' -KeyUsage DigitalSignature -FriendlyName 'DockForWindows Local Notification Identity' -CertStoreLocation 'Cert:\CurrentUser\My' -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}') -NotAfter (Get-Date).AddYears(5)
        }
        Export-Certificate -Cert $cert -FilePath $cerPath -Force | Out-Null
        $pfxPwd = ConvertTo-SecureString -String 'DockForWindowsLocal' -Force -AsPlainText
        Export-PfxCertificate -Cert $cert -FilePath $pfxPath -Password $pfxPwd -Force | Out-Null

        Write-Host "Signing Sparse MSIX ..."
        & $signtool sign /fd SHA256 /f $pfxPath /p 'DockForWindowsLocal' $msixPath
        if ($LASTEXITCODE -ne 0) { throw "signtool failed with exit code $LASTEXITCODE" }

        if ($BuildOnly) {
            Write-Host "SIGNED_MSIX=$msixPath"
            Write-Host "CERT_PATH=$cerPath"
            Write-Host "THUMBPRINT=$($cert.Thumbprint)"
            exit 0
        }

        $trusted = Get-ChildItem Cert:\LocalMachine\TrustedPeople -ErrorAction SilentlyContinue | Where-Object { $_.Thumbprint -eq $cert.Thumbprint }
        if (-not $trusted) {
            $isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
            if ($isAdmin) {
                & certutil.exe -addstore TrustedPeople $cerPath | Out-Null
                if ($LASTEXITCODE -ne 0) { throw "certutil failed with exit code $LASTEXITCODE" }
            } else {
                Write-Host "正在申请一次管理员权限以信任本地证书（无需开启开发者模式）..."
                $proc = Start-Process -FilePath 'certutil.exe' -ArgumentList @('-addstore', 'TrustedPeople', "`"$cerPath`"") -Verb RunAs -Wait -PassThru
                if ($proc.ExitCode -ne 0) { throw "证书导入被取消或失败（ExitCode=$($proc.ExitCode)）。" }
            }
        }

        Write-Host "Installing signed Sparse MSIX for $exe ..."
        Get-AppxPackage -Name 'DockForWindows.Desktop' -ErrorAction SilentlyContinue | Remove-AppxPackage -ErrorAction SilentlyContinue
        Add-AppxPackage -Path $msixPath -ExternalLocation $outDir
        Write-Host "Registered signed DockForWindows.Desktop Sparse Package successfully (Normal Mode, no Developer Mode needed)."
        exit 0
    }
}

Write-Host "Registering unsigned Sparse Package for $exe (requires Developer Mode) ..."
try {
    Get-AppxPackage -Name 'DockForWindows.Desktop' -ErrorAction SilentlyContinue | Remove-AppxPackage -ErrorAction SilentlyContinue
    Add-AppxPackage -Register $manifest -ExternalLocation $outDir
    Write-Host "Registered DockForWindows.Desktop Sparse Package successfully."
    Write-Host "Launch $exe directly to run with Windows Notification Center Package Identity."
} catch {
    Write-Warning "Sparse Package registration failed: $($_.Exception.Message)"
    Write-Warning "Please enable Windows Developer Mode (ms-settings:developers) or install signed MSIX."
    exit 1
}
