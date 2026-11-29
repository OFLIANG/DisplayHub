using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Text.Json;

namespace CodexBridge.Modules.Maimemo;

public sealed record MaimemoCard(
    string Word,
    string Phonetic,
    string Progress,
    string Phase,
    string Definition,
    string Example);

public static class MaimemoCardRenderer
{
    public static MaimemoCard Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var body = root.TryGetProperty("body", out var bodyNode)
            ? bodyNode.GetString() ?? string.Empty
            : string.Empty;
        var lines = body
            .Replace("\r", string.Empty)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .Where(line => line.Length > 0)
            .ToArray();

        var progress = lines.FirstOrDefault(line =>
            line.Length <= 9 &&
            line.Contains('/') &&
            line.All(ch => char.IsDigit(ch) || ch == '/')) ?? "--/--";

        var definitionLines = new List<string>();
        var collecting = false;
        foreach (var line in lines)
        {
            if (line.StartsWith("[", StringComparison.Ordinal) &&
                line.Contains(']') &&
                !line.StartsWith("[ˈ", StringComparison.Ordinal) &&
                !line.StartsWith("[θ", StringComparison.Ordinal) &&
                !line.StartsWith("[ə", StringComparison.Ordinal) &&
                !line.StartsWith("[ɪ", StringComparison.Ordinal) &&
                !line.StartsWith("[æ", StringComparison.Ordinal) &&
                !line.StartsWith("[k", StringComparison.Ordinal) &&
                !line.StartsWith("[kɒ", StringComparison.Ordinal))
            {
                collecting = true;
            }

            if (line is "例句" or "助记" or "词典" or "记忆历史" or "扩展")
            {
                if (collecting)
                {
                    break;
                }
            }

            if (collecting)
            {
                definitionLines.Add(line);
                if (definitionLines.Count >= 5)
                {
                    break;
                }
            }
        }

        var exampleLines = new List<string>();
        var exampleIndex = Array.IndexOf(lines, "例句");
        if (exampleIndex >= 0)
        {
            for (var i = exampleIndex + 1; i < lines.Length && exampleLines.Count < 2; i++)
            {
                if (lines[i] is "助记" or "词典" or "记忆历史" or "扩展")
                {
                    break;
                }

                exampleLines.Add(lines[i]);
            }
        }

        return new MaimemoCard(
            root.TryGetProperty("word", out var word) ? word.GetString() ?? string.Empty : string.Empty,
            root.TryGetProperty("phonetic", out var phonetic) ? phonetic.GetString() ?? string.Empty : string.Empty,
            progress,
            root.TryGetProperty("phase", out var phase) ? phase.GetString() ?? "prompt" : "prompt",
            string.Join("\n", definitionLines),
            string.Join(" ", exampleLines));
    }

    public static byte[] Render(MaimemoCard card)
    {
        const int width = 240;
        const int height = 240;
        using var bitmap = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.Clear(Color.Black);
            graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;

            using var progressFont = new Font("Consolas", 12, FontStyle.Regular, GraphicsUnit.Pixel);
            using var wordFont = new Font("Microsoft YaHei UI", card.Word.Length > 12 ? 26 : 34, FontStyle.Bold, GraphicsUnit.Pixel);
            using var phoneticFont = new Font("Consolas", 16, FontStyle.Regular, GraphicsUnit.Pixel);
            using var bodyFont = new Font("Microsoft YaHei UI", 15, FontStyle.Regular, GraphicsUnit.Pixel);
            using var smallFont = new Font("Microsoft YaHei UI", 13, FontStyle.Regular, GraphicsUnit.Pixel);
            using var tinyFont = new Font("Segoe UI", 10, FontStyle.Regular, GraphicsUnit.Pixel);

            using var white = new SolidBrush(Color.White);
            using var dim = new SolidBrush(Color.FromArgb(210, 210, 210));

            graphics.DrawString("MAIMEMO", smallFont, dim, 12, 6);
            var progressSize = graphics.MeasureString(card.Progress, progressFont);
            graphics.DrawString(card.Progress, progressFont, white, width - progressSize.Width - 12, 5);
            graphics.DrawLine(Pens.DimGray, 12, 30, width - 12, 30);

            DrawCentered(graphics, card.Word, wordFont, white, 40);
            DrawCentered(graphics, card.Phonetic, phoneticFont, dim, 88);
            graphics.DrawLine(Pens.DimGray, 28, 116, width - 28, 116);

            if (card.Phase == "answer" && !string.IsNullOrWhiteSpace(card.Definition))
            {
                var y = 126f;
                foreach (var line in card.Definition.Split('\n').Take(4))
                {
                    DrawWrapped(graphics, line, bodyFont, white, 12, y, width - 24);
                    y += 24;
                }
            }
            else
            {
                DrawCentered(graphics, "请回忆单词发音和释义", bodyFont, white, 138);
                DrawCentered(graphics, "BOOT 显示答案", smallFont, dim, 174);
            }

            graphics.DrawString("BOOT", tinyFont, dim, 12, 222);
        }

        return ToMonoBitmap(bitmap);
    }

    private static void DrawCentered(Graphics graphics, string text, Font font, Brush brush, float y)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        var size = graphics.MeasureString(text, font);
        graphics.DrawString(text, font, brush, (240 - size.Width) / 2, y);
    }

    private static void DrawWrapped(
        Graphics graphics,
        string text,
        Font font,
        Brush brush,
        float x,
        float y,
        float maxWidth)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        var current = string.Empty;
        foreach (var ch in text)
        {
            var candidate = current + ch;
            if (graphics.MeasureString(candidate, font).Width > maxWidth && current.Length > 0)
            {
                graphics.DrawString(current, font, brush, x, y);
                y += font.GetHeight() + 1;
                current = ch.ToString();
            }
            else
            {
                current = candidate;
            }
        }

        if (current.Length > 0)
        {
            graphics.DrawString(current, font, brush, x, y);
        }
    }

    private static byte[] ToMonoBitmap(Bitmap bitmap)
    {
        const int width = 240;
        const int height = 240;
        var result = new byte[width * height / 8];

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var color = bitmap.GetPixel(x, y);
                var luminance = (color.R * 299 + color.G * 587 + color.B * 114) / 1000;
                if (luminance >= 80)
                {
                    result[y * (width / 8) + x / 8] |= (byte)(0x80 >> (x % 8));
                }
            }
        }

        return result;
    }
}
