# Teste do exe unico: monitor SO DE LEITURA (sem administrador). A cada 1 s grava em monitor.log, com horario, o que MUDOU
# em: filas, drivers Argox, dispositivo USBPRINT da Argox, trabalhos de impressao, PID do Spooler, processos do Automaxion,
# pnputil e drvinst, e a pasta temporaria do pacote embutido (%ProgramData%\Automaxion-driver-*). Para parar: criar PARAR.
$dir = $PSScriptRoot
$log = Join-Path $dir "monitor.log"
$stop = Join-Path $dir "PARAR"
Remove-Item $stop -ErrorAction SilentlyContinue
"$(Get-Date -Format 'HH:mm:ss.fff') monitor iniciado" | Out-File $log -Encoding utf8

$last = @{}
function Note([string]$key, [string]$value) {
    if ($last[$key] -ne $value) {
        $script:last[$key] = $value
        "$(Get-Date -Format 'HH:mm:ss.fff') [$key] $value" | Out-File $log -Append -Encoding utf8
    }
}

while (-not (Test-Path $stop)) {
    try {
        Note "filas" ((Get-Printer -ErrorAction Stop | ForEach-Object { "$($_.Name)|$($_.PortName)|$($_.DriverName)|$($_.PrinterStatus)" }) -join " ;; ")
        Note "drivers-argox" ((Get-PrinterDriver -ErrorAction Stop | Where-Object Name -like "*Argox*" | ForEach-Object Name) -join " ;; ")
        Note "usbprint-argox" ((Get-PnpDevice -ErrorAction SilentlyContinue | Where-Object InstanceId -like "USBPRINT\ARGOX*" | ForEach-Object { "$($_.Status)|$($_.FriendlyName)" }) -join " ;; ")
        $jobs = foreach ($p in Get-Printer -ErrorAction SilentlyContinue) {
            Get-PrintJob -PrinterName $p.Name -ErrorAction SilentlyContinue | ForEach-Object { "$($p.Name)#$($_.Id)|$($_.DocumentName)|$($_.JobStatus)|$($_.TotalPages)pg" }
        }
        Note "trabalhos" ($jobs -join " ;; ")
        Note "spooler" ("PID " + (Get-CimInstance Win32_Service -Filter "Name='Spooler'").ProcessId)
        Note "processos" ((Get-Process Automaxion*, AutomationPlatform.Host.Desktop, pnputil, drvinst -ErrorAction SilentlyContinue |
            ForEach-Object { "$($_.Name)#$($_.Id)" }) -join " ;; ")
        Note "pasta-temporaria" ((Get-ChildItem $env:ProgramData -Directory -Filter "Automaxion-driver-*" -ErrorAction SilentlyContinue |
            ForEach-Object { $_.Name }) -join " ;; ")
    }
    catch { Note "erro-leitura" $_.Exception.Message }
    Start-Sleep -Seconds 1
}
"$(Get-Date -Format 'HH:mm:ss.fff') monitor parado" | Out-File $log -Append -Encoding utf8
