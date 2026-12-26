param([string]$Destination = "portable/OfflineEngine")
$ErrorActionPreference = 'Stop'
$dest = [System.IO.Path]::GetFullPath($Destination)
New-Item -ItemType Directory -Path $dest -Force | Out-Null
$zip = Join-Path ([System.IO.Path]::GetTempPath()) ('lingua-python-' + [guid]::NewGuid() + '.zip')
try {
    Invoke-WebRequest -Uri 'https://www.python.org/ftp/python/3.12.10/python-3.12.10-embed-amd64.zip' -OutFile $zip
    Expand-Archive -Path $zip -DestinationPath $dest -Force
    @('python312.zip','.','site-packages','import site') | Set-Content (Join-Path $dest 'python312._pth') -Encoding Ascii
    python -m pip install --disable-pip-version-check --only-binary=:all: --upgrade --target (Join-Path $dest 'site-packages') 'ctranslate2==4.6.0' 'sentencepiece==0.2.0' 'setuptools==80.9.0' 'numpy==1.26.4' 'pyyaml==6.0.2'
    if ($LASTEXITCODE -ne 0) { throw 'Python dependency setup failed. Run with Python 3.12 x64.' }
    Copy-Item (Join-Path $PSScriptRoot 'translate_worker.py') $dest -Force
    & (Join-Path $dest 'python.exe') -I -c "import ctranslate2,sentencepiece; print('CTranslate2',ctranslate2.__version__)"
    if ($LASTEXITCODE -ne 0) { throw 'Portable translation runtime test failed.' }
} finally {
    Remove-Item $zip -ErrorAction SilentlyContinue
}
