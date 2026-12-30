# Teste do exe unico, passo 1: deixa este PC como o de um cliente que nunca teve a Argox. Roda COMO ADMINISTRADOR.
# Remove a Argox OS-214 plus por completo (fila, driver, dispositivo, pacote), reinicia o Spooler DEPOIS da remocao,
# desliga a busca automatica de drivers do Windows (para quem instalar ser o Automaxion, nao o Windows Update) e liga o
# log PrintService/Operational. Guarda o estado anterior para o 9-encerrar.ps1 voltar. Saida: 1-preparar.txt
# NAO mexe em C:\Program Files\Automaxion (o exe do teste roda da area de trabalho e nao usa aquela pasta) nem em outra impressora.
$out = Join-Path $PSScriptRoot "1-preparar.txt"
& {
    "agora: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')"
    $admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    "administrador: $admin"
    if (-not $admin) { "PAREI: abra o 'Terminal (Administrador)' e rode de novo. Nada foi alterado."; return }

    "== 0. fecha o Automaxion, se estiver aberto"
    Get-Process AutomationPlatform.Host.Desktop, AutomationPlatform.Host.Elevated, Automaxion* -ErrorAction SilentlyContinue | Stop-Process -Force -Verbose

    "== 1. fila"
    Get-Printer | Where-Object DriverName -like "Argox*" | Remove-Printer -Verbose
    Restart-Service Spooler -Force -Verbose
    Start-Sleep -Seconds 3

    "== 2. driver de impressao"
    Get-PrinterDriver | Where-Object Name -like "Argox*" | ForEach-Object { Remove-PrinterDriver -Name $_.Name -Verbose }

    "== 3. dispositivo USBPRINT da Argox"
    Get-PnpDevice | Where-Object InstanceId -like "USBPRINT\ARGOX*" | ForEach-Object { pnputil /remove-device "$($_.InstanceId)" }

    "== 4. pacote no repositorio de drivers (argox.inf)"
    $published = (pnputil /enum-drivers /class Printer | Out-String) -split "(\r?\n){2,}" |
        Where-Object { $_ -match "argox\.inf" } | ForEach-Object { if ($_ -match "(oem\d+\.inf)") { $Matches[1] } }
    foreach ($inf in $published) { pnputil /delete-driver $inf /uninstall }

    "== 5. reinicia o Spooler DEPOIS da remocao (no 23/12 o reinicio tinha sido antes)"
    Restart-Service Spooler -Force -Verbose
    "Spooler PID: $((Get-CimInstance Win32_Service -Filter "Name='Spooler'").ProcessId)"

    "== 6. busca automatica de drivers do Windows"
    $key = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\DriverSearching'
    "SearchOrderConfig anterior: $((Get-ItemProperty $key).SearchOrderConfig)  (o 9-encerrar volta a este valor)"
    Set-ItemProperty $key SearchOrderConfig 0
    "SearchOrderConfig agora: $((Get-ItemProperty $key).SearchOrderConfig)"

    "== 7. log PrintService/Operational"
    "IsEnabled anterior: $((Get-WinEvent -ListLog 'Microsoft-Windows-PrintService/Operational').IsEnabled)  (o 9-encerrar volta a este valor)"
    wevtutil set-log "Microsoft-Windows-PrintService/Operational" /enabled:true
    "IsEnabled agora: $((Get-WinEvent -ListLog 'Microsoft-Windows-PrintService/Operational').IsEnabled)"

    "== conferencia final (tudo vazio; 'pacotes' False; nenhuma pasta Automaxion-driver-*)"
    "filas:";        Get-Printer | Where-Object DriverName -like "Argox*" | Select-Object Name
    "drivers:";      Get-PrinterDriver | Where-Object Name -like "Argox*" | Select-Object Name
    "dispositivos:"; Get-PnpDevice | Where-Object InstanceId -like "USBPRINT\ARGOX*" | Select-Object InstanceId, Status
    "pacotes:";      (pnputil /enum-drivers /class Printer | Out-String) -match "argox\.inf"
    "pastas temporarias:"; Get-ChildItem $env:ProgramData -Directory -Filter "Automaxion-driver-*" | Select-Object FullName
} *>&1 | Out-File $out -Encoding utf8
Get-Content $out
