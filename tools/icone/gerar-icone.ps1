<#
.SYNOPSIS
  Gera os dois icones do Automaxion em Host.Desktop\Assets a partir do simbolo do autor (Arktall).

.DESCRIPTION
  Desenha, com o WPF, o mesmo simbolo de Diagnostics.Printing\AuthorMark.cs (grade de 256 x 256, azul #087BFF), nos tamanhos
  16, 20, 24, 32, 40, 48, 64, 128 e 256 px, e junta cada versao num .ico (cada tamanho guardado como PNG, aceito pelo
  Windows Vista em diante):
  - automaxion.ico: sobre um quadrado branco de cantos arredondados (o "icone de app" das boas-vindas). E o icone do exe,
    o que aparece na area de trabalho e no Explorer.
  - automaxion-janela.ico: so o simbolo, sem fundo, ocupando quase todo o quadro. E o da barra de titulo, da barra de
    tarefas e da bandeja, onde o simbolo sozinho se destaca mais (decisao do autor).
  Rodar de novo so quando o simbolo mudar; os caminhos abaixo sao copia dos de AuthorMark.cs.

.EXAMPLE
  powershell -STA -ExecutionPolicy Bypass -File tools\icone\gerar-icone.ps1
#>
[CmdletBinding()]
param([string]$Pasta)

Add-Type -AssemblyName PresentationCore, WindowsBase
$ErrorActionPreference = 'Stop'
# No Windows PowerShell 5.1 o $PSScriptRoot ainda nao existe no param(): o padrao e montado aqui.
if (-not $Pasta) { $Pasta = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\Host.Desktop\Assets')) }

$outline = 'M52 78 L128 40 L204 73 L204 174 L158 203'
$speaker = 'M48 111 H78 L145 85 Q154 82 154 92 V157 Q154 166 145 163 L78 138 H48 Q40 138 40 130 V119 Q40 111 48 111 Z'
$lowerBar = 'M51 160 L99 168 Q107 169 107 177 Q107 185 98 185 H51 Q40 185 40 174 V171 Q40 158 51 160 Z'
$blue = [System.Windows.Media.Color]::FromRgb(0x08, 0x7B, 0xFF)
# Onde o simbolo fica na grade de 256 (com a metade do traco de 22): de 29 a 215 nos dois eixos.
$markFrom = 29; $markSize = 186

function Simbolo($dc, [double]$x, [double]$y, [double]$side) {
    $scale = $side / $markSize
    $dc.PushTransform((New-Object System.Windows.Media.TranslateTransform($x, $y)))
    $dc.PushTransform((New-Object System.Windows.Media.ScaleTransform($scale, $scale)))
    $dc.PushTransform((New-Object System.Windows.Media.TranslateTransform(-$markFrom, -$markFrom)))
    $brush = New-Object System.Windows.Media.SolidColorBrush($blue)
    $pen = New-Object System.Windows.Media.Pen($brush, 22)
    $pen.StartLineCap = 'Round'; $pen.EndLineCap = 'Round'; $pen.LineJoin = 'Round'
    $dc.DrawGeometry($null, $pen, [System.Windows.Media.Geometry]::Parse($outline))
    $dc.DrawGeometry($brush, $null, [System.Windows.Media.Geometry]::Parse($speaker))
    $dc.DrawGeometry($brush, $null, [System.Windows.Media.Geometry]::Parse($lowerBar))
    $dc.Pop(); $dc.Pop(); $dc.Pop()
}

function Desenhar([int]$px, [bool]$comFundo) {
    $visual = New-Object System.Windows.Media.DrawingVisual
    $dc = $visual.RenderOpen()
    if ($comFundo) {
        # O quadrado branco: ocupa quase tudo, cantos de 22%, um degrade bem leve e traco fino; o simbolo com folga dentro.
        $inset = if ($px -le 24) { 0.5 } else { [Math]::Max(1, $px * 0.03) }
        $side = $px - 2 * $inset
        $radius = $side * 0.22
        $fill = New-Object System.Windows.Media.LinearGradientBrush(
            [System.Windows.Media.Color]::FromRgb(0xFF, 0xFF, 0xFF), [System.Windows.Media.Color]::FromRgb(0xEC, 0xEF, 0xF5), 90)
        $border = New-Object System.Windows.Media.Pen(
            (New-Object System.Windows.Media.SolidColorBrush([System.Windows.Media.Color]::FromArgb(0x33, 0, 0, 0))), [Math]::Max(1, $px / 128))
        $dc.DrawRoundedRectangle($fill, $border, (New-Object System.Windows.Rect($inset, $inset, $side, $side)), $radius, $radius)
        $pad = $side * $(if ($px -le 24) { 0.17 } else { 0.22 })
        Simbolo $dc ($inset + $pad) ($inset + $pad) ($side - 2 * $pad)
    } else {
        # So o simbolo, quase encostando nas bordas (uma folga minima para o traco arredondado nao ser cortado).
        $pad = [Math]::Max(0.5, $px * 0.04)
        Simbolo $dc $pad $pad ($px - 2 * $pad)
    }
    $dc.Close()

    $bitmap = New-Object System.Windows.Media.Imaging.RenderTargetBitmap($px, $px, 96, 96, [System.Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $encoder = New-Object System.Windows.Media.Imaging.PngBitmapEncoder
    $encoder.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $stream = New-Object System.IO.MemoryStream
    $encoder.Save($stream)
    return , $stream.ToArray()
}

function Gravar-Ico([string]$arquivo, [bool]$comFundo) {
    $sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
    $images = foreach ($s in $sizes) { , (Desenhar $s $comFundo) }

    # Formato .ico: cabecalho (6 bytes), uma entrada de 16 bytes por imagem, depois as imagens (PNG).
    $out = New-Object System.IO.MemoryStream
    $w = New-Object System.IO.BinaryWriter($out)
    $w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $s = $sizes[$i]; $data = $images[$i]
        $w.Write([byte]($s % 256)); $w.Write([byte]($s % 256))   # 256 vira 0, como manda o formato
        $w.Write([byte]0); $w.Write([byte]0)
        $w.Write([UInt16]1); $w.Write([UInt16]32)
        $w.Write([UInt32]$data.Length); $w.Write([UInt32]$offset)
        $offset += $data.Length
    }
    foreach ($data in $images) { $w.Write($data) }
    $w.Flush()
    $caminho = Join-Path $Pasta $arquivo
    [System.IO.File]::WriteAllBytes($caminho, $out.ToArray())

    # Previas em PNG (256, 32 e 16 px) na pasta temporaria, so para conferir o desenho.
    $nome = [System.IO.Path]::GetFileNameWithoutExtension($arquivo)
    foreach ($i in 0, 3, 8) { [System.IO.File]::WriteAllBytes((Join-Path ([System.IO.Path]::GetTempPath()) "$nome-$($sizes[$i]).png"), $images[$i]) }
    "icone gerado: $caminho ($($out.Length) bytes, $($sizes.Count) tamanhos)"
}

if (-not (Test-Path $Pasta)) { New-Item -ItemType Directory -Force $Pasta | Out-Null }
Gravar-Ico 'automaxion.ico' $true
Gravar-Ico 'automaxion-janela.ico' $false
