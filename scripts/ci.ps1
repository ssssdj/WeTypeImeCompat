$ErrorActionPreference = 'Stop'
$url = 'https://raw.githubusercontent.com/goatcorp/dalamud-distrib/def51a4c46309bc091803ca4b83df5154387699c/latest.zip'
$zip = "$env:RUNNER_TEMP/api.zip"
Invoke-WebRequest $url -OutFile $zip
if ((Get-FileHash $zip).Hash -ne 'E91CA4FC52599221DD754F54C9C965B17CA8329479047B7DA75F44082CDCEA96') { throw 'API hash mismatch' }
Expand-Archive $zip "$env:RUNNER_TEMP/api"
$env:DALAMUD_HOME = "$env:RUNNER_TEMP/api"
& "$PSScriptRoot/build.ps1" -Version $env:VERSION
