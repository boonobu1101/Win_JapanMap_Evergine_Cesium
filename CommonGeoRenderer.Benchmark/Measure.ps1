param([int]$RootId,[int]$Seconds=30,[string]$Output="D:\_codex\GeoLab\baseline")
if(Test-Path "$Output.csv"){throw "Specify a new -Output path"}
$root=Get-Process -Id $RootId -ErrorAction Stop
$timer=[Diagnostics.Stopwatch]::StartNew()
$previous=@{}
do {
    $tree=Get-CimInstance Win32_Process -Property ProcessId,ParentProcessId
    $ids=@($RootId)
    for($i=0;$i -lt $ids.Count;$i++){
        $parent=$ids[$i]
        $ids+=@($tree.Where({$_.ParentProcessId -eq $parent -and $_.ProcessId -notin $ids}) | ForEach-Object {$_.ProcessId})
    }
    $now=$timer.Elapsed.TotalSeconds
    $cpu=$ws=$privateBytes=0
    $current=@{}
    foreach($proc in (Get-Process -Id $ids -ErrorAction SilentlyContinue)){
        $key="$($proc.Id)-$($proc.StartTime.Ticks)"
        $current[$key]=$proc.CPU
        if($previous.ContainsKey($key)){ $cpu+=$current[$key]-$previous[$key] }
        $ws+=$proc.WorkingSet64
        $privateBytes+=$proc.PrivateMemorySize64
    }
    if($previous.Count -and !$root.HasExited){
        [pscustomobject]@{Seconds=$now;CPUPercent=100*$cpu/($now-$last)/[Environment]::ProcessorCount;WorkingMiB=$ws/1MB;PrivateMiB=$privateBytes/1MB;Processes=$current.Count} |
            Export-Csv "$Output.csv" -Append
    }
    $previous=$current
    $last=$now
    Start-Sleep -Milliseconds 950
}while(!$root.HasExited -and $now -lt $Seconds)
Import-Csv "$Output.csv" | Measure-Object CPUPercent,WorkingMiB,PrivateMiB -Average | ForEach-Object {"- $($_.Property) mean $($_.Average) (n=$($_.Count))"} | Set-Content "$Output.md"
