[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateSet('net10.0', 'net11.0')]
    [string] $Framework
)

$ErrorActionPreference = 'Stop'
# Use the pinned standard-library submodule. Full upstream discovery runs separately.
$cases = @(
    'test.test_json.test_decode'
    'test.test_json.test_dump'
    'test.test_json.test_encode_basestring_ascii'
    'test.test_csv.Test_Csv'
    'test.test_re.ReTests.test_group'
    'test.test_re.ReTests.test_search_star_plus'
    'test.datetimetester.TestDate.test_fromisoformat'
)
dotnet "bin/Release/$Framework/ipy.dll" -m unittest @cases
if ($LASTEXITCODE) { throw "Selected library tests failed on $Framework" }
