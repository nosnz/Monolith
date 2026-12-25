# Unsichtbarer Testlauf ohne Fenster und Ton, niedrige Prioritaet, hoechstens zwei gleichzeitig.
#   foto.ps1          Bilder aller Bildschirme (zwei Haelften)     foto.ps1 -Walk    Bedientest (Demo und echte Bibliothek)
param([switch]$Walk, [string]$Exe)
$r=$PSScriptRoot; if(-not $Exe){ $Exe=(Get-ChildItem "$r\bin\Release" -Recurse -Filter Monolith.exe | Select-Object -First 1).FullName }; $o="`"$r\out\shots`""
$start=Get-Date
$runs = if($Walk){ ,@('--demo','--walk',$o); ,@('--dev','--mute','--walk',$o) } else { ,@('--demo','--shots',$o,'--part','1'); ,@('--demo','--shots',$o,'--part','2') }
$logs = if($Walk){ 'Monolith-Demo3','Monolith-Dev' } else { 'Monolith-Demo1','Monolith-Demo2' }
$ps = foreach($a in $runs){ Start-Process $exe -ArgumentList $a -PassThru -WindowStyle Hidden }
foreach($p in $ps){ try{$p.PriorityClass='BelowNormal'}catch{} }
foreach($p in $ps){ if(-not $p.WaitForExit(65000)){ "$($p.Id) haengt, wird beendet"; $p.Kill() } }
foreach($l in $logs){ "--- $l"; Get-Content "$env:APPDATA\$l\monolith.log" -Encoding UTF8 | Where-Object { $_ -match '^(\S+ \S+) ' -and [datetime]$matches[1] -ge $start.AddSeconds(-1) } | Select-String 'Fehler|Exception|Absturz|WALK' | Select-Object -First 25 | ForEach-Object Line }
