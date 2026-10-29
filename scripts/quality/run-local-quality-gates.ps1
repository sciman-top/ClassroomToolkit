[CmdletBinding()]
param(
    [ValidateSet("quick", "standard", "full")]
    [string]$Profile = "standard",
    [string]$Configuration = "Debug"
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$environmentBootstrap = Join-Path $PSScriptRoot "..\env\Initialize-WindowsProcessEnvironment.ps1"
if (Test-Path -LiteralPath $environmentBootstrap) {
    . $environmentBootstrap
}

$scriptHelpersModule = Join-Path $PSScriptRoot "..\artifacts\ScriptHelpers.psm1"
Import-Module -Name $scriptHelpersModule -Force

function Invoke-NativeStep {
    param(
        [Parameter(Mandatory = $true)][string]$Name,
        [Parameter(Mandatory = $true)][string]$FilePath,
        [Parameter()][string[]]$Arguments = @(),
        [Parameter()][int]$RetryCount = 0,
        [Parameter()][int]$RetryDelaySeconds = 2
    )

    $attempt = 0
    while ($true) {
        $attempt++
        Write-Host "[quality] START $Name (attempt=$attempt)"
        $output = & $FilePath @Arguments 2>&1
        if ($output) {
            $output | ForEach-Object { Write-Host $_ }
        }

        if ($LASTEXITCODE -eq 0) {
            Write-Host "[quality] PASS  $Name"
            return
        }

        $outputText = [string]::Join([Environment]::NewLine, @($output))
        $isTransientFileLock = (Test-ContainsOrdinalIgnoreCase -Text $outputText -Value "because it is being used by another process") `
            -or (Test-ContainsOrdinalIgnoreCase -Text $outputText -Value "已被另一进程使用")
        if ($attempt -le $RetryCount -and $isTransientFileLock) {
            Write-Warning "[quality] RETRY $Name due to transient file lock (sleep=${RetryDelaySeconds}s)"
            Start-Sleep -Seconds $RetryDelaySeconds
            continue
        }

        throw "[quality] FAIL  $Name (exit=$LASTEXITCODE)"
    }
}

Invoke-NativeStep -Name "build" -FilePath "dotnet" -Arguments @(
    "build",
    "ClassroomToolkit.sln",
    "-c",
    $Configuration,
    "-m:1"
) -RetryCount 2

$stableTestsScript = Join-Path $PSScriptRoot "..\validation\run-stable-tests.ps1"
$powerShellExe = Resolve-PowerShellExecutable
if (Test-Path -LiteralPath $stableTestsScript) {
    $stableTestArgs = @(
        "-NoProfile",
        "-ExecutionPolicy",
        "Bypass",
        "-File",
        $stableTestsScript,
        "-Configuration",
        $Configuration,
        "-Profile",
        $Profile,
        "-SkipBuild"
    )
    # standard/full 把稳定测试与核心契约并入同一次 dotnet test：两级过滤的并集
    # 恰为 Gate!=Performance（两组 Gate 标记互斥），省去一次测试主机启动；
    # quick 与 CI（locked-restore）维持分步执行以便步骤级报告。
    # 性能预算组不在该并集内，full 在下方单跑一步补齐（AGENTS.md：full 纳入性能预算）。
    if ($Profile -in @("standard", "full")) {
        $stableTestArgs += @("-FilterOverride", "Gate!=Performance")
    }
    Invoke-NativeStep -Name "stable-tests" -FilePath $powerShellExe -Arguments $stableTestArgs -RetryCount 1
    if ($Profile -eq "full") {
        $performanceTestArgs = @(
            "-NoProfile",
            "-ExecutionPolicy",
            "Bypass",
            "-File",
            $stableTestsScript,
            "-Configuration",
            $Configuration,
            "-Profile",
            $Profile,
            "-SkipBuild",
            "-FilterOverride",
            "Gate=Performance"
        )
        Invoke-NativeStep -Name "test(performance)" -FilePath $powerShellExe -Arguments $performanceTestArgs -RetryCount 1
    }
}
else {
    Invoke-NativeStep -Name "test(full)" -FilePath "dotnet" -Arguments @(
        "test",
        (Join-Path $PSScriptRoot "..\..\tests\ClassroomToolkit.Tests\ClassroomToolkit.Tests.csproj"),
        "-c",
        $Configuration,
        "-m:1"
    ) -RetryCount 1
}

if ($Profile -eq "quick") {
    Invoke-NativeStep -Name "test(contract)" -FilePath "dotnet" -Arguments @(
        "test",
        (Join-Path $PSScriptRoot "..\..\tests\ClassroomToolkit.Tests\ClassroomToolkit.Tests.csproj"),
        "-c",
        $Configuration,
        "-m:1",
        "--no-build",
        "--filter",
        "Gate=CoreContract"
    ) -RetryCount 1
}

Invoke-NativeStep -Name "hotspot" -FilePath $powerShellExe -Arguments @(
    "-NoProfile",
    "-ExecutionPolicy",
    "Bypass",
    "-File",
    (Join-Path $PSScriptRoot "check-hotspot-line-budgets.ps1")
)

if ($Profile -eq "full") {
    Invoke-NativeStep -Name "dependency-vulnerability" -FilePath $powerShellExe -Arguments @(
        "-NoProfile",
        "-ExecutionPolicy",
        "Bypass",
        "-File",
        (Join-Path $PSScriptRoot "check-dependency-vulnerabilities.ps1")
    )
}

if ($Profile -eq "full") {
    Invoke-NativeStep -Name "dependency-upgrade-audit" -FilePath $powerShellExe -Arguments @(
        "-NoProfile",
        "-ExecutionPolicy",
        "Bypass",
        "-File",
        (Join-Path $PSScriptRoot "check-dependency-upgrade-feasibility.ps1")
    )

    # The analyzer baseline is collected under the configuration declared inside
    # analyzer-backlog-baseline.json; the check script aligns to it and fails
    # loudly on mismatch, so the gate build configuration must not leak here.
    # The build step above already restored the full solution, so the per-project
    # analyzer builds skip their own restore.
    Invoke-NativeStep -Name "analyzer-latest-all" -FilePath $powerShellExe -Arguments @(
        "-NoProfile",
        "-ExecutionPolicy",
        "Bypass",
        "-File",
        (Join-Path $PSScriptRoot "check-analyzer-backlog-baseline.ps1"),
        "-NoRestore"
    )
}

Write-Host "[quality] ALL PASS"
