# Coleta o estado que o compartilhamento mexe. SOMENTE LEITURA no computador: só grava os arquivos de saída.
# Uso (PowerShell como administrador): .\coletar-estado.ps1 -Momento antes
param([Parameter(Mandatory)][string]$Momento, [string]$Destino = "$env:USERPROFILE\Desktop\ensaio")

$pasta = Join-Path $Destino "$env:COMPUTERNAME-$Momento"
New-Item -ItemType Directory -Force -Path $pasta | Out-Null

function Ler($chave, $nome) {
    $item = Get-ItemProperty -Path $chave -Name $nome -ErrorAction SilentlyContinue
    if ($null -eq $item) { "$nome = (não existe)   [$chave]" } else { "$nome = $($item.$nome)   [$chave]" }
}

@(
    Ler 'HKLM:\SYSTEM\CurrentControlSet\Control\Lsa' 'forceguest'
    Ler 'HKLM:\SYSTEM\CurrentControlSet\Control\Print' 'RpcAuthnLevelPrivacyEnabled'
    Ler 'HKLM:\SOFTWARE\Policies\Microsoft\Windows NT\Printers\RPC' 'RpcProtocols'
    Ler 'HKLM:\SOFTWARE\Policies\Microsoft\Windows NT\Printers\RPC' 'RpcUseNamedPipeProtocol'
    Ler 'HKLM:\SYSTEM\CurrentControlSet\Services\LanmanWorkstation\Parameters' 'AllowInsecureGuestAuth'
    Ler 'HKLM:\SYSTEM\CurrentControlSet\Services\LanmanWorkstation\Parameters' 'RequireSecuritySignature'
    Ler 'HKLM:\SYSTEM\CurrentControlSet\Services\LanmanServer\Parameters' 'RequireSecuritySignature'
) | Set-Content "$pasta\registro.txt" -Encoding UTF8

Get-CimInstance Win32_OperatingSystem | Select-Object Caption, Version, BuildNumber | Format-List | Out-File "$pasta\windows.txt"
Get-LocalUser | Where-Object { $_.SID -like '*-501' -or $_.Name -eq 'automaxion-print' } |
    Select-Object Name, Enabled, PasswordLastSet | Format-Table -AutoSize | Out-File "$pasta\contas.txt"
Get-NetFirewallRule -Group '@FirewallAPI.dll,-32752', '@FirewallAPI.dll,-28502' |
    Select-Object Group, DisplayName, Profile, Direction, Enabled | Sort-Object Group, DisplayName |
    Export-Csv "$pasta\firewall.csv" -NoTypeInformation -Encoding UTF8
Get-Service FDResPub, SSDPSRV, upnphost, fdPHost, LanmanServer, Spooler |
    Select-Object Name, Status, StartType | Format-Table -AutoSize | Out-File "$pasta\servicos.txt"
Get-SmbShare | Select-Object Name, Path, ShareType | Format-Table -AutoSize | Out-File "$pasta\compartilhamentos.txt"
Get-NetConnectionProfile | Select-Object Name, NetworkCategory, DomainAuthenticationKind | Format-List | Out-File "$pasta\rede.txt"

secedit /export /cfg "$pasta\secedit.inf" | Out-Null

$historico = "$env:ProgramData\Automaxion\historico-compartilhamento.json"
if (Test-Path $historico) { Copy-Item $historico $pasta }

Write-Host "Estado gravado em $pasta"
