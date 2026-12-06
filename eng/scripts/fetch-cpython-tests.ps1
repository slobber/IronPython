#!/usr/bin/env pwsh
[CmdletBinding()]
param(
    [string] $Destination = (Join-Path $PSScriptRoot '..\..\..\cpython-3.15.2')
)

$ErrorActionPreference = 'Stop'

$expectedCommit = '5e58eaad7c58df58dfa8ea549c87996e01dd1077'
$repository = 'https://github.com/python/cpython.git'
$destinationPath = [System.IO.Path]::GetFullPath($Destination)
$testRoot = Join-Path $destinationPath 'Lib\test'

if (Test-Path $destinationPath) {
    if (-not (Test-Path $testRoot)) {
        throw "The existing CPython directory '$destinationPath' does not contain Lib\test."
    }

    $actualCommit = git -C $destinationPath rev-parse HEAD
    if ($LastExitCode -ne 0 -or $actualCommit -ne $expectedCommit) {
        throw "Expected CPython $expectedCommit at '$destinationPath', found '$actualCommit'."
    }

    Write-Host "CPython tests already available at '$testRoot'."
    return
}

git clone --filter=blob:none --no-checkout --depth 1 --branch v3.15.2 $repository $destinationPath
if ($LastExitCode -ne 0) {
    throw "Failed to clone CPython v3.15.2."
}

git -C $destinationPath sparse-checkout set Lib/test
if ($LastExitCode -ne 0) {
    throw "Failed to configure the CPython test sparse checkout."
}

git -C $destinationPath checkout v3.15.2
if ($LastExitCode -ne 0) {
    throw "Failed to checkout CPython v3.15.2."
}

$actualCommit = git -C $destinationPath rev-parse HEAD
if ($LastExitCode -ne 0 -or $actualCommit -ne $expectedCommit) {
    throw "Expected CPython $expectedCommit, found '$actualCommit'."
}

Write-Host "CPython tests available at '$testRoot'."
