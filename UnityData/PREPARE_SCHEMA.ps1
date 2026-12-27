$ErrorActionPreference='Stop'
$dest=Join-Path $PSScriptRoot 'classdata.tpk'
if(Test-Path $dest){exit 0}
$temp=Join-Path ([IO.Path]::GetTempPath()) ('lingua-schema-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temp | Out-Null
try {
    # Official AssetRipper Tpk project links the LZ4 type tree artifact in its README.
    Invoke-WebRequest -Uri 'https://nightly.link/AssetRipper/Tpk/workflows/type_tree_tpk/master/lz4_file.zip' -OutFile (Join-Path $temp 'schema.zip')
    Expand-Archive -Path (Join-Path $temp 'schema.zip') -DestinationPath (Join-Path $temp 'schema')
    $candidate=Get-ChildItem (Join-Path $temp 'schema') -Recurse -File -Filter '*.tpk' | Select-Object -First 1
    if(-not $candidate -or $candidate.Length -lt 1024 -or $candidate.Length -gt 32MB){throw 'Type tree schema missing or oversized'}
    Copy-Item $candidate.FullName $dest
    Get-FileHash $dest -Algorithm SHA256 | Format-Table
} finally {
    Remove-Item -Recurse -Force $temp -ErrorAction SilentlyContinue
}
