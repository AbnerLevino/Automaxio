<#
.SYNOPSIS
  Coleta, SO LEITURA, o que o Windows sabe sobre cada impressora e sobre o dispositivo ligado a ela.
  Gera um JSON para montar a tabela de VID/PID e conferir a ligacao fila -> dispositivo.

.DESCRIPTION
  Para cada fila: nome, porta, driver. Para cada dispositivo USBPRINT (presente OU nao): nome, IDs de hardware,
  IDs compativeis, codigo de erro, porta gravada no registro e o dispositivo USB "pai" (onde ficam VID e PID).
  Tambem lista dispositivos de porta serial (COM) que sao USB, para reconhecer conversor USB-serial.

  NAO escreve nada no sistema, NAO precisa de administrador, NAO coleta documentos da fila.
  Privacidade: nao grava nome de usuario nem nome da maquina; o numero de serie dos dispositivos USB
  (ultimo trecho do ID de instancia) e trocado por <serie>. O NOME DA FILA e gravado como o Windows o mostra:
  se alguem batizou a fila com um nome de pessoa, revise o arquivo antes de compartilhar.

.PARAMETER Saida
  Caminho do arquivo JSON. Sem ele, o JSON vai para a tela.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\ensaio\coletar-impressoras.ps1 -Saida impressoras.json
#>
[CmdletBinding()]
param([string]$Saida)

$ErrorActionPreference = 'Continue'
$avisos = New-Object System.Collections.Generic.List[string]

# Troca o numero de serie (3o trecho de USB\VID_xxxx&PID_xxxx\SERIE) por <serie>.
function Mascarar-Id([string]$id) {
    if ($id -match '^(USB\\VID_[0-9A-F]{4}&PID_[0-9A-F]{4}(?:&MI_[0-9A-F]{2})?)\\.+$') { return $Matches[1] + '\<serie>' }
    return $id
}

function Propriedade($instanceId, $chave) {
    try {
        $p = Get-PnpDeviceProperty -InstanceId $instanceId -KeyName $chave -ErrorAction Stop
        return $p.Data
    } catch { return $null }
}

function Tipo-De-Porta([string]$porta) {
    if (-not $porta) { return 'desconhecida' }
    switch -Regex ($porta) {
        '^USB\d+$'           { return 'usb' }
        '^COM\d+:?$'         { return 'serial' }
        '^LPT\d+:?$'         { return 'paralela' }
        '^(IP_|\d+\.\d+)'    { return 'rede-tcpip' }
        '^WSD'               { return 'rede-wsd' }
        '^(PORTPROMPT:|FILE:|nul:|NUL:|SHRFAX:|XPSPort:)$' { return 'virtual' }
        '^\\\\'              { return 'rede-compartilhada' }
        default              { return 'outra' }
    }
}

# ---- Filas ----
$filas = @()
try {
    $filas = @(Get-CimInstance Win32_Printer -ErrorAction Stop | ForEach-Object {
        [pscustomobject]@{
            nome        = $_.Name
            porta       = $_.PortName
            tipoDePorta = Tipo-De-Porta $_.PortName
            driver      = $_.DriverName
            padrao      = [bool]$_.Default
            offline     = [bool]$_.WorkOffline
        }
    })
} catch { $avisos.Add("Filas (Win32_Printer): $($_.Exception.Message)") }

# ---- Drivers (versao e fabricante) ----
$drivers = @()
try {
    $drivers = @(Get-CimInstance -Namespace root/StandardCimv2 -ClassName MSFT_PrinterDriver -ErrorAction Stop | ForEach-Object {
        # O WMI entrega a versao como um inteiro de 64 bits: 4 blocos de 16 bits = a.b.c.d.
        $v = [uint64]$_.DriverVersion
        $legivel = '{0}.{1}.{2}.{3}' -f (($v -shr 48) -band 0xFFFF), (($v -shr 32) -band 0xFFFF), (($v -shr 16) -band 0xFFFF), ($v -band 0xFFFF)
        [pscustomobject]@{ nome = $_.Name; versao = $legivel; versaoBruta = [string]$_.DriverVersion; fabricante = $_.Manufacturer }
    })
} catch { $avisos.Add("Drivers (MSFT_PrinterDriver): $($_.Exception.Message)") }

# ---- Dispositivos USBPRINT (inclui os desconectados: sem -PresentOnly) ----
$dispositivos = @()
try {
    $usbprint = @(Get-PnpDevice -ErrorAction Stop | Where-Object { $_.InstanceId -like 'USBPRINT\*' })
    $dispositivos = @($usbprint | ForEach-Object {
        $id = $_.InstanceId

        $portaRegistro = $null
        try {
            $portaRegistro = (Get-ItemProperty -LiteralPath "HKLM:\SYSTEM\CurrentControlSet\Enum\$id\Device Parameters" -Name PortName -ErrorAction Stop).PortName
        } catch { }

        $pai = Propriedade $id 'DEVPKEY_Device_Parent'
        $paiInfo = $null
        if ($pai) {
            $paiDev = Get-PnpDevice -InstanceId $pai -ErrorAction SilentlyContinue
            $paiInfo = [pscustomobject]@{
                idDeInstancia = Mascarar-Id $pai
                nome          = Propriedade $pai 'DEVPKEY_Device_FriendlyName'
                descricao     = Propriedade $pai 'DEVPKEY_Device_DeviceDesc'
                idsDeHardware = @(Propriedade $pai 'DEVPKEY_Device_HardwareIds' | ForEach-Object { $_ })
                idsCompativeis = @(Propriedade $pai 'DEVPKEY_Device_CompatibleIds' | ForEach-Object { $_ })
                codigoDeErro  = if ($paiDev) { [int]$paiDev.ConfigManagerErrorCode } else { $null }
            }
        }

        [pscustomobject]@{
            idDeInstancia  = $id
            nome           = $_.FriendlyName
            presente       = [bool]$_.Present
            status         = [string]$_.Status
            codigoDeErro   = [int]$_.ConfigManagerErrorCode
            portaNoRegistro = $portaRegistro
            idsDeHardware  = @(Propriedade $id 'DEVPKEY_Device_HardwareIds' | ForEach-Object { $_ })
            idsCompativeis = @(Propriedade $id 'DEVPKEY_Device_CompatibleIds' | ForEach-Object { $_ })
            dispositivoUsb = $paiInfo
        }
    })
} catch { $avisos.Add("Dispositivos USBPRINT (Get-PnpDevice): $($_.Exception.Message)") }

# ---- Portas seriais que sao USB (conversor USB-serial: o VID/PID e do chip, nao da impressora) ----
$seriaisUsb = @()
try {
    $seriaisUsb = @(Get-PnpDevice -Class Ports -ErrorAction Stop | Where-Object { $_.InstanceId -like 'USB\*' -or $_.InstanceId -like 'FTDIBUS\*' } | ForEach-Object {
        [pscustomobject]@{
            idDeInstancia = Mascarar-Id $_.InstanceId
            nome          = $_.FriendlyName
            presente      = [bool]$_.Present
            codigoDeErro  = [int]$_.ConfigManagerErrorCode
            idsDeHardware = @(Propriedade $_.InstanceId 'DEVPKEY_Device_HardwareIds' | ForEach-Object { $_ })
        }
    })
} catch { $avisos.Add("Portas seriais (Get-PnpDevice -Class Ports): $($_.Exception.Message)") }

# ---- Dispositivos USB PRESENTES com erro (o caso "sem driver": sem driver nao existe no USBPRINT, aparece como
# "Dispositivo desconhecido" USB\VID_xxxx com codigo 28). Entram todos os USB com erro; 'pareceImpressora' = o
# dispositivo diz ser da classe USB 07 (impressora) nos IDs de hardware ou compativeis.
$usbComErro = @()
try {
    $usbComErro = @(Get-PnpDevice -PresentOnly -ErrorAction Stop | Where-Object { $_.InstanceId -like 'USB\*' -and [int]$_.ConfigManagerErrorCode -ne 0 } | ForEach-Object {
        $hw = @(Propriedade $_.InstanceId 'DEVPKEY_Device_HardwareIds' | ForEach-Object { $_ })
        $comp = @(Propriedade $_.InstanceId 'DEVPKEY_Device_CompatibleIds' | ForEach-Object { $_ })
        [pscustomobject]@{
            idDeInstancia  = Mascarar-Id $_.InstanceId
            nome           = $_.FriendlyName
            classe         = [string]$_.Class
            codigoDeErro   = [int]$_.ConfigManagerErrorCode
            pareceImpressora = [bool](@($hw + $comp) | Where-Object { $_ -match 'Class_07' })
            idsDeHardware  = $hw
            idsCompativeis = $comp
        }
    })
} catch { $avisos.Add("USB com erro (Get-PnpDevice -PresentOnly): $($_.Exception.Message)") }

# ---- Ligacao fila -> dispositivo, so por conferencia (a regra de verdade fica no codigo) ----
$ligacoes = @($filas | ForEach-Object {
    $porta = $_.porta
    $achados = @()
    if ($_.tipoDePorta -eq 'usb') { $achados = @($dispositivos | Where-Object { $_.portaNoRegistro -eq $porta }) }
    [pscustomobject]@{
        fila            = $_.nome
        porta           = $porta
        dispositivos    = @($achados | ForEach-Object { $_.idDeInstancia })
        presentesAgora  = @($achados | Where-Object { $_.presente }).Count
    }
})

$resultado = [pscustomobject]@{
    versaoDoFormato = 1
    coletadoEmUtc   = (Get-Date).ToUniversalTime().ToString('o')
    windows         = [Environment]::OSVersion.VersionString
    filas           = $filas
    drivers         = $drivers
    dispositivosUsbPrint = $dispositivos
    portasSeriaisUsb = $seriaisUsb
    usbPresentesComErro = $usbComErro
    ligacoes       = $ligacoes
    avisos          = @($avisos)
}

$json = $resultado | ConvertTo-Json -Depth 8
if ($Saida) {
    [System.IO.File]::WriteAllText($Saida, $json, (New-Object System.Text.UTF8Encoding($false)))
    Write-Host "Gerado: $Saida"
} else {
    $json
}
