param([ValidateRange(5,14400)][int]$Seconds=14400)
$ErrorActionPreference='Stop'
$build=Join-Path $env:TEMP ('DesktopLab-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $build | Out-Null
$exe=Join-Path $build 'DesktopStatus.exe'
try {
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /define:MONITOR /target:winexe /codepage:65001 "/out:$exe" (Join-Path $PSScriptRoot 'Status.cs')
    if($LASTEXITCODE -ne 0){throw 'Compilation failed'}
    Start-Process -FilePath $exe -WindowStyle Hidden -ArgumentList $Seconds -Wait
} finally {
    if(Test-Path -LiteralPath $exe){Remove-Item -LiteralPath $exe}
    Remove-Item -LiteralPath $build
}
