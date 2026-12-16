[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $CurrentIpy,

    [Parameter(Mandatory = $true)]
    [string] $BaselineIpy,

    [Parameter(Mandatory = $true)]
    [string] $Corpus,

    [string] $CurrentWorkingDirectory = (Get-Location).Path,
    [string] $BaselineWorkingDirectory = (Get-Location).Path,
    [string] $CurrentPythonPath = $env:IRONPYTHONPATH,
    [string] $BaselinePythonPath = $env:IRONPYTHONPATH,
    [string] $OutputDirectory = "performance-results",
    [string] $RunnerName = $env:RUNNER_NAME,
    [int] $Iterations = 7,
    [int] $Warmups = 20,
    [int] $BatchSize = 5,
    [int] $ProcessIterations = 3,
    [int] $ColdIterations = 7
)

$ErrorActionPreference = "Stop"

function Invoke-WorkloadProcess(
    [string] $ipy,
    [string] $workingDirectory,
    [string] $pythonPath) {
    $previousPythonPath = $env:IRONPYTHONPATH
    Push-Location $workingDirectory
    try {
        $env:IRONPYTHONPATH = $pythonPath
        $output = & dotnet $ipy `
            (Join-Path $PSScriptRoot "performance_compare.py") `
            --corpus $Corpus `
            --iterations $Iterations `
            --warmups $Warmups `
            --batch-size $BatchSize
        if ($LASTEXITCODE -ne 0) {
            throw "Performance workload failed for $ipy"
        }
    } finally {
        $env:IRONPYTHONPATH = $previousPythonPath
        Pop-Location
    }

    $results = @{}
    foreach ($line in $output) {
        $parts = $line -split "`t"
        if ($parts.Length -ge 3 -and $parts[0] -eq "RESULT") {
            $results[$parts[1]] = [double]::Parse(
                $parts[2],
                [Globalization.CultureInfo]::InvariantCulture)
        }
    }
    return $results
}

function Invoke-Workload(
    [string] $ipy,
    [string] $workingDirectory,
    [string] $pythonPath) {
    $processResults = for ($i = 0; $i -lt $ProcessIterations; $i++) {
        Invoke-WorkloadProcess $ipy $workingDirectory $pythonPath
    }

    $workloads = @(
        "ast_parse_argparse",
        "compile_argparse",
        "integer_loop",
        "function_calls")
    $results = @{}
    foreach ($workload in $workloads) {
        $values = @(
            $processResults |
                ForEach-Object { $_[$workload] } |
                Sort-Object)
        $middle = [int][Math]::Floor($values.Count / 2)
        $results[$workload] = if ($values.Count % 2 -eq 1) {
            $values[$middle]
        } else {
            ($values[$middle - 1] + $values[$middle]) / 2.0
        }
    }
    return $results
}

function Invoke-ColdCompile(
    [string] $ipy,
    [string] $workingDirectory,
    [string] $pythonPath) {
    $samples = for ($i = 0; $i -lt $ColdIterations; $i++) {
        $previousPythonPath = $env:IRONPYTHONPATH
        Push-Location $workingDirectory
        try {
            $env:IRONPYTHONPATH = $pythonPath
            $output = & dotnet $ipy `
                (Join-Path $PSScriptRoot "performance_compare.py") `
                --corpus $Corpus `
                --single-compile
            if ($LASTEXITCODE -ne 0) {
                throw "Cold compile failed for $ipy"
            }
        } finally {
            $env:IRONPYTHONPATH = $previousPythonPath
            Pop-Location
        }

        $result = $output |
            Where-Object { $_ -match "^RESULT`tcold_compile_argparse`t" } |
            Select-Object -First 1
        if (!$result) {
            throw "Cold compile result missing for $ipy"
        }
        [double]::Parse(
            ($result -split "`t")[2],
            [Globalization.CultureInfo]::InvariantCulture)
    }

    $sorted = @($samples | Sort-Object)
    $middle = [int][Math]::Floor($sorted.Count / 2)
    if ($sorted.Count % 2 -eq 1) {
        return $sorted[$middle]
    }
    return ($sorted[$middle - 1] + $sorted[$middle]) / 2.0
}

New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$baseline = Invoke-Workload `
    $BaselineIpy `
    $BaselineWorkingDirectory `
    $BaselinePythonPath
$current = Invoke-Workload `
    $CurrentIpy `
    $CurrentWorkingDirectory `
    $CurrentPythonPath
$baseline["cold_compile_argparse"] = Invoke-ColdCompile `
    $BaselineIpy `
    $BaselineWorkingDirectory `
    $BaselinePythonPath
$current["cold_compile_argparse"] = Invoke-ColdCompile `
    $CurrentIpy `
    $CurrentWorkingDirectory `
    $CurrentPythonPath
$workloads = @(
    "ast_parse_argparse",
    "compile_argparse",
    "cold_compile_argparse",
    "integer_loop",
    "function_calls")

$rows = foreach ($workload in $workloads) {
    if (!$baseline.ContainsKey($workload) -or !$current.ContainsKey($workload)) {
        throw "Missing result for workload '$workload'"
    }
    $ratio = $current[$workload] / $baseline[$workload]
    [pscustomobject]@{
        Workload = $workload
        BaselineMs = $baseline[$workload]
        CurrentMs = $current[$workload]
        Ratio = $ratio
    }
}

$markdown = New-Object Text.StringBuilder
[void]$markdown.AppendLine("# IronPython 3.15.2 vs 3.4.2")
[void]$markdown.AppendLine()
[void]$markdown.AppendLine("- Runner: ``$RunnerName``")
[void]$markdown.AppendLine("- Baseline: .NET 8 / ``v3.4.2``")
$revision = if ($env:GITHUB_SHA) { $env:GITHUB_SHA } else { $CurrentIpy }
[void]$markdown.AppendLine("- Current: .NET 10 / ``$revision``")
[void]$markdown.AppendLine("- Steady-state samples use $Warmups warmups, $Iterations batches, and $BatchSize operations per batch.")
[void]$markdown.AppendLine("- Each steady-state workload is the median of $ProcessIterations fresh interpreter processes.")
[void]$markdown.AppendLine("- ``cold_compile_argparse`` uses a fresh interpreter process for each of $ColdIterations samples.")
[void]$markdown.AppendLine()
[void]$markdown.AppendLine("| Workload | 3.4.2 median | 3.15.2 median | Current / baseline |")
[void]$markdown.AppendLine("| --- | ---: | ---: | ---: |")
foreach ($row in $rows) {
    [void]$markdown.AppendFormat(
        [Globalization.CultureInfo]::InvariantCulture,
        "| {0} | {1:F3} ms | {2:F3} ms | {3:P1} |{4}",
        $row.Workload,
        $row.BaselineMs,
        $row.CurrentMs,
        $row.Ratio,
        [Environment]::NewLine)
}

$safeRunner = ($RunnerName -replace "[^A-Za-z0-9_.-]", "_")
if (!$safeRunner) {
    $safeRunner = "local"
}
$markdownPath = Join-Path $OutputDirectory "$safeRunner.md"
$jsonPath = Join-Path $OutputDirectory "$safeRunner.json"
[IO.File]::WriteAllText($markdownPath, $markdown.ToString())
$rows |
    ConvertTo-Json -Depth 3 |
    Set-Content -Path $jsonPath -Encoding utf8

Write-Host $markdown.ToString()
if ($env:GITHUB_STEP_SUMMARY) {
    Add-Content -Path $env:GITHUB_STEP_SUMMARY -Value $markdown.ToString()
}
