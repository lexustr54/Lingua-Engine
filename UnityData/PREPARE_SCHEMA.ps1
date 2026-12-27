$ErrorActionPreference='Stop'
$dest=Join-Path $PSScriptRoot 'classdata.tpk'
if(Test-Path $dest){
    $header=[IO.File]::ReadAllBytes($dest)
    if($header.Length -gt 5 -and $header[4] -eq 1){exit 0}
    Remove-Item $dest -Force
}
$temp=Join-Path ([IO.Path]::GetTempPath()) ('lingua-schema-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temp | Out-Null
try {
    # Pin to UABEA v8, which uses the v1 TPK format compatible with AssetsTools.NET 3.0.x.
    # The current upstream AssetRipper nightly is v2 and cannot be read by 3.0.x.
    $release=Invoke-RestMethod -Uri 'https://api.github.com/repos/nesrak1/UABEA/releases/tags/v8' -Headers @{'User-Agent'='Lingua-Engine'}
    $asset=$release.assets | Where-Object {$_.name -match 'win.*\.zip$'} | Select-Object -First 1
    if(-not $asset){$asset=$release.assets | Where-Object {$_.name -match '\.zip$'} | Select-Object -First 1}
    if(-not $asset){throw 'No UABEA v8 release archive found'}
    Invoke-WebRequest -Uri $asset.browser_download_url -OutFile (Join-Path $temp 'schema.zip')
    Expand-Archive -Path (Join-Path $temp 'schema.zip') -DestinationPath (Join-Path $temp 'schema')
    $candidate=Get-ChildItem (Join-Path $temp 'schema') -Recurse -File -Filter 'classdata.tpk' | Select-Object -First 1
    if(-not $candidate -or $candidate.Length -lt 1024 -or $candidate.Length -gt 32MB){throw 'Type tree schema missing or oversized'}
    $bytes=[IO.File]::ReadAllBytes($candidate.FullName)
    if([Text.Encoding]::ASCII.GetString($bytes,0,4) -ne 'TPK*' -or $bytes[4] -ne 1){throw 'Incompatible class data format (expected TPK v1)'}
    Copy-Item $candidate.FullName $dest
    Get-FileHash $dest -Algorithm SHA256 | Format-Table
} finally {
    Remove-Item -Recurse -Force $temp -ErrorAction SilentlyContinue
}
