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

    public static (int X, int Y) GetDotPosition(string progress)
    {
        using var bitmap = new Bitmap(1, 1);
        using var graphics = Graphics.FromImage(bitmap);
        using var font = new Font(
            "Consolas",
            16,
            FontStyle.Regular,
            GraphicsUnit.Pixel);
        var width = graphics.MeasureString(progress, font).Width;
        var progressLeft = 240 - width - 12;
        return ((int)Math.Max(8, progressLeft - 16), 16);
    }

    public static byte[] Render(MaimemoCard card, bool familiarBadge = false)
    {
        const int width = 240;
        const int height = 240;
        using var primaryBitmap = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var accentBitmap = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var primaryGraphics = Graphics.FromImage(primaryBitmap);
        using var accentGraphics = Graphics.FromImage(accentBitmap);
        primaryGraphics.Clear(Color.Black);
        accentGraphics.Clear(Color.Black);
        primaryGraphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        primaryGraphics.SmoothingMode = SmoothingMode.AntiAlias;
        accentGraphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        accentGraphics.SmoothingMode = SmoothingMode.AntiAlias;

        using var brandFont = new Font("Microsoft YaHei UI", 16, FontStyle.Regular, GraphicsUnit.Pixel);
        using var progressFont = new Font("Consolas", 16, FontStyle.Regular, GraphicsUnit.Pixel);
        using var bodyFont = new Font("Microsoft YaHei UI", 22, FontStyle.Regular, GraphicsUnit.Pixel);
        using var smallFont = new Font("Microsoft YaHei UI", 15, FontStyle.Regular, GraphicsUnit.Pixel);

        var phoneticText = string.Join(
            " ",
            card.Phonetic.Split(
                ['\r', '\n', '\t'],
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        Font? selectedPhoneticFont = null;
        for (var size = 20; size >= 13; size--)
        {
            var candidate = new Font(
                "Consolas",
                size,
                FontStyle.Regular,
                GraphicsUnit.Pixel);
            if (primaryGraphics.MeasureString(phoneticText, candidate).Width <= width - 24)
            {
                selectedPhoneticFont = candidate;
                break;
            }

            candidate.Dispose();
        }

        using var phoneticFont = selectedPhoneticFont ??
            new Font("Consolas", 13, FontStyle.Regular, GraphicsUnit.Pixel);

        Font? selectedWordFont = null;
        var wordLines = new List<string>();
        for (var size = card.Word.Length > 12 ? 34 : 40; size >= 16; size -= 2)
        {
            var candidate = new Font(
                "Microsoft YaHei UI",
                size,
                FontStyle.Bold,
                GraphicsUnit.Pixel);
            var lines = WrapText(primaryGraphics, card.Word, candidate, width - 24).ToList();
            var blockHeight = lines.Count * (candidate.GetHeight() + 2);
            if ((lines.Count <= 2 && blockHeight <= 84) ||
                (lines.Count <= 3 && blockHeight <= 84) ||
                size <= 16)
            {
                selectedWordFont = candidate;
                wordLines = lines;
                break;
            }

            candidate.Dispose();
        }

        using var wordFont = selectedWordFont ??
            new Font("Microsoft YaHei UI", 16, FontStyle.Bold, GraphicsUnit.Pixel);

        using var white = new SolidBrush(Color.White);
        using var dim = new SolidBrush(Color.FromArgb(225, 225, 225));

        // Accent layer: brand, progress and thin dividers.
        accentGraphics.DrawString("maimemo", brandFont, white, 12, 6);
        var progressSize = accentGraphics.MeasureString(card.Progress, progressFont);
        accentGraphics.DrawString(card.Progress, progressFont, white, width - progressSize.Width - 12, 5);
        accentGraphics.DrawLine(Pens.White, 12, 38, width - 12, 38);

        // Primary layer: wrap long words instead of clipping them off-screen.
        var wordTop = 42f;
        var wordLineHeight = wordFont.GetHeight() + 2;
        for (var i = 0; i < wordLines.Count; i++)
        {
            DrawCentered(
                primaryGraphics,
                wordLines[i],
                wordFont,
                white,
                wordTop + i * wordLineHeight);
        }

        var wordBlockHeight = wordLines.Count * wordLineHeight;
        var phoneticY = wordTop + wordBlockHeight + 2;
        var dividerY = phoneticY + 30;
        DrawCentered(primaryGraphics, phoneticText, phoneticFont, dim, phoneticY);
        accentGraphics.DrawLine(Pens.White, 24, dividerY, width - 24, dividerY);

        var contentY = Math.Min(dividerY + 10, 168f);
        if (card.Phase == "answer" && !string.IsNullOrWhiteSpace(card.Definition))
        {
            var definition = string.Join(" ", card.Definition
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.Trim()));
            // Keep at least two definition lines visible even for a very long
            // wrapped word; the word block above is capped for this reason.
            var maxLines = contentY <= 150 ? 3 : 2;
            var lines = WrapText(primaryGraphics, definition, bodyFont, width - 24)
                .Take(maxLines)
                .ToArray();
            var y = contentY;
            foreach (var line in lines)
            {
                primaryGraphics.DrawString(line, bodyFont, white, 12, y);
                y += 32;
            }
        }
        else
        {
            DrawCentered(primaryGraphics, "请回忆单词发音和释义", bodyFont, white, contentY);
            if (contentY + 42 < 232)
            {
                DrawCentered(primaryGraphics, "短按 BOOT 查看释义", smallFont, dim, contentY + 42);
            }
        }

        if (familiarBadge)
        {
            var badge = GetFamiliarBadgeRect(card.Progress);
            using var badgeFont = new Font(
                "Microsoft YaHei UI",
                12,
                FontStyle.Regular,
                GraphicsUnit.Pixel);
            primaryGraphics.DrawRectangle(Pens.White, badge);
            var text = "熟知";
            var textSize = primaryGraphics.MeasureString(text, badgeFont);
            primaryGraphics.DrawString(
                text,
                badgeFont,
                white,
                badge.X + (badge.Width - textSize.Width) / 2,
                badge.Y + (badge.Height - textSize.Height) / 2);
        }

        var result = new byte[width * height / 4];
        var primary = ToMonoBitmap(primaryBitmap);
        var accent = ToMonoBitmap(accentBitmap);
        Buffer.BlockCopy(primary, 0, result, 0, primary.Length);
        Buffer.BlockCopy(accent, 0, result, primary.Length, accent.Length);
        return result;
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

    private static Rectangle GetFamiliarBadgeRect(string progress)
    {
        using var bitmap = new Bitmap(1, 1);
        using var graphics = Graphics.FromImage(bitmap);
        using var font = new Font("Consolas", 16, FontStyle.Regular, GraphicsUnit.Pixel);
        var width = graphics.MeasureString(progress, font).Width;
        var progressLeft = 240 - width - 12;
        const int badgeWidth = 44;
        const int badgeHeight = 22;
        return new Rectangle(
            (int)Math.Max(6, progressLeft - badgeWidth - 10),
            3,
            badgeWidth,
            badgeHeight);
    }

    private static IEnumerable<string> WrapText(
        Graphics graphics,
        string text,
        Font font,
        float maxWidth)
    {
        var current = string.Empty;
        foreach (var ch in text)
        {
            var candidate = current + ch;
            if (graphics.MeasureString(candidate, font).Width > maxWidth && current.Length > 0)
            {
                yield return current;
                current = ch.ToString();
            }
            else
            {
                current = candidate;
            }
        }

        if (current.Length > 0)
        {
            yield return current;
        }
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
