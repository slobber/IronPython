[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateSet('net10.0', 'net11.0')]
    [string] $Framework,
    [switch] $Long
)

$ErrorActionPreference = 'Stop'
$hostDll = "tests/IronPython.Stress/bin/Release/$Framework/IronPython.Stress.dll"
$directory = "bin/retention/$Framework"
New-Item -ItemType Directory -Force -Path $directory | Out-Null
$env:CYBERSTONE_IRONPYTHON_STDLIB = (Resolve-Path 'src/core/IronPython.StdLib').Path

function Invoke-EngineLoad($workload, $batches, $size, $workers, $period) {
    $log = "$directory/$workload-$workers-$period.log"
    Write-Host "Running $workload on $Framework with $workers workers and error period $period"
    dotnet $hostDll $batches $size $workers $period $workload *> $log
    if ($LASTEXITCODE) {
        Get-Content $log -Tail 30 | Write-Host
        throw "Stress host failed for $workload on $Framework"
    }
    $json = Get-Content $log -Tail 1
    $result = $json | ConvertFrom-Json
    if ($result.calls -ne $batches * $size -or $result.workload -ne $workload) {
        throw "Incomplete result for $workload"
    }
    Write-Host $json
    if ($result.old -gt 0) {
        Write-Warning "$workload retained $($result.old) engines older than 32 batches"
        if ($env:GITHUB_ACTIONS) {
            Write-Host "::warning title=Engine retention ($Framework)::$workload retained $($result.old) engines older than 32 batches"
        }
    }
    if ($env:GITHUB_STEP_SUMMARY) {
        $managed = [math]::Round($result.peakManaged / 1MB, 1)
        $privateMiB = [math]::Round($result.peakPrivate / 1MB, 1)
        $ids = ($result.survivingBatches | Select-Object -First 12) -join ', '
        "| $workload | $workers | $period | $batches | $($result.calls) | $managed | $privateMiB | $($result.alive) | $($result.old) | $ids |" |
            Add-Content $env:GITHUB_STEP_SUMMARY
    }
    return $result
}

if ($env:GITHUB_STEP_SUMMARY) {
    @(
        "### Engine retention on $Framework"
        '| Workload | Workers | Error period | Batches | Calls | Peak managed MiB | Peak private MiB | Alive | Older than 32 | First 12 surviving batch IDs |'
        '|---|---:|---:|---:|---:|---:|---:|---:|---:|---|'
    ) | Add-Content $env:GITHUB_STEP_SUMMARY
}

$results = if ($Long) {
    Invoke-EngineLoad interop 900 50000 8 10
    Invoke-EngineLoad interop 100 10000 16 0
    foreach ($name in 'json', 'records') {
        Invoke-EngineLoad $name 120 1000 8 10
        Invoke-EngineLoad $name 120 500 16 0
    }
} else {
    Invoke-EngineLoad interop 40 1000 8 10
    Invoke-EngineLoad json 4 100 4 0
    Invoke-EngineLoad records 4 100 4 10
}
$results | ConvertTo-Json | Set-Content "$directory/summary.json"
