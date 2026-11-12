<#
.SYNOPSIS
  Banco de medicion de ANDES (S2-2, issue #55): lanza una corrida de 4 jugadores con bots y escribe el informe.

.DESCRIPTION
  Usa la build de desarrollo de ANDES > Banco de red > Build del banco (desarrollo). Por defecto lanza un anfitrion y
  3 clientes como builds en ventana, cada uno con su bot, y espera a que terminen. El anfitrion junta los resumenes y
  escribe BenchRuns\<corrida>\report.md con el veredicto contra el criterio del hito del S2.

  Con -EditorHost el anfitrion es el Editor: el script deja la configuracion en BenchRuns\editor-host.args, lanza los
  clientes y espera a que pulses Play en Sandbox_Moving (los clientes reintentan durante 2 min).

  Con -Suite lanza la bateria del hito (S2-5, issue #57): 3 corridas a 100 ms, 3 a 150 ms y 1 de control con la
  superficie quieta, una detras de otra (unos 20 min sin tocar nada).

.EXAMPLE
  .\Tools\bench.ps1
  .\Tools\bench.ps1 -Latency 150 -Duration 120
  .\Tools\bench.ps1 -Still
  .\Tools\bench.ps1 -Suite
  .\Tools\bench.ps1 -EditorHost -HostBot None
#>
param(
    [int]$Latency = 100,
    [int]$Duration = 120,
    [int]$Warmup = 10,
    [int]$Clients = 3,
    [ValidateSet('Mix', 'Hang', 'Climb', 'Jump', 'Walk', 'None')]
    [string]$Bot = 'Mix',
    [ValidateSet('Mix', 'Hang', 'Climb', 'Jump', 'Walk', 'None')]
    [string]$HostBot = '',
    [switch]$Still,
    [switch]$EditorHost,
    [switch]$Suite,
    [int]$Headless = 0,
    [int]$Fps = 60,
    [int]$Port = 0,
    [string]$Exe = ''
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $Exe) { $Exe = Join-Path $root 'Builds\Bench\ANDES-Bench.exe' }
if (-not $HostBot) { $HostBot = $Bot }
if ($Port -eq 0) { if ($EditorHost) { $Port = 7777 } else { $Port = 7787 } }

if (-not (Test-Path $Exe)) {
    Write-Error "No existe $Exe. Generala en Unity con ANDES > Banco de red > Build del banco (desarrollo)."
}

# Start-Process de PowerShell 5.1 une los argumentos con espacios sin comillas: se citan los que las necesitan.
function Format-Args([string[]]$list) {
    return ($list | ForEach-Object { if ($_ -match '\s') { '"' + $_ + '"' } else { $_ } }) -join ' '
}

function Invoke-BenchRun([int]$latencyMs, [bool]$still) {
    $surface = if ($still) { 'quieta' } else { 'movil' }
    $run = '{0:yyyyMMdd-HHmmss}-{1}ms-{2}' -f (Get-Date), $latencyMs, $surface
    $out = Join-Path $root "BenchRuns\$run"
    New-Item -ItemType Directory -Force -Path $out | Out-Null
    $players = $Clients + 1

    $common = @('-andes-bench', '-andes-run', $run, '-andes-out', $out, '-andes-port', "$Port",
                '-andes-latency', "$latencyMs", '-andes-duration', "$Duration", '-andes-warmup', "$Warmup",
                '-andes-players', "$players", '-andes-fps', "$Fps")
    if ($still) { $common += '-andes-still' }
    $window = @('-screen-fullscreen', '0', '-screen-width', '640', '-screen-height', '360')

    $procs = @()
    if ($EditorHost) {
        $lines = $common + @('-andes-role', 'host', '-andes-bot', $HostBot)
        Set-Content -Path (Join-Path $root 'BenchRuns\editor-host.args') -Value $lines -Encoding UTF8
        Write-Host "Corrida $run`: pulsa Play en Sandbox_Moving (los clientes esperan hasta 2 min)."
    } else {
        $hostArgs = $common + $window + @('-andes-role', 'host', '-andes-bot', $HostBot, '-logFile', (Join-Path $out 'host.log'))
        $procs += Start-Process -FilePath $Exe -ArgumentList (Format-Args $hostArgs) -PassThru
        Start-Sleep -Seconds 3
    }

    for ($i = 1; $i -le $Clients; $i++) {
        $clientArgs = $common + @('-andes-role', 'client', '-andes-bot', $Bot, '-logFile', (Join-Path $out "client-$i.log"))
        if ($i -le $Headless) { $clientArgs += @('-batchmode', '-nographics') } else { $clientArgs += $window }
        $procs += Start-Process -FilePath $Exe -ArgumentList (Format-Args $clientArgs) -PassThru
    }

    Write-Host "Corrida $run en marcha: $players jugadores, $latencyMs ms, superficie $surface, $Duration s de medicion."
    $limit = $Duration + $Warmup + 240
    $procs | Wait-Process -Timeout $limit -ErrorAction SilentlyContinue
    foreach ($p in $procs) { if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force } }

    $report = Join-Path $out 'report.md'
    if ($EditorHost) {
        # El Editor escribe el informe cuando recibe los resumenes de los clientes.
        for ($t = 0; $t -lt 60 -and -not (Test-Path $report); $t++) { Start-Sleep -Seconds 1 }
    }
    if (Test-Path $report) {
        $verdict = Get-Content (Join-Path $out 'verdict.txt') -ErrorAction SilentlyContinue
        Write-Host "Resultado: $verdict. Informe: $report"
    } else {
        Write-Warning "La corrida $run no dejo informe. Mira los .log en $out."
    }
    return $out
}

if ($Suite) {
    $runs = @()
    foreach ($l in @(100, 100, 100, 150, 150, 150)) { $runs += Invoke-BenchRun $l $false }
    $runs += Invoke-BenchRun 100 $true
    Write-Host ''
    Write-Host 'Bateria terminada:'
    foreach ($r in $runs) {
        $v = Get-Content (Join-Path $r 'verdict.txt') -ErrorAction SilentlyContinue
        Write-Host ("  {0}  {1}" -f (Split-Path $r -Leaf), $v)
    }
} else {
    Invoke-BenchRun $Latency $Still.IsPresent | Out-Null
}
