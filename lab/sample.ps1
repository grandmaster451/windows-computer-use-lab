param([ValidateRange(1,300)][int]$Seconds,[string]$AdapterLog)
$ErrorActionPreference = 'Stop'
$dwm=@(Get-Process -Name dwm -ErrorAction SilentlyContinue | Where-Object SessionId -eq (Get-Process -Id $PID).SessionId | Select-Object -ExpandProperty Id)
$adapters=@()
$reported=0
$previous=@{}
'epoch_ms,dwm_3d_x100,chrome_3d_x100,chatgpt_3d_x100,native_count,dwm_a_x100,dwm_b_x100,dwm_valid_3d,dwm_invalid_3d,helper_cpu_ms,node_count,node_ms,swift_count,swift_ms,skydive_count,skydive_ms,dwm_cpu_x100,helper_3d_x100,system_cpu_x100,dpc_x100,irq_x100,first_cpu_ms,second_cpu_ms'
$paths=@('\GPU Engine(*)\Utilization Percentage','\Process(dwm*)\% Processor Time','\Process(dwm*)\ID Process','\Processor(_Total)\% Processor Time','\Processor(_Total)\% DPC Time','\Processor(_Total)\% Interrupt Time')
Get-Counter -Counter $paths -SampleInterval 1 -MaxSamples $Seconds -ErrorAction Continue | ForEach-Object {
    $ms = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
    $tops = @{}
    $dwm3d=@{}
    $valid=0
    $invalid=0
    $idsDwm=@{}
    $cpuDwm=@{}
    $system=@{}
    foreach ($sample in $_.CounterSamples) {
        if($sample.InstanceName -eq '_total' -and $sample.Status -in 0,1){
            $system[$sample.Path.Split('\')[-1]]=[int](100*$sample.CookedValue)
        }
        if ($sample.InstanceName -like 'dwm*' -and $sample.Status -in 0,1) {
            if($sample.Path -like '*\id process'){$idsDwm[$sample.InstanceName]=[int]$sample.CookedValue}
            if($sample.Path -like '*\% processor time'){$cpuDwm[$sample.InstanceName]=[int](100*$sample.CookedValue)}
        }
        if ($sample.InstanceName -match '^pid_(\d+)_luid_(.+?_phys_\d+)_.*engtype_3d$') {
            $key = [int]$Matches[1]
            $gpu=$Matches[2]
            if($key -in $dwm){
                if($gpu -notin $adapters){$adapters+=$gpu}
                if($sample.Status -notin 0,1){$invalid++;continue}
                $valid++
                if(!$dwm3d.ContainsKey($gpu) -or $sample.CookedValue -gt $dwm3d[$gpu]){$dwm3d[$gpu]=$sample.CookedValue}
            }
            if($sample.Status -notin 0,1){continue}
            if (!$tops.ContainsKey($key) -or $sample.CookedValue -gt $tops[$key]) { $tops[$key]=$sample.CookedValue }
        }
    }
    $levels = foreach ($name in 'dwm','chrome','ChatGPT') {
        $values = foreach ($p in (Get-Process -Name $name -ErrorAction SilentlyContinue)) {
            if ($null -ne $p -and $tops.ContainsKey($p.Id)) { [int](100*$tops[$p.Id]) }
        }
        if ($null -eq $values) { '' } else { [int]($values | Measure-Object -Maximum).Maximum }
    }
    $native = @(Get-Process -Name 'codex-computer-use' -ErrorAction SilentlyContinue | Sort-Object StartTime)
    $perProcess=foreach($n in 0,1){
        if($n -lt $native.Count -and $null -ne $native[$n].CPU){[int64](1000*$native[$n].CPU)}else{''}
    }
    $per = foreach ($idx in 0,1) {
        if ($idx -lt $adapters.Count -and $dwm3d.ContainsKey($adapters[$idx])){[int](100*$dwm3d[$adapters[$idx]])}else{''}
    }
    if ($AdapterLog -and $adapters.Count -gt $reported) {
        $adapters | Set-Content -LiteralPath $AdapterLog -Encoding ASCII
        $reported=$adapters.Count
    }
    $nativeTime=$native | Measure-Object CPU -Sum
    $cpu=if(!$native.Count){0}elseif($nativeTime.Count -eq $native.Count){[int64](1000*$nativeTime.Sum)}else{''}
    $dwmCpu=foreach($key in $idsDwm.Keys){if($idsDwm[$key] -in $dwm){$cpuDwm[$key]}}
    $related=foreach($name in 'node_repl','codex-computer-use-swift','skydive'){
        $group=@(Get-Process -Name $name -ErrorAction SilentlyContinue | Sort-Object Id)
        $group.Count
        $ids=$group.Id -join ','
        $times=$group | Measure-Object CPU -Sum
        $total=if($times.Count -eq $group.Count){[int64](1000*$times.Sum)}else{$null}
        $prev=$previous[$name]
        if($group.Count -and $null -ne $total -and $null -ne $prev.total -and $ids -eq $prev.ids -and $total -ge $prev.total){$total-$prev.total}else{''}
        $previous[$name]=@{ids=$ids;total=$total}
        foreach($proc in $group){$proc.Dispose()}
    }
    $gpuNative=foreach($proc in $native){if($tops.ContainsKey($proc.Id)){[int](100*$tops[$proc.Id])};$proc.Dispose()}
    $extra=@($system['% processor time'],$system['% dpc time'],$system['% interrupt time'])+$perProcess
    '{0},{1},{2},{3},{4},{5},{6},{7},{8},{9},{10}' -f $ms,($levels -join ','),$native.Count,($per -join ','),$valid,$invalid,$cpu,($related -join ','),($dwmCpu | Measure-Object -Maximum).Maximum,($gpuNative | Measure-Object -Maximum).Maximum,($extra -join ',')
}
