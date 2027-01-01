using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace DockForWindows.Services;

internal static class KuGouLyricsReader
{
    private static readonly byte[] KrcXorKey = { 0x40, 0x47, 0x61, 0x77, 0x5E, 0x32, 0x74, 0x47, 0x51, 0x36, 0x31, 0x2D, 0xCE, 0xD2, 0x6E, 0x69 };
    private static readonly Regex KrcLineHeader = new(@"^\[(\d{1,8}),(\d{1,8})\]", RegexOptions.Compiled | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(50));
    private static readonly Regex KrcWordToken = new(@"<(\d{1,8}),(\d{1,8}),-?\d+>", RegexOptions.Compiled | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(50));
    private static readonly Regex KrcOffsetTag = new(@"^\[offset:(-?\d{1,7})\]$", RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(50));
    private static readonly string IniPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KuGou8", "KuGou.ini");

    internal static MediaLyrics? TryReadLocal(string title, string artist)
    {
        if (string.IsNullOrWhiteSpace(title)) return null;
        string? lyricDir = ReadLyricDirectory();
        if (string.IsNullOrWhiteSpace(lyricDir) || !Directory.Exists(lyricDir)) return null;
        try
        {
            string normTitle = NormalizeMatch(title);
            string normArtist = NormalizeMatch(artist);
            if (normTitle.Length == 0) return null;

            string? bestFile = null;
            DateTime bestTime = DateTime.MinValue;
            int bestScore = 0;

            foreach (string file in Directory.EnumerateFiles(lyricDir, "*.krc", SearchOption.TopDirectoryOnly))
            {
                string name = Path.GetFileNameWithoutExtension(file);
                string normName = NormalizeMatch(name);
                if (!normName.Contains(normTitle, StringComparison.Ordinal)) continue;

                int score = 1;
                if (normArtist.Length > 0 && normName.Contains(normArtist, StringComparison.Ordinal)) score = 3;
                else if (normArtist.Length > 0 && normArtist.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(part => part.Length >= 2 && normName.Contains(part, StringComparison.Ordinal))) score = 2;

                DateTime mtime;
                try { mtime = File.GetLastWriteTimeUtc(file); }
                catch { continue; }
                if (score > bestScore || (score == bestScore && mtime > bestTime))
                {
                    bestScore = score;
                    bestTime = mtime;
                    bestFile = file;
                }
            }

            if (bestFile is null) return null;
            byte[] raw = File.ReadAllBytes(bestFile);
            string? decoded = DecodeKrcBytes(raw);
            if (string.IsNullOrWhiteSpace(decoded)) return null;
            var parsed = ParseKrcText(decoded);
            return parsed.Lines.Count > 0 ? parsed : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }

    internal static async Task<MediaLyrics?> FetchOnlineAsync(HttpClient client, string title, string artist, TimeSpan duration)
    {
        if (string.IsNullOrWhiteSpace(title)) return null;
        try
        {
            string keyword = string.IsNullOrWhiteSpace(artist) ? title : $"{artist} - {title}";
            long durMs = duration.TotalMilliseconds is >= 1000 and <= 3_600_000 ? (long)Math.Round(duration.TotalMilliseconds) : 0;
            string searchUrl = "https://krcs.kugou.com/search?ver=1&man=yes&client=pc&keyword=" + Uri.EscapeDataString(keyword)
                + (durMs > 0 ? "&duration=" + durMs.ToString(CultureInfo.InvariantCulture) : "");

            using var searchReq = new HttpRequestMessage(HttpMethod.Get, searchUrl);
            searchReq.Headers.UserAgent.ParseAdd("Mozilla/5.0");
            using var searchRes = await client.SendAsync(searchReq, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
            if (!searchRes.IsSuccessStatusCode) return null;
            byte[] searchBytes = await ReadBoundedAsync(searchRes).ConfigureAwait(false);
            using var searchDoc = JsonDocument.Parse(searchBytes, new JsonDocumentOptions { MaxDepth = 12 });
            if (!searchDoc.RootElement.TryGetProperty("candidates", out var candidates) || candidates.ValueKind != JsonValueKind.Array)
                return null;

            string? bestId = null, bestKey = null;
            int bestScore = -1;
            foreach (var item in candidates.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                string? id = item.TryGetProperty("id", out var idProp) ? idProp.ToString() : null;
                string? key = item.TryGetProperty("accesskey", out var keyProp) && keyProp.ValueKind == JsonValueKind.String ? keyProp.GetString() : null;
                if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(key)) continue;
                int score = item.TryGetProperty("score", out var sProp) && sProp.TryGetInt32(out int sv) ? sv : 0;
                if (score > bestScore) { bestScore = score; bestId = id; bestKey = key; }
            }
            if (bestId is null || bestKey is null) return null;

            string dlUrl = $"https://lyrics.kugou.com/download?ver=1&client=pc&id={Uri.EscapeDataString(bestId)}&accesskey={Uri.EscapeDataString(bestKey)}&fmt=krc&charset=utf8";
            using var dlReq = new HttpRequestMessage(HttpMethod.Get, dlUrl);
            dlReq.Headers.UserAgent.ParseAdd("Mozilla/5.0");
            using var dlRes = await client.SendAsync(dlReq, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
            if (!dlRes.IsSuccessStatusCode) return null;
            byte[] dlBytes = await ReadBoundedAsync(dlRes).ConfigureAwait(false);
            using var dlDoc = JsonDocument.Parse(dlBytes, new JsonDocumentOptions { MaxDepth = 12 });
            if (!dlDoc.RootElement.TryGetProperty("content", out var contentProp) || contentProp.ValueKind != JsonValueKind.String)
                return null;
            string? b64 = contentProp.GetString();
            if (string.IsNullOrWhiteSpace(b64)) return null;

            byte[] raw = Convert.FromBase64String(b64);
            string? decoded = DecodeKrcBytes(raw);
            if (string.IsNullOrWhiteSpace(decoded)) return null;
            var parsed = ParseKrcText(decoded);
            return parsed.Lines.Count > 0 ? parsed : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or FormatException or InvalidDataException or InvalidOperationException)
        {
            return null;
        }
    }

    internal static string? DecodeKrcBytes(byte[] raw)
    {
        if (raw is null || raw.Length <= 6) return null;
        // Standard KRC binary header starts with "krc1" (0x6B 0x72 0x63 0x31).
        if (raw[0] != (byte)'k' || raw[1] != (byte)'r' || raw[2] != (byte)'c' || raw[3] != (byte)'1')
            return null;
        byte[] xored = new byte[raw.Length - 4];
        for (int i = 0; i < xored.Length; i++)
            xored[i] = (byte)(raw[i + 4] ^ KrcXorKey[i & 15]);
        using var input = new MemoryStream(xored, writable: false);
        using var zlib = new ZLibStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        byte[] buf = new byte[8192];
        int read;
        while ((read = zlib.Read(buf, 0, buf.Length)) > 0)
        {
            if (output.Length + read > 512 * 1024) return null;
            output.Write(buf, 0, read);
        }
        return Encoding.UTF8.GetString(output.GetBuffer(), 0, (int)output.Length).TrimStart('\uFEFF');
    }

    internal static MediaLyrics ParseKrcText(string text)
    {
        var lines = new List<LyricLine>();
        long offsetMs = 0;
        foreach (string rawLine in (text ?? "").Split('\n'))
        {
            if (rawLine.Length > 8192 || lines.Count >= 5000) continue;
            string row = rawLine.Trim();
            if (row.Length == 0) continue;

            var offsetMatch = KrcOffsetTag.Match(row);
            if (offsetMatch.Success && long.TryParse(offsetMatch.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsedOffset))
            {
                offsetMs = Math.Clamp(parsedOffset, -30000, 30000);
                continue;
            }

            var head = KrcLineHeader.Match(row);
            if (!head.Success) continue;
            long start = long.Parse(head.Groups[1].Value, CultureInfo.InvariantCulture) + offsetMs;
            long duration = long.Parse(head.Groups[2].Value, CultureInfo.InvariantCulture);
            if (start < 0) start = 0;
            if (start + duration > 86_400_000) continue;

            var marks = KrcWordToken.Matches(row);
            if (marks.Count is 0 or > 256) continue;
            var words = new List<LyricWord>(marks.Count);
            long previous = start, end = start + duration;
            bool valid = true;
            for (int i = 0; i < marks.Count; i++)
            {
                var m = marks[i];
                long relAt = long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                long length = long.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                int textStart = m.Index + m.Length;
                int textEnd = i + 1 < marks.Count ? marks[i + 1].Index : row.Length;
                long absAt = start + relAt;
                if (absAt > 86_400_000 || absAt + length > 86_400_000) { valid = false; break; }
                long wordStart = Math.Max(absAt, previous);
                long wordEnd = Math.Max(wordStart, absAt + length);
                string tokenText = row[textStart..textEnd];
                words.Add(new(TimeSpan.FromMilliseconds(wordStart), TimeSpan.FromMilliseconds(wordEnd), tokenText));
                previous = wordStart;
                end = Math.Max(end, wordEnd);
            }
            if (valid && words.Any(w => !string.IsNullOrWhiteSpace(w.Text)))
            {
                string lineText = string.Concat(words.Select(w => w.Text));
                lines.Add(new(TimeSpan.FromMilliseconds(start), lineText)
                {
                    End = TimeSpan.FromMilliseconds(Math.Max(end, start + 1)),
                    Words = words.ToArray()
                });
            }
        }
        var ordered = lines.OrderBy(l => l.At).ToArray();
        return new MediaLyrics(ordered, string.Join("\n", ordered.Select(l => l.Text)), false) { Source = "KuGou Music" };
    }

    private static string? ReadLyricDirectory()
    {
        try
        {
            if (File.Exists(IniPath))
            {
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                byte[] bytes = File.ReadAllBytes(IniPath);
                string content = TryDecodeIni(bytes);
                foreach (string raw in content.Split('\n'))
                {
                    string line = raw.Trim();
                    if (!line.StartsWith("LyricPath=", StringComparison.OrdinalIgnoreCase)) continue;
                    string path = line["LyricPath=".Length..].Trim().Trim('"');
                    if (path.Length > 0 && Directory.Exists(path)) return path;
                }
            }
        }
        catch { }
        string fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "KuGou", "Lyric");
        return Directory.Exists(fallback) ? fallback : null;
    }

    private static string TryDecodeIni(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        try
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.GetEncoding(936).GetString(bytes);
        }
    }

    private static string NormalizeMatch(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var sb = new StringBuilder(value.Length);
        bool space = false;
        foreach (char c in value)
        {
            if (char.IsLetterOrDigit(c))
            {
                sb.Append(char.ToLowerInvariant(c));
                space = false;
            }
            else if (!space && sb.Length > 0)
            {
                sb.Append(' ');
                space = true;
            }
        }
        return sb.ToString().Trim();
    }

    private static async Task<byte[]> ReadBoundedAsync(HttpResponseMessage response)
    {
        if (response.Content.Headers.ContentLength is > 512 * 1024)
            throw new HttpRequestException("KuGou lyrics response is too large.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        using var input = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        using var body = new MemoryStream();
        byte[] buffer = new byte[8192];
        int count;
        while ((count = await input.ReadAsync(buffer.AsMemory(), timeout.Token).ConfigureAwait(false)) > 0)
        {
            if (body.Length + count > 512 * 1024) throw new HttpRequestException("KuGou lyrics response is too large.");
            body.Write(buffer, 0, count);
        }
        return body.ToArray();
    }
}
