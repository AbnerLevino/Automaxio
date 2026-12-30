# Teste do exe unico, encerramento. Roda COMO ADMINISTRADOR. Saida: 9-encerrar.txt
# Volta a busca automatica de drivers e o log PrintService/Operational aos valores que o 1-preparar.txt anotou.
# Nao mexe em nenhuma impressora, fila ou driver (a Argox instalada pelo Automaxion fica).
param([int]$SearchOrderConfig = 1, [bool]$LogEnabled = $false)
$out = Join-Path $PSScriptRoot "9-encerrar.txt"
& {
    "agora: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')"
    $admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    "administrador: $admin"
    if (-not $admin) { "PAREI: abra o 'Terminal (Administrador)' e rode de novo. Nada foi alterado."; return }

    $key = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\DriverSearching'
    Set-ItemProperty $key SearchOrderConfig $SearchOrderConfig
    "SearchOrderConfig=$((Get-ItemProperty $key).SearchOrderConfig)  (esperado: $SearchOrderConfig)"

    wevtutil set-log "Microsoft-Windows-PrintService/Operational" "/enabled:$($LogEnabled.ToString().ToLower())"
    "log PrintService/Operational: IsEnabled=$((Get-WinEvent -ListLog 'Microsoft-Windows-PrintService/Operational').IsEnabled)  (esperado: $LogEnabled)"

    "pastas temporarias que sobraram (esperado: nenhuma):"
    Get-ChildItem $env:ProgramData -Directory -Filter "Automaxion-driver-*" | Select-Object FullName
} *>&1 | Out-File $out -Encoding utf8
Get-Content $out
