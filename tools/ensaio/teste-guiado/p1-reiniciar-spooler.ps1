# Teste guiado, passo 1: reinicia SO o servico de impressao (Spooler), no lugar do reinicio do computador.
# Roda COMO ADMINISTRADOR. Nao remove nada e nao mexe em nenhuma impressora. Saida: p1-reiniciar-spooler.txt
$out = Join-Path $PSScriptRoot "p1-reiniciar-spooler.txt"
& {
    "agora: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')"
    $admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    "administrador: $admin"
    if (-not $admin) { "PAREI: abra o 'Terminal (Administrador)' e rode de novo. Nada foi alterado."; return }

    $antes = Get-CimInstance Win32_Service -Filter "Name='Spooler'"
    "spooler antes: $($antes.State), PID $($antes.ProcessId), iniciou $((Get-Process -Id $antes.ProcessId).StartTime)"
    try { Restart-Service Spooler -Force -ErrorAction Stop; "Restart-Service: ok" } catch { "Restart-Service FALHOU: $($_.Exception.Message)" }
    Start-Sleep -Seconds 3
    $depois = Get-CimInstance Win32_Service -Filter "Name='Spooler'"
    "spooler depois: $($depois.State), PID $($depois.ProcessId), iniciou $((Get-Process -Id $depois.ProcessId).StartTime)"
} *>&1 | Out-File $out -Encoding utf8
Get-Content $out
