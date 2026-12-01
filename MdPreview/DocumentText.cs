using System.Text;

namespace MdPreview;

sealed class DocumentText
{
    static readonly Encoding Utf8 = new UTF8Encoding(false, true);
    static readonly Encoding[] BomEncodings =
    [
        new UTF8Encoding(true, true),
        new UTF32Encoding(false, true, true),
        new UTF32Encoding(true, true, true),
        new UnicodeEncoding(false, true, true),
        new UnicodeEncoding(true, true, true)
    ];

    readonly string path;
    readonly Encoding encoding;
    byte[] savedBytes;
    List<string> lineEndings;

    public string Text { get; private set; }

    DocumentText(string path, Encoding encoding, byte[] bytes, string text, List<string> lineEndings)
    {
        this.path = path;
        this.encoding = encoding;
        savedBytes = bytes;
        Text = text;
        this.lineEndings = lineEndings;
    }

    public static async Task<DocumentText> ReadAsync(string path)
    {
        byte[] bytes = await File.ReadAllBytesAsync(path).ConfigureAwait(false);
        var encoding = BomEncodings.FirstOrDefault(candidate => bytes.AsSpan().StartsWith(candidate.Preamble)) ?? Utf8;
        string text;
        try
        {
            text = encoding.GetString(bytes.AsSpan(encoding.Preamble.Length));
        }
        catch (DecoderFallbackException ex)
        {
            throw new InvalidDataException("無法辨識檔案編碼。請先使用其他編輯器將它另存為 UTF-8。", ex);
        }
        if (text.Contains('\0'))
            throw new InvalidDataException("檔案包含無法編輯的文字。請確認它是 UTF-8 或有 BOM 的 Unicode 文字檔。");

        var normalized = new StringBuilder(text.Length);
        var endings = new List<string>();
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
            {
                endings.Add("\r\n");
                normalized.Append('\n');
                i++;
            }
            else if (ch is '\r' or '\n')
            {
                endings.Add(ch == '\r' ? "\r" : "\n");
                normalized.Append('\n');
            }
            else
            {
                normalized.Append(ch);
            }
        }
        return new DocumentText(path, encoding, bytes, normalized.ToString(), endings);
    }

    public void Save(string text)
    {
        if (text == Text) return;
        var endings = GetLineEndings(text);
        var original = new StringBuilder(text.Length);
        int line = 0;
        foreach (char ch in text)
        {
            if (ch == '\n')
            {
                // 相鄰的 CR 與 LF 各是一個換行時，避免寫成同一個 CRLF。
                if (original.Length > 0 && original[^1] == '\r' && endings[line] == "\n")
                    endings[line] = "\r\n";
                original.Append(endings[line++]);
            }
            else original.Append(ch);
        }

        byte[] bytes = [.. encoding.GetPreamble(), .. encoding.GetBytes(original.ToString())];
        string temp = Path.Combine(Path.GetDirectoryName(path)!, $".mdpreview-{Guid.NewGuid():N}.tmp");
        var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (stream)
            {
                stream.Write(bytes);
                stream.Flush(true);
            }
            if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(savedBytes))
                throw new IOException("檔案已由其他程式變更，請先保留目前的編輯內容，再重新開啟檔案。");
            File.Replace(temp, path, null);
        }
        finally
        {
            File.Delete(temp);
        }
        savedBytes = bytes;
        Text = text;
        lineEndings = endings;
    }

    List<string> GetLineEndings(string text)
    {
        int prefix = 0;
        while (prefix < Math.Min(Text.Length, text.Length) && Text[prefix] == text[prefix]) prefix++;
        int suffix = 0;
        while (suffix < Math.Min(Text.Length, text.Length) - prefix && Text[^(suffix + 1)] == text[^(suffix + 1)]) suffix++;

        int prefixLines = text.AsSpan(0, prefix).Count('\n');
        int suffixLines = text.AsSpan(text.Length - suffix).Count('\n');
        int changedLines = text.AsSpan(prefix, text.Length - prefix - suffix).Count('\n');
        int oldChangedLines = lineEndings.Count - prefixLines - suffixLines;
        string defaultEnding = lineEndings.Count > 0 ? lineEndings[Math.Max(0, prefixLines - 1)] : "\n";
        var endings = new List<string>(prefixLines + changedLines + suffixLines);
        endings.AddRange(lineEndings.Take(prefixLines));
        // 共用的前後段沿用原換行。改動區段沿用同位置的樣式，再為新增的行使用鄰近樣式。
        int retainedLines = Math.Min(changedLines, oldChangedLines);
        endings.AddRange(lineEndings.Skip(prefixLines).Take(retainedLines));
        endings.AddRange(Enumerable.Repeat(defaultEnding, changedLines - retainedLines));
        endings.AddRange(lineEndings.Skip(lineEndings.Count - suffixLines));
        return endings;
    }
}
