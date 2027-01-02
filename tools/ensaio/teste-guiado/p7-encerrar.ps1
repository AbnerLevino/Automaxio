# Teste guiado, encerramento. Roda COMO ADMINISTRADOR. Saida: p7-encerrar.txt
# 1) volta o log PrintService/Operational ao estado anterior ao teste (estava DESLIGADO: IsEnabled=False);
# 2) volta a busca automatica de drivers do Windows ao normal (SearchOrderConfig = 1).
# Nao mexe em nenhuma impressora, fila ou driver.
$out = Join-Path $PSScriptRoot "p7-encerrar.txt"
& {
    "agora: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')"
    $admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    "administrador: $admin"
    if (-not $admin) { "PAREI: abra o 'Terminal (Administrador)' e rode de novo. Nada foi alterado."; return }

    wevtutil set-log "Microsoft-Windows-PrintService/Operational" /enabled:false
    "log PrintService/Operational: IsEnabled=$((Get-WinEvent -ListLog 'Microsoft-Windows-PrintService/Operational').IsEnabled)  (esperado: False)"

    $key = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\DriverSearching'
    Set-ItemProperty $key SearchOrderConfig 1
    "SearchOrderConfig=$((Get-ItemProperty $key).SearchOrderConfig)  (esperado: 1)"
} *>&1 | Out-File $out -Encoding utf8
Get-Content $out
