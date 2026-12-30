using System.Drawing;
using System.Drawing.Drawing2D;
using AutomationPlatform.Diagnostics.Printing;
using static AutomationPlatform.Diagnostics.Printing.TestPageContent;

namespace AutomationPlatform.Platform.Windows;

/// <summary>
/// Desenha a etiqueta de teste (<see cref="TestPageContent.TestLabel"/>) em milímetros, só em preto. O mesmo desenho vai para a
/// impressora (<see cref="TestPagePrinter"/>) e para uma imagem de prévia (<see cref="Preview"/>), para conferir sem gastar etiqueta.
/// As barras do código seguem a grade de pontos da cabeça (203 dpi) para saírem nítidas.
/// </summary>
public static class TestLabelRenderer
{
    /// <summary>Um ponto da cabeça de 203 dpi, em mm (as larguras finas são múltiplos dele).</summary>
    private const float Dot = 25.4f / 203f;
    private const string Face = "Arial";

    public static void Draw(Graphics g, TestLabel label, float widthMm, float heightMm)
    {
        g.PageUnit = GraphicsUnit.Millimeter;
        g.SmoothingMode = SmoothingMode.None;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.SingleBitPerPixelGridFit;   // térmica: sem cinza

        // 1. Moldura e os 4 cantos: se algum não sai, o tamanho configurado não bate com o rolo.
        using (var thin = new Pen(Color.Black, 3 * Dot))
            g.DrawRectangle(thin, 1.6f, 1.6f, widthMm - 3.2f, heightMm - 3.2f);
        using (var thick = new Pen(Color.Black, 6 * Dot))
        {
            const float at = 0.6f, arm = 3.2f;
            float r = widthMm - at, b = heightMm - at;
            g.DrawLines(thick, new PointF[] { new(at, at + arm), new(at, at), new(at + arm, at) });
            g.DrawLines(thick, new PointF[] { new(r - arm, at), new(r, at), new(r, at + arm) });
            g.DrawLines(thick, new PointF[] { new(at, b - arm), new(at, b), new(at + arm, b) });
            g.DrawLines(thick, new PointF[] { new(r - arm, b), new(r, b), new(r, b - arm) });
        }

        if (label.Compact) DrawCompact(g, label, widthMm, heightMm);
        else DrawFull(g, label, widthMm, heightMm);
    }

    private static void DrawCompact(Graphics g, TestLabel label, float w, float h)
    {
        const float pad = 4.2f;
        var codeWidth = label.Protocol is null ? 0 : Math.Min(40f, w * 0.40f);
        var textWidth = w - 2 * pad - (codeWidth > 0 ? codeWidth + 3f : 0);
        var y = pad;
        y = Brand(g, pad, y, 4.6f, 7f, false) + 1.6f;
        y = Write(g, label.Title, 11.5f, FontStyle.Bold, pad, y, textWidth) + 0.3f;
        Write(g, label.Lead, 6.5f, FontStyle.Regular, pad, y, textWidth);

        // Os fatos encostados embaixo, acima do crédito.
        // Sem rótulos aqui: um valor igual ao nome da impressora (o driver costuma ter o mesmo nome) não se repete.
        var lines = label.Facts.Select(f => f.Value).Where((v, i) => i == 0 || v != label.Facts[0].Value).ToList();
        var credit = Measure(g, label.Credit, 4.6f, textWidth);
        var block = lines.Sum(l => Measure(g, l, 5.8f, textWidth));
        var fy = h - pad - credit - 0.8f - block;
        for (var i = 0; i < lines.Count; i++)
            fy = Write(g, lines[i], 5.8f, i == 0 ? FontStyle.Bold : FontStyle.Regular, pad, fy, textWidth);
        Write(g, label.Credit, 4.6f, FontStyle.Regular, pad, h - pad - credit, textWidth);

        if (label.Protocol is { } protocol)
        {
            var x = w - pad - codeWidth;
            var barHeight = Math.Max(6f, Math.Min(15f, h - 2 * pad - 9f));
            var top = (h - barHeight - 7f) / 2;
            var drawn = Barcode(g, protocol, x, top, codeWidth, barHeight);
            Centered(g, protocol, 7f, FontStyle.Bold, drawn.X, top + barHeight + 0.8f, drawn.Width);
            Centered(g, "protocolo do atendimento", 4.6f, FontStyle.Regular, drawn.X, top + barHeight + 4f, drawn.Width);
        }
    }

    private static void DrawFull(Graphics g, TestLabel label, float w, float h)
    {
        const float pad = 6f;
        var inner = w - 2 * pad;
        var y = Brand(g, pad, pad, 7f, 9.5f, true);

        // "OK" num contorno à direita, na altura da marca.
        using (var pen = new Pen(Color.Black, 3 * Dot))
        using (var font = new Font(Face, 7f, FontStyle.Bold, GraphicsUnit.Point))
        {
            var size = g.MeasureString("OK", font);
            var box = new RectangleF(w - pad - size.Width - 4f, pad + 1.2f, size.Width + 4f, size.Height + 0.8f);
            using var path = Rounded(box, box.Height / 2);
            g.DrawPath(pen, path);
            g.DrawString("OK", font, Brushes.Black, box.X + 2f, box.Y + 0.4f);
        }

        y += 4f;
        g.FillRectangle(Brushes.Black, pad, y, inner, 3 * Dot);
        y += 4.5f;
        y = Write(g, label.Title, 21f, FontStyle.Bold, pad, y, inner) + 1.2f;
        y = Write(g, label.Lead, 8.5f, FontStyle.Regular, pad, y, inner) + 4f;

        using (var keyFont = new Font(Face, 7.8f, FontStyle.Regular, GraphicsUnit.Point))
        using (var valueFont = new Font(Face, 7.8f, FontStyle.Bold, GraphicsUnit.Point))
        {
            foreach (var (key, value) in label.Facts)
            {
                var keyWidth = 24f;
                var valueSize = g.MeasureString(value, valueFont, (int)Math.Ceiling(inner - keyWidth));
                g.DrawString(key, keyFont, Brushes.Black, pad, y + 1f);
                using var right = new StringFormat { Alignment = StringAlignment.Far };
                g.DrawString(value, valueFont, Brushes.Black, new RectangleF(pad + keyWidth, y + 1f, inner - keyWidth, valueSize.Height + 0.5f), right);
                y += Math.Max(valueSize.Height, 3.4f) + 1.6f;
                g.FillRectangle(Brushes.Black, pad, y, inner, 2 * Dot);
                y += 0.4f;
            }
        }

        // 4. Faixa da cabeça e 4 linhas (1, 2, 3 e 5 pontos): risco branco = ponto queimado; linha sumida = temperatura.
        y += 4f;
        y = Write(g, "TESTE DA CABEÇA DE IMPRESSÃO", 6.2f, FontStyle.Bold, pad, y, inner) + 0.8f;
        g.FillRectangle(Brushes.Black, pad, y, inner, 3.4f);
        y += 4.6f;
        var gap = 1.5f;
        var each = (inner - 3 * gap) / 4;
        int[] dots = [1, 2, 3, 5];
        for (var i = 0; i < dots.Length; i++)
            g.FillRectangle(Brushes.Black, pad + i * (each + gap), y + 5 * Dot - dots[i] * Dot, each, dots[i] * Dot);
        y += 5 * Dot + 1.2f;
        Write(g, "Faixa sem riscos brancos = cabeça inteira · as 4 linhas aparecem = nitidez boa", 6f, FontStyle.Regular, pad, y, inner);

        // 5. O protocolo em código de barras, encostado embaixo, e o crédito do autor.
        var creditHeight = Measure(g, label.Credit, 5.4f, inner);
        var bottom = h - pad - creditHeight - 1.4f;
        if (label.Protocol is { } protocol)
        {
            var barHeight = Math.Min(17f, Math.Max(8f, (bottom - y) * 0.35f));
            var top = bottom - 12.5f - barHeight;
            var drawn = Barcode(g, protocol, pad + inner * 0.12f, top, inner * 0.76f, barHeight);
            Centered(g, Spaced(protocol), 11f, FontStyle.Bold, drawn.X - 10f, top + barHeight + 1f, drawn.Width + 20f);
            Centered(g, "Protocolo do atendimento · o suporte encontra tudo por este código", 6f, FontStyle.Regular, pad, top + barHeight + 6.6f, inner);
        }
        Centered(g, label.Credit, 5.4f, FontStyle.Regular, pad, h - pad - creditHeight, inner);
    }

    /// <summary>A marca: o quadradinho preto com a impressora vazada e "AUTOMAXION" ao lado; devolve onde termina.</summary>
    private static float Brand(Graphics g, float x, float y, float size, float points, bool subtitle)
    {
        using (var path = Rounded(new RectangleF(x, y, size, size), size * 0.24f))
            g.FillPath(Brushes.Black, path);
        // Impressora vazada em branco: papel de cima, corpo e a folha saindo.
        using (var pen = new Pen(Color.White, Math.Max(2 * Dot, size * 0.09f)) { LineJoin = LineJoin.Round })
        {
            float u = size / 24f;
            g.DrawLines(pen, new PointF[] { new(x + 7 * u, y + 9 * u), new(x + 7 * u, y + 4.5f * u), new(x + 17 * u, y + 4.5f * u), new(x + 17 * u, y + 9 * u) });
            g.DrawRectangle(pen, x + 4.5f * u, y + 9 * u, 15 * u, 7.5f * u);
            g.DrawRectangle(pen, x + 8 * u, y + 13.5f * u, 8 * u, 6.5f * u);
        }
        using var font = new Font(Face, points, FontStyle.Bold, GraphicsUnit.Point);
        var text = Spaced("AUTOMAXION");
        var height = g.MeasureString(text, font).Height;
        var textY = subtitle ? y - 0.3f : y + (size - height) / 2;
        g.DrawString(text, font, Brushes.Black, x + size + 1.8f, textY);
        if (subtitle)
        {
            using var small = new Font(Face, points * 0.62f, FontStyle.Regular, GraphicsUnit.Point);
            g.DrawString(Spaced("ETIQUETA DE TESTE"), small, Brushes.Black, x + size + 1.8f, textY + height - 0.6f);
        }
        return y + size;
    }

    /// <summary>Desenha o Code 128 dentro da largura dada, com módulos inteiros em pontos da cabeça; devolve o retângulo usado.</summary>
    private static RectangleF Barcode(Graphics g, string text, float x, float y, float maxWidth, float height)
    {
        var modules = Code128.Modules(text);
        var dotsPerModule = Math.Max(1, (int)Math.Floor(maxWidth / (modules.Length * Dot)));
        var module = dotsPerModule * Dot;
        var width = modules.Length * module;
        var left = x + (maxWidth - width) / 2;
        for (var i = 0; i < modules.Length; i++)
        {
            if (!modules[i]) continue;
            var run = 1;
            while (i + run < modules.Length && modules[i + run]) run++;
            g.FillRectangle(Brushes.Black, left + i * module, y, run * module, height);
            i += run - 1;
        }
        var quiet = Code128.QuietZone * module;
        return new RectangleF(left + quiet, y, width - 2 * quiet, height);
    }

    private static float Write(Graphics g, string text, float points, FontStyle style, float x, float y, float width)
    {
        using var font = new Font(Face, points, style, GraphicsUnit.Point);
        var size = g.MeasureString(text, font, (int)Math.Ceiling(width));
        g.DrawString(text, font, Brushes.Black, new RectangleF(x, y, width, size.Height + 0.5f));
        return y + size.Height;
    }

    private static void Centered(Graphics g, string text, float points, FontStyle style, float x, float y, float width)
    {
        using var font = new Font(Face, points, style, GraphicsUnit.Point);
        using var center = new StringFormat { Alignment = StringAlignment.Center };
        var size = g.MeasureString(text, font, (int)Math.Ceiling(width));
        g.DrawString(text, font, Brushes.Black, new RectangleF(x, y, width, size.Height + 0.5f), center);
    }

    private static float Measure(Graphics g, string text, float points, float width)
    {
        using var font = new Font(Face, points, FontStyle.Regular, GraphicsUnit.Point);
        return g.MeasureString(text, font, (int)Math.Ceiling(width)).Height;
    }

    /// <summary>Espaço fino entre as letras (o System.Drawing não tem espaçamento de letra).</summary>
    private static string Spaced(string text) => string.Join(" ", text.ToCharArray());

    private static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// <summary>A mesma etiqueta numa imagem preta e branca de 203 dpi (para conferir na tela e nos testes).</summary>
    public static Bitmap Preview(TestLabel label, float widthMm, float heightMm, int dpi = 203)
    {
        var bitmap = new Bitmap((int)Math.Round(widthMm / 25.4f * dpi), (int)Math.Round(heightMm / 25.4f * dpi));
        bitmap.SetResolution(dpi, dpi);
        using var g = Graphics.FromImage(bitmap);
        g.Clear(Color.White);
        Draw(g, label, widthMm, heightMm);
        return bitmap;
    }
}
