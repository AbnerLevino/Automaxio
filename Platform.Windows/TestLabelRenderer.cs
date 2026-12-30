using System.Drawing;
using System.Drawing.Drawing2D;
using AutomationPlatform.Diagnostics.Printing;
using static AutomationPlatform.Diagnostics.Printing.TestPageContent;

namespace AutomationPlatform.Platform.Windows;

/// <summary>
/// Desenha a etiqueta de teste (<see cref="TestPageContent.TestLabel"/>) em milímetros, só em preto. O mesmo desenho vai para a
/// impressora (<see cref="TestPagePrinter"/>) e para uma imagem de prévia (<see cref="Preview"/>), para conferir sem gastar etiqueta.
/// Os traços finos seguem a grade de pontos da cabeça (203 dpi) para saírem nítidos.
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
        var side = Math.Min(30f, w * 0.30f);
        var textWidth = w - 2 * pad - side - 3f;
        var y = pad;
        y = Brand(g, pad, y, 4.6f, 7f, false) + 1.6f;
        y = Write(g, label.Title, 11.5f, FontStyle.Bold, pad, y, textWidth) + 0.3f;
        Write(g, label.Lead, 6.5f, FontStyle.Regular, pad, y, textWidth);

        // Os fatos encostados embaixo. Sem rótulos aqui: um valor igual ao nome da impressora (o driver costuma ter o mesmo
        // nome) não se repete; o protocolo vai em negrito.
        var lines = label.Facts.Where((f, i) => i == 0 || f.Value != label.Facts[0].Value).ToList();
        var block = lines.Sum(l => Measure(g, l.Value, 5.8f, textWidth));
        var fy = h - pad - block;
        for (var i = 0; i < lines.Count; i++)
        {
            var bold = i == 0 || lines[i].Key == "Protocolo";
            var text = lines[i].Key == "Protocolo" ? $"Protocolo {lines[i].Value}" : lines[i].Value;
            fy = Write(g, text, 5.8f, bold ? FontStyle.Bold : FontStyle.Regular, pad, fy, textWidth);
        }

        // O símbolo do autor à direita, com a assinatura embaixo.
        var signature = Measure(g, label.Signature, 4.6f, side + 2f);
        var markSize = Math.Min(side, h - 2 * pad - signature - 2f);
        var x = w - pad - side;
        var top = (h - markSize - signature - 1.5f) / 2;
        Mark(g, x + (side - markSize) / 2, top, markSize);
        Centered(g, label.Signature, 4.6f, FontStyle.Regular, x - 1f, top + markSize + 1.5f, side + 2f);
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
        using (var right = new StringFormat { Alignment = StringAlignment.Far })
        {
            foreach (var (key, value) in label.Facts)
            {
                const float keyWidth = 24f;
                var valueSize = g.MeasureString(value, valueFont, (int)Math.Ceiling(inner - keyWidth));
                g.DrawString(key, keyFont, Brushes.Black, pad, y + 1f);
                g.DrawString(value, valueFont, Brushes.Black, new RectangleF(pad + keyWidth, y + 1f, inner - keyWidth, valueSize.Height + 0.5f), right);
                y += Math.Max(valueSize.Height, 3.4f) + 1.6f;
                g.FillRectangle(Brushes.Black, pad, y, inner, 2 * Dot);
                y += 0.4f;
            }
        }

        // 2. A cabeça: faixa (risco branco = ponto queimado), 4 linhas de 1, 2, 3 e 5 pontos (temperatura) e um pente de traços
        // verticais de 1 e 2 pontos (nitidez fina, o mesmo que um código de barras testaria).
        y += 4f;
        y = Write(g, "TESTE DA CABEÇA DE IMPRESSÃO", 6.2f, FontStyle.Bold, pad, y, inner) + 0.8f;
        g.FillRectangle(Brushes.Black, pad, y, inner, 3.4f);
        y += 4.6f;
        const float gap = 1.5f;
        var each = (inner - 3 * gap) / 4;
        int[] dots = [1, 2, 3, 5];
        for (var i = 0; i < dots.Length; i++)
            g.FillRectangle(Brushes.Black, pad + i * (each + gap), y + 5 * Dot - dots[i] * Dot, each, dots[i] * Dot);
        y += 5 * Dot + 1.6f;
        var n = 0;
        for (var x = pad; x < pad + inner - 2 * Dot; n++)
        {
            var thick = n % 2 == 0 ? 1 : 2;
            g.FillRectangle(Brushes.Black, x, y, thick * Dot, 3.6f);
            x += (thick + 3) * Dot;
        }
        y += 3.6f + 1.2f;
        Write(g, "Faixa sem riscos brancos = cabeça inteira · linhas e traços finos aparecem = nitidez boa", 6f, FontStyle.Regular, pad, y, inner);
        y += 4f;

        // 3. O símbolo do autor no espaço que sobra embaixo, centralizado, com a assinatura.
        var signature = Measure(g, label.Signature, 6.4f, inner);
        var room = h - pad - signature - 1.6f - y - 3f;
        var markSize = Math.Max(12f, Math.Min(34f, room));
        var top = y + (room - markSize) / 2 + 3f;
        Mark(g, pad + (inner - markSize) / 2, top, markSize);
        Centered(g, label.Signature, 6.4f, FontStyle.Regular, pad, top + markSize + 1.6f, inner);
    }

    /// <summary>O símbolo do autor (<see cref="AuthorMark"/>) num quadrado de lado <paramref name="size"/> mm, em preto.</summary>
    private static void Mark(Graphics g, float x, float y, float size)
    {
        var scale = size / (float)AuthorMark.Grid;
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TranslateTransform(x, y);
        g.ScaleTransform(scale, scale);
        using (var outline = PathOf(AuthorMark.Outline))
        using (var pen = new Pen(Color.Black, (float)AuthorMark.OutlineWidth) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            g.DrawPath(pen, outline);
        foreach (var shape in new[] { AuthorMark.Speaker, AuthorMark.LowerBar })
        {
            using var path = PathOf(shape);
            g.FillPath(Brushes.Black, path);
        }
        g.Restore(state);
    }

    private static GraphicsPath PathOf(string data)
    {
        var path = new GraphicsPath();
        PointF at = default;
        foreach (var segment in AuthorMark.Parse(data))
        {
            var to = new PointF((float)segment.To.X, (float)segment.To.Y);
            switch (segment.Kind)
            {
                case AuthorMark.Kind.Move: path.StartFigure(); break;
                case AuthorMark.Kind.Line: path.AddLine(at, to); break;
                case AuthorMark.Kind.Quad:
                    // A curva quadrática vira a cúbica equivalente (o System.Drawing só tem a cúbica).
                    var q = new PointF((float)segment.Control!.Value.X, (float)segment.Control.Value.Y);
                    path.AddBezier(at, new PointF(at.X + 2f / 3 * (q.X - at.X), at.Y + 2f / 3 * (q.Y - at.Y)),
                        new PointF(to.X + 2f / 3 * (q.X - to.X), to.Y + 2f / 3 * (q.Y - to.Y)), to);
                    break;
                case AuthorMark.Kind.Close: path.CloseFigure(); break;
            }
            at = to;
        }
        return path;
    }

    /// <summary>A marca do Automaxion: o quadradinho preto com a impressora vazada e "AUTOMAXION" ao lado; devolve onde termina.</summary>
    private static float Brand(Graphics g, float x, float y, float size, float points, bool subtitle)
    {
        using (var path = Rounded(new RectangleF(x, y, size, size), size * 0.24f))
            g.FillPath(Brushes.Black, path);
        // Impressora vazada em branco: papel de cima, corpo e a folha saindo.
        using (var pen = new Pen(Color.White, Math.Max(2 * Dot, size * 0.09f)) { LineJoin = LineJoin.Round })
        {
            var u = size / 24f;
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
