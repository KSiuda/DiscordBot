using System.Text;
using System.Xml;
using OazaBot.Features.Bingo;
namespace OazaBot.Infrastructure;

public sealed class BingoGraphic(IHttpClientFactory factory)
{
    private readonly SemaphoreSlim _slots = new(2, 2);
    public async Task<byte[]> BuildAsync(BingoBoard board, IReadOnlyList<BingoEntry> entries, CancellationToken ct = default)
    {
        if (!await _slots.WaitAsync(TimeSpan.FromSeconds(2), ct))
            throw new ArgumentException("Generator plansz jest zajęty. Spróbuj ponownie.");
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            using var downloads = new SemaphoreSlim(4);
            var results = await Task.WhenAll(entries.Select(async e =>
            {
                try
                {
                    await downloads.WaitAsync(timeout.Token);
                    try
                    {
                        return (e.Cell, Image: await CoverAsync(e.Cover, timeout.Token));
                    }
                    finally { downloads.Release(); }
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return (e.Cell, Image: (string?)null); }
            }));
            return Render(board, entries, results.Where(x => x.Image is not null).ToDictionary(x => x.Cell, x => x.Image!));
        }
        finally { _slots.Release(); }
    }
    private async Task<string?> CoverAsync(string? url, CancellationToken ct)
    {
        if (CatalogJson.SafeCover(url) is not { } safe)
            return null;
        try
        {
            using var response = await factory.CreateClient("book-catalog").GetAsync(safe, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > 180000)
                return null;
            var media = response.Content.Headers.ContentType?.MediaType;
            if (media is not ("image/jpeg" or "image/png"))
                return null;
            using var input = await response.Content.ReadAsStreamAsync(ct);
            using var output = new MemoryStream();
            var buffer = new byte[8192];
            int n;
            while ((n = await input.ReadAsync(buffer, ct)) > 0)
            {
                if (output.Length + n > 180000)
                    return null;
                output.Write(buffer, 0, n);
            }
            var bytes = output.ToArray();
            if (media == "image/jpeg" && (bytes.Length < 3 || bytes[0] != 255 || bytes[1] != 216 || bytes[2] != 255))
                return null;
            if (media == "image/png" && (bytes.Length < 8 || !bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })))
                return null;
            return "data:" + media + ";base64," + Convert.ToBase64String(bytes);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException) { return null; }
    }
    public static byte[] Render(BingoBoard board, IReadOnlyList<BingoEntry> entries, IReadOnlyDictionary<int, string>? covers = null)
    {
        var palette = BingoV2Rules.Palette(board.Theme);
        var n = board.Categories.Length == 9 ? 3 : 5;
        const int w = 210, h = 295, pad = 14;
        int width = n * w + 2 * pad, height = n * h + 116;
        using var buffer = new MemoryStream();
        using (var xml = XmlWriter.Create(buffer, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = false }))
        {
            void Attr(string k, object v) => xml.WriteAttributeString(k, Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture));
            void Rect(int x, int y, int rw, int rh, string color)
            {
                xml.WriteStartElement("rect");
                Attr("x", x);
                Attr("y", y);
                Attr("width", rw);
                Attr("height", rh);
                Attr("rx", 10);
                Attr("fill", color);
                xml.WriteEndElement();
            }
            void Text(int x, int y, string text, int size, string color)
            {
                xml.WriteStartElement("text");
                Attr("x", x);
                Attr("y", y);
                Attr("font-family", "Arial, sans-serif");
                Attr("font-size", size);
                Attr("fill", color);
                xml.WriteString(string.Concat(text.EnumerateRunes().Where(r => r.Value >= 32 && r.Value != 0xfffe && r.Value != 0xffff).Select(r => r.ToString())));
                xml.WriteEndElement();
            }
            void Wrapped(int x, int y, string text, int chars, int lines, int size, string color)
            {
                var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                var line = "";
                int row = 0;
                foreach (var word in words)
                {
                    var next = line.Length == 0 ? word : line + " " + word;
                    if (next.Length > chars && line.Length > 0)
                    {
                        Text(x, y + row * size * 6 / 5, BookIdentity.Clip(line, chars), size, color);
                        if (++row >= lines)
                            return;
                        line = word;
                    }
                    else
                        line = next;
                }
                if (row < lines && line.Length > 0)
                    Text(x, y + row * size * 6 / 5, BookIdentity.Clip(line, chars), size, color);
            }
            xml.WriteStartElement("svg", "http://www.w3.org/2000/svg");
            Attr("width", width);
            Attr("height", height);
            Attr("viewBox", $"0 0 {width} {height}");
            Rect(0, 0, width, height, palette.Background);
            Text(20, 35, BookIdentity.Clip(board.Name, Math.Max(25, n * 12)), 26, palette.Heading);
            Text(20, 62, $"Oaza Czytelników • {entries.Count}/{board.Categories.Length} • Linie: {SocialRules.Lines(board, entries)}", 17, palette.Muted);
            Text(20, 84, $"{board.Start:dd.MM.yyyy} – {board.End:dd.MM.yyyy}", 14, palette.Muted);
            for (int i = 0; i < board.Categories.Length; i++)
            {
                int x = pad + i % n * w, y = 96 + i / n * h;
                var entry = entries.FirstOrDefault(e => e.Cell == i);
                Rect(x, y, w - 8, h - 8, entry is null ? palette.Empty : palette.Filled);
                Wrapped(x + 10, y + 23, board.Categories[i], 22, 3, 14, palette.Heading);
                if (entry is null)
                {
                    Text(x + 10, y + 145, "Do przeczytania", 16, palette.Muted);
                    continue;
                }
                if (covers?.GetValueOrDefault(i) is { } cover)
                {
                    xml.WriteStartElement("image");
                    Attr("x", x + 37);
                    Attr("y", y + 68);
                    Attr("width", 130);
                    Attr("height", 165);
                    Attr("preserveAspectRatio", "xMidYMid meet");
                    xml.WriteAttributeString("href", cover);
                    xml.WriteEndElement();
                }
                else
                {
                    Rect(x + 48, y + 75, 106, 150, palette.Accent);
                    Text(x + 65, y + 150, "✓", 38, palette.Background);
                }
                Wrapped(x + 10, y + 249, entry.Title, 24, 2, 14, palette.Text);
                Wrapped(x + 10, y + 280, entry.Author, 27, 1, 12, palette.Muted);
            }
            xml.WriteEndElement();
        }
        return buffer.ToArray();
    }
}
