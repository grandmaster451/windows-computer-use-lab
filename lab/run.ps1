param([Parameter(Mandatory=$true)][string]$OutDir,[ValidateRange(30,300)][int]$Seconds=120,[switch]$SelfTest,[switch]$Wpf,
      [ValidateSet('primary','secondary')][string]$Probe,[switch]$GpuClock,[switch]$Still,[switch]$Pace,
      [switch]$Tagged)
$ErrorActionPreference='Stop'
if ($Tagged) {
    if ($Probe -or $SelfTest -or $Wpf -or $GpuClock) {throw 'Use -Tagged on its own.'}
    $Probe='primary'
    $Still=$Pace=$true
}
if ($Probe -and ($SelfTest -or $Wpf)) {throw 'Use a separate run for each test.'}
if (($Still -or $Pace) -and !$Probe) {throw 'Still and Pace require Probe.'}
if($GpuClock){$smi=(Get-Command nvidia-smi.exe -CommandType Application -ErrorAction Stop).Source}
$dir=New-Item -ItemType Directory -Path $OutDir
$exe=Join-Path $dir.FullName 'DesktopLab.exe'
$extra=@()
if ($SelfTest) {
    if (!$Wpf) {throw 'The legacy WinForms provider can steal focus. Use -SelfTest -Wpf.'}
    if ($Seconds -lt 65) {throw 'SelfTest needs at least 65 seconds'}
    $tool=Join-Path $dir.FullName 'Import.exe'
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo "/out:$tool" (Join-Path $PSScriptRoot 'Import.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Interop compiler failed' }
    Push-Location $dir.FullName
    try { & $tool; if ($LASTEXITCODE -ne 0) {throw 'Type library import failed'} }
    finally { Pop-Location }
    $extra=@('/define:UIATEST',"/lib:$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\WPF",'/r:WindowsBase.dll',"/r:$($dir.FullName)\InteropLab.dll",(Join-Path $PSScriptRoot 'Trial.cs'))
}
$source='Window.cs'
if ($Probe) {
    $extra+=@('/define:MEASURE','/codepage:65001',(Join-Path $PSScriptRoot 'InputProbe.cs'))
    if($Still){$extra+='/define:STILL'}
    if($Pace){$extra+='/define:PACE'}
    if($Tagged){$extra+=@('/platform:x64','/main:Tagged',(Join-Path $PSScriptRoot 'Tagged.cs'))}
}
if ($Wpf) {
    if (!$SelfTest) {throw 'Use -SelfTest with -Wpf'}
    $source='Wpf.cs'
    $extra+='/r:PresentationCore.dll,PresentationFramework.dll,System.Xaml.dll'
    $extra+='/codepage:65001'
    $extra+=(Join-Path $PSScriptRoot 'Status.cs')
}
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe "/out:$exe" (Join-Path $PSScriptRoot $source) @extra
if ($LASTEXITCODE -ne 0) { throw 'Compilation failed' }
if($Tagged){
    # Explicitly requested interactive test window. Only drive.py generates movement.
    $python=Get-Command python.exe -CommandType Application | Select-Object -First 1 -ExpandProperty Source
    $watch=Start-Process -FilePath $python -WindowStyle Hidden -PassThru -ArgumentList @(
        '-IB',('"{0}"' -f (Join-Path $PSScriptRoot 'cursor.py')),'--record',('"{0}"' -f (Join-Path $dir.FullName 'cursor.csv')),
        '--seconds',$Seconds)
    try {
        $trial=Start-Process -FilePath $exe -ArgumentList @(('"{0}"' -f $dir.FullName),$Seconds) -PassThru
        try {
            Write-Output "DesktopLab PID $($trial.Id)"
            if(!$trial.WaitForExit(($Seconds+5)*1000)) { $trial.Kill(); [void]$trial.WaitForExit(2000); throw 'Fixture timed out' }
            if($trial.ExitCode){throw 'Tagged fixture failed'}
            if($watch.HasExited -and $watch.ExitCode){throw 'Cursor observer failed'}
        } finally { $trial.Dispose() }
    } finally {
        if(!$watch.WaitForExit(2000)){ $watch.Kill(); [void]$watch.WaitForExit(2000) }
        $watch.Dispose()
    }
    return
}
$sampler=Join-Path $PSScriptRoot 'sample.ps1'
$clock=$null
$p=Start-Process -WindowStyle Hidden -FilePath powershell.exe -ArgumentList @('-NoProfile','-NonInteractive','-File',('"{0}"' -f $sampler),($Seconds-4),('"{0}"' -f (Join-Path $dir.FullName 'adapters.txt'))) -RedirectStandardOutput (Join-Path $dir.FullName 'load.csv') -RedirectStandardError (Join-Path $dir.FullName 'errors.txt') -PassThru
try {
    if($GpuClock){
        $clock=Start-Process -FilePath $smi -WindowStyle Hidden -ArgumentList '--query-gpu=timestamp,index,clocks.current.graphics,pstate,utilization.gpu,power.draw --format=csv,noheader,nounits -lms 500' -RedirectStandardOutput (Join-Path $dir.FullName 'clock.csv') -RedirectStandardError (Join-Path $dir.FullName 'clock-error.txt') -PassThru
    }
    $argsLab=@((Join-Path $dir.FullName 'events.csv'),$Seconds)
    if ($Probe) { $argsLab+=$Probe }
    & $exe @argsLab | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'DesktopLab failed' }
} finally {
    if($null -ne $clock){
        if(!$clock.HasExited){$clock.Kill();[void]$clock.WaitForExit(3000)}
        $clock.Dispose()
    }
    if (!$p.WaitForExit(8000)) {
        try { if (!$p.HasExited) { $p.Kill() } }
        catch { if (!$p.WaitForExit(1000)) { throw } }
        if (!$p.WaitForExit(3000)) { throw 'Sampler did not exit' }
    }
    $p.Dispose()
}
