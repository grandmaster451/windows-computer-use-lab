param([switch]$Order, [switch]$Replay, [switch]$Dispatch)
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$temp = New-Item -Type Directory -Path (Join-Path $env:TEMP ('CursorFrames-' + [guid]::NewGuid()))
$model = Join-Path $temp.FullName 'Frames.exe'
$bench = Join-Path $temp.FullName 'LayerBench.exe'
try {
    & $compiler /nologo /checked+ "/out:$model" (Join-Path $PSScriptRoot 'CursorFrames.cs') (Join-Path $PSScriptRoot 'FrameTests.cs')
    if ($LASTEXITCODE) { throw 'Frame test compile failed' }
    & $model
    if ($LASTEXITCODE) { throw 'Frame test failed' }
    if ($Order -or $Replay -or $Dispatch) {
        & $compiler /nologo '/define:FRAME_TEST,DISPATCH_TEST' "/out:$bench" (Join-Path $PSScriptRoot 'LayerBench.cs') (Join-Path $PSScriptRoot 'CursorFrames.cs') (Join-Path $PSScriptRoot 'Dispatch.cs')
        if ($LASTEXITCODE) { throw 'Window test compile failed' }
        & $bench --check-order
        if ($LASTEXITCODE) { throw 'Window order test failed' }
    }
    if ($Dispatch) {
        & $bench --dispatch
        if ($LASTEXITCODE) { throw 'Message loop test failed' }
    }
    if ($Replay) {
        $output = New-Item -Type Directory -Path (Join-Path (Get-Location) ('replay-' + [guid]::NewGuid()))
        & $bench (Join-Path $output.FullName 'phases.csv') 'pair-125,guard-125,guard-500,pair-500,pair-1000,guard-1000'
        if ($LASTEXITCODE) { throw 'Replay failed' }
        Write-Output $output.FullName
    }
} finally {
    foreach ($exe in @($model,$bench)) {
        if (Test-Path -LiteralPath $exe) { Remove-Item -LiteralPath $exe }
    }
    Remove-Item -LiteralPath $temp.FullName
}
