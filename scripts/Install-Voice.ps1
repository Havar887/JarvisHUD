$ErrorActionPreference = 'Stop'
$target = $PSScriptRoot
if (!(Test-Path -LiteralPath (Join-Path $target 'JarvisHUD.exe'))) { throw 'Run this from the extracted Windows package.' }
$models = Join-Path $target '.local-ai\models'
$temp = Join-Path $target ([guid]::NewGuid().ToString())
New-Item -ItemType Directory -Path $temp | Out-Null
New-Item -ItemType Directory -Path $models -Force | Out-Null

function Get-CheckedFile($url, $file, $digest) {
    curl.exe --fail --location --silent --show-error --retry 2 --proto '=https' --output $file $url
    if ($LASTEXITCODE -ne 0 -or (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $digest) {
        throw "Download or SHA-256 verification failed: $file"
    }
}
try {
    $cli = Join-Path $target 'whisper'
    if (!(Test-Path -LiteralPath $cli)) {
        Write-Host 'Downloading whisper.cpp...'
        $archive = Join-Path $temp 'cli.zip'
        Get-CheckedFile 'https://github.com/ggml-org/whisper.cpp/releases/download/b5907/whisper-bin-x64.zip' $archive 'ecca07b277d943e9b9f4712856a144b857271a6b333104e511e1988e80db582b'
        Expand-Archive -LiteralPath $archive -DestinationPath (Join-Path $temp 'cli')
        Move-Item -LiteralPath (Join-Path $temp 'cli\Release') -Destination $cli
    }
    if (!(Test-Path -LiteralPath (Join-Path $cli 'whisper-cli.exe'))) { throw 'Missing whisper-cli.exe' }
    $model = Join-Path $models 'ggml-small.bin'
    $digest = '1be3a9b2063867b937e64e2ec7483364a79917e157fa98c5d94b5c1fffea987b'
    if (!(Test-Path -LiteralPath $model)) {
        Write-Host 'Downloading Whisper Small...'
        $part = Join-Path $temp 'small.bin'
        Get-CheckedFile 'https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-small.bin' $part $digest
        Move-Item -LiteralPath $part -Destination $model
    } elseif ((Get-FileHash -LiteralPath $model).Hash -ne $digest) { throw 'Unexpected existing ggml-small.bin' }
    $vosk = Join-Path $models 'vosk-model-small-ru-0.22'
    if (!(Test-Path -LiteralPath $vosk)) {
        Write-Host 'Downloading Vosk...'
        $archive = Join-Path $temp 'vosk.zip'
        Get-CheckedFile 'https://alphacephei.com/vosk/models/vosk-model-small-ru-0.22.zip' $archive '961d5ff98a17f4aa6de69864d0aa71fa5bac682301d2b5d17a3f24c5c99a46d4'
        Expand-Archive -LiteralPath $archive -DestinationPath (Join-Path $temp 'vosk')
        Move-Item -LiteralPath (Join-Path $temp 'vosk\vosk-model-small-ru-0.22') -Destination $vosk
    }
    if (!(Test-Path -LiteralPath (Join-Path $vosk 'am\final.mdl'))) { throw 'Incomplete Vosk model' }
} finally {
    if ((Split-Path -Parent (Resolve-Path -LiteralPath $temp).Path) -eq $target) {
        Remove-Item -LiteralPath $temp -Recurse -Force
    }
}
