# Teste guiado: liga o log "Microsoft-Windows-PrintService/Operational" (onde o Windows registra cada trabalho de
# impressao, sucesso ou erro). Roda COMO ADMINISTRADOR. Guarda o estado anterior para voltar no fim.
# Saida: p3-ligar-log-impressao.txt. Nao mexe em nenhuma impressora.
$out = Join-Path $PSScriptRoot "p3-ligar-log-impressao.txt"
& {
    "agora: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')"
    $admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    "administrador: $admin"
    if (-not $admin) { "PAREI: abra o 'Terminal (Administrador)' e rode de novo. Nada foi alterado."; return }

    $log = Get-WinEvent -ListLog "Microsoft-Windows-PrintService/Operational"
    "estado anterior: IsEnabled=$($log.IsEnabled)  (voltar a este valor no fim)"
    if (-not $log.IsEnabled) { wevtutil set-log "Microsoft-Windows-PrintService/Operational" /enabled:true }
    $log = Get-WinEvent -ListLog "Microsoft-Windows-PrintService/Operational"
    "estado agora:    IsEnabled=$($log.IsEnabled)"
} *>&1 | Out-File $out -Encoding utf8
Get-Content $out
