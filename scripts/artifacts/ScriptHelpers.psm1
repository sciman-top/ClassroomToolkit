# 共享脚本 helper：release/quality/validation 各入口统一导入。
# 行为契约由 ReleaseArtifactContractTests / ReleasePrepareDistributionContractTests 及各入口实际执行钉定。
function Resolve-AbsolutePath {
    param([Parameter(Mandatory = $true)][string]$Path)
    if ([System.IO.Path]::IsPathRooted($Path)) {
        return $Path
    }

    return Join-Path (Get-Location) $Path
}

function Resolve-PowerShellExecutable {
    if (Get-Command "pwsh" -ErrorAction SilentlyContinue) {
        return "pwsh"
    }

    if (Get-Command "powershell" -ErrorAction SilentlyContinue) {
        return "powershell"
    }

    throw "No PowerShell executable found. Expected 'pwsh' or 'powershell'."
}

function Test-ContainsOrdinalIgnoreCase {
    param(
        [Parameter(Mandatory = $true)][AllowEmptyString()][string]$Text,
        [Parameter(Mandatory = $true)][string]$Value
    )

    return $Text.IndexOf($Value, [StringComparison]::OrdinalIgnoreCase) -ge 0
}

function Format-DotnetListFailureOutput {
    param([Parameter()][AllowNull()][AllowEmptyCollection()][string[]]$Lines)

    $detail = (@($Lines) | Out-String).Trim()
    if ($detail.Length -gt 2000) {
        return $detail.Substring(0, 2000) + "`n...[truncated]"
    }

    return $detail
}

function Assert-SafeReleaseVersionSegment {
    param(
        [Parameter(Mandatory = $true)][string]$Value,
        [Parameter()][string]$Label = "release version"
    )
    if ([string]::IsNullOrWhiteSpace($Value) -or $Value.Trim() -ne $Value -or $Value -eq "." -or $Value -eq "..") {
        throw "Invalid $Label '$Value'."
    }

    if ($Value.Contains([System.IO.Path]::DirectorySeparatorChar) -or
        $Value.Contains([System.IO.Path]::AltDirectorySeparatorChar) -or
        $Value.IndexOfAny([System.IO.Path]::GetInvalidFileNameChars()) -ge 0) {
        throw "Invalid $Label '$Value': value must be a single safe directory name."
    }
}

function Resolve-ReleaseSourceCommit {
    param(
        [Parameter(Mandatory = $true)][string]$SourceRef,
        [Parameter()][string]$ResolvedSourceCommit = "",
        [Parameter(Mandatory = $true)][string]$ScenarioLabel
    )

    $commitRef = if ([string]::IsNullOrWhiteSpace($ResolvedSourceCommit)) {
        "$SourceRef^{commit}"
    }
    else {
        "$ResolvedSourceCommit^{commit}"
    }

    # 先判退出码再 Trim：rev-parse 对无效 ref 输出为空，StrictMode 下先 Trim 会抛
    # "cannot call method on null"，淹没下方预期的解析失败消息。
    $revParseOutput = & git rev-parse --verify --end-of-options $commitRef
    $commit = if ($LASTEXITCODE -eq 0 -and $revParseOutput) { $revParseOutput.Trim() } else { "" }
    if ($LASTEXITCODE -ne 0 -or $commit -notmatch '^[0-9a-f]{40}$') {
        throw "Source reference does not resolve to a commit: $commitRef"
    }

    $statusLines = @(& git status --porcelain --untracked-files=all)
    if ($LASTEXITCODE -ne 0) {
        throw "Unable to inspect the Git worktree before $ScenarioLabel packaging."
    }
    if ($statusLines.Count -gt 0) {
        $scenarioTitle = "$([char]::ToUpperInvariant($ScenarioLabel[0]))$($ScenarioLabel.Substring(1)) packaging"
        throw "$scenarioTitle requires a clean checkout/worktree; refusing to mix working-tree files with committed source."
    }

    $currentCommit = (& git rev-parse --verify --end-of-options "HEAD^{commit}").Trim()
    if ($LASTEXITCODE -ne 0 -or $currentCommit -ne $commit) {
        throw "Current checkout HEAD '$currentCommit' does not match resolved source commit '$commit'."
    }

    return $commit
}

Export-ModuleMember -Function @(
    'Resolve-AbsolutePath',
    'Resolve-PowerShellExecutable',
    'Test-ContainsOrdinalIgnoreCase',
    'Format-DotnetListFailureOutput',
    'Assert-SafeReleaseVersionSegment',
    'Resolve-ReleaseSourceCommit'
)
