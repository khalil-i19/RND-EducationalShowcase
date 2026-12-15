# Uploads the Unity WebGL build (..\Build) to the showcase VM and swaps it in.
# The new build goes to a fresh folder first, so visitors never load a half-copied build;
# the previous build is kept as site.old for a quick rollback.
#
# Usage (from anywhere):  & .\Deploy\update-site.ps1
# Rollback on the VM:     cd ~/edu-showcase && mv site site.bad && mv site.old site && docker compose restart web

param(
    [string]$HostName = 'vtts-perf',
    [string]$RemoteDir = '~/edu-showcase'
)

$ErrorActionPreference = 'Stop'
$build = Join-Path $PSScriptRoot '..\Build'
if (-not (Test-Path (Join-Path $build 'Build\Build.loader.js'))) { throw "No WebGL build in $build" }

$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$staging = "site.new-$stamp"

Write-Host "1/2 Uploading build to ${HostName}:$RemoteDir/$staging ..." -ForegroundColor Cyan
scp -r "$build" "${HostName}:$RemoteDir/$staging"
if ($LASTEXITCODE -ne 0) { throw 'Upload failed: the live site was not touched.' }

Write-Host '2/2 Swapping it in and restarting nginx ...' -ForegroundColor Cyan
$remote = "set -e; cd $RemoteDir; rm -rf site.old; mv site site.old; mv $staging site; docker compose restart web; ls -la site/Build"
ssh $HostName $remote
if ($LASTEXITCODE -ne 0) { throw "Swap failed: check $RemoteDir on the VM (new build is in $staging or site)." }

Write-Host 'Done. Open http://192.168.2.80:8090/ to check.' -ForegroundColor Green
