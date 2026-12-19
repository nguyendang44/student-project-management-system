using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace StudentProjects.Api.Services;

public sealed record WordDocumentItem(int Id, string Text, string Section, string Location, string Kind, bool Suggested, string? MainSection = null);
public sealed record WordDocumentPreview(int Characters, int Paragraphs, int Tables, int Images, int SplitBlocks,
    IReadOnlyList<WordDocumentItem> Items, IReadOnlyList<string> Warnings);

public static partial class GitProgressWordComparison
{
    public const int MaxClaimCharacters = 2000;
    public const int MaxSelectedClaims = 200;
    public const int ClaimsPerRequest = 4;
    private const int MaxDocumentCharacters = 400_000;
    private const int MaxPreviewItems = 1000;
    private const int MaxXmlBytes = 16 * 1024 * 1024;

    public static WordDocumentPreview ReadDocument(Stream input)
    {
        if (input.CanSeek && input.Length > MaxFileBytes) throw new InvalidDataException("File Word tối đa 10 MB.");
        using var zip = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true);
        if (zip.Entries.Count > 2048 || zip.Entries.Sum(e => e.Length) > 80L * 1024 * 1024)
            throw new InvalidDataException("File Word có nội dung giải nén vượt giới hạn xử lý.");
        if (zip.Entries.Count(e => e.FullName == "word/document.xml") != 1)
            throw new InvalidDataException("File .docx không có nội dung Word hợp lệ.");
        var document = LoadWordPart(zip.GetEntry("word/document.xml")!, MaxXmlBytes);
        var word = document.Root?.Name.Namespace ?? XNamespace.None;
        if (word.NamespaceName is not ("http://schemas.openxmlformats.org/wordprocessingml/2006/main" or
            "http://purl.oclc.org/ooxml/wordprocessingml/main"))
            throw new InvalidDataException("Định dạng XML của Word không được hỗ trợ.");
        var body = document.Root?.Element(word + "body") ?? throw new InvalidDataException("Không tìm thấy phần thân báo cáo Word.");
        var styles = zip.GetEntry("word/styles.xml") is { } stylePart
            ? LoadWordPart(stylePart, 1024 * 1024).Root?.Elements(word + "style")
                .Where(e => e.Attribute(word + "styleId") is not null)
                .GroupBy(e => (string)e.Attribute(word + "styleId")!).ToDictionary(g => g.Key, g => g.First()) ?? []
            : new Dictionary<string, XElement>();
        var headings = new List<(int Level, string Title, string Kind)>();
        var items = new List<WordDocumentItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var positions = body.Descendants(word + "p").Select((p, i) => (p, i)).ToDictionary(x => x.p, x => x.i + 1);
        var paragraphs = positions.Count;
        if (paragraphs > 12_000) throw new InvalidDataException("Báo cáo có quá nhiều đoạn văn.");
        var characters = 0; var tables = 0; var splitBlocks = 0; var duplicates = 0;
        var images = body.Descendants().Count(e => e.Name.LocalName is "drawing" or "pict");
        var warnings = new List<string>();
        Walk(body, 0);
        if (items.Count == 0) throw new InvalidDataException("Không tìm thấy văn bản trong file Word. Ảnh chụp hoặc bản quét chưa được đọc bằng OCR.");
        if (images > 0) warnings.Add($"Có {images} hình/đối tượng đồ họa: chỉ đọc văn bản chính, không suy ra nội dung trong ảnh, sơ đồ hoặc biểu đồ.");
        if (body.Descendants(word + "txbxContent").Any()) warnings.Add("Văn bản trong hộp chữ chưa được đưa vào đối chiếu.");
        if (body.Descendants(word + "del").Any() || body.Descendants(word + "moveFrom").Any())
            warnings.Add("Đọc phần văn bản hiện hành; bỏ nội dung đã đánh dấu xóa hoặc chuyển đi trong Track Changes.");
        if (zip.Entries.Any(e => Regex.IsMatch(e.FullName, @"^word/(?:header|footer|footnotes|endnotes|comments)", RegexOptions.IgnoreCase)))
            warnings.Add("Đầu/chân trang, chú thích, bình luận không nằm trong danh sách đối chiếu.");
        if (body.Descendants(word + "vMerge").Any() || body.Descendants(word + "gridSpan").Any())
            warnings.Add("Có ô bảng gộp: kiểm tra lại nhãn cột và nội dung đã trích trước khi đối chiếu.");
        if (splitBlocks > 0) warnings.Add($"Đã chia {splitBlocks} đoạn/dòng bảng dài để đọc; các phần vẫn thuộc cùng chức năng, không tính thành mục chấm riêng.");
        if (duplicates > 0) warnings.Add($"Đã bỏ {duplicates} đoạn trùng nội dung trong cùng mục để tránh đối chiếu lặp.");
        warnings.Add("Phân loại và tổng hợp chức năng là gợi ý AI; có thể kiểm tra lại bằng nội dung Word gốc.");
        return new(characters, paragraphs, tables, images, splitBlocks, items, warnings);

        string Section() { var text = string.Join(" › ", headings.Select(h => h.Title)); return text.Length <= 1200 ? text : "…" + text[^1199..]; }
        string CurrentKind() => headings.LastOrDefault().Kind ?? "unknown";
        void Add(string text, string location, string? forcedKind = null)
        {
            text = NormalizeWordWhitespace(text);
            if (text.Length == 0) return;
            characters += text.Length;
            if (characters > MaxDocumentCharacters) throw new InvalidDataException("Báo cáo vượt 400.000 ký tự văn bản. Hãy tách báo cáo thành các phần.");
            var section = Section();
            var kind = forcedKind ?? CurrentKind();
            if (kind != "plan" && Regex.IsMatch(NormalizeWord(text), @"^(?:du kien|se thuc hien|chua thuc hien|ke hoach|cong viec tiep theo)\b")) kind = "plan";
            if (forcedKind is null && kind == "unknown" && Regex.IsMatch(NormalizeWord(text),
                @"^(?:(?:[-•*]|\d+[.)])\s*)?(?:da |bo sung |them |xay dung |hien thuc |tao |tich hop |sua loi |cap nhat |kiem thu |phat trien )")) kind = "work";
            if (kind == "unknown") kind = "context";
            if (!seen.Add(section + "\n" + kind + "\n" + text)) { duplicates++; return; }
            var parts = SplitWordText(text).ToArray();
            if (parts.Length > 1) splitBlocks++;
            for (var i = 0; i < parts.Length; i++)
            {
                if (items.Count >= MaxPreviewItems) throw new InvalidDataException("Báo cáo vượt 1.000 mục đọc được. Hãy tách báo cáo thành các phần.");
                items.Add(new(items.Count + 1, parts[i], section, location + (parts.Length > 1 ? $" · phần {i + 1}/{parts.Length}" : ""), kind, kind == "work", headings.FirstOrDefault(h => h.Level == 1).Title));
            }
        }
        void Walk(XElement container, int depth)
        {
            if (depth > 48) throw new InvalidDataException("Cấu trúc tài liệu Word lồng quá sâu.");
            foreach (var block in container.Elements())
            {
                if (block.Name == word + "p")
                {
                    var paragraphId = positions[block];
                    var text = WordText(block, word);
                    if (text.Length == 0) continue;
                    var style = (string?)block.Element(word + "pPr")?.Element(word + "pStyle")?.Attribute(word + "val") ?? "";
                    if (style.StartsWith("TOC", StringComparison.OrdinalIgnoreCase)) { Add(text, $"Đoạn {paragraphId}", "context"); continue; }
                    var level = HeadingLevel(block, style, styles, word);
                    if (level is null && text.Length <= 180 && !LooksLikeWordAction(text) && !IsActionSentence(text) && Regex.IsMatch(NormalizeWord(text), @"^(?:\d+(?:\.\d+)*[.)]?|[ivxlcdm]+\.)\s+\p{L}") &&
                        !Regex.IsMatch(text, @"[.!?;]$")) level = 3;
                    if (level is not null && text.Length <= 180 && !IsActionSentence(text))
                    {
                        while (headings.Count > 0 && headings[^1].Level >= level.Value) headings.RemoveAt(headings.Count - 1);
                        var kind = HeadingKind(text) ?? CurrentKind();
                        headings.Add((level.Value, text, kind));
                        continue;
                    }
                    // Common headings are recognized even without Word heading styles.
                    if (text.Length <= 180 && (!text.Contains(':') || text.TrimEnd().EndsWith(':')) && HeadingKind(text) is { } inferred && !Regex.IsMatch(text, @"[.!?;]$"))
                    {
                        headings.Clear(); headings.Add((1, text.TrimEnd(':'), inferred)); continue;
                    }
                    Add(text, $"Đoạn {paragraphId}");
                }
                else if (block.Name == word + "tbl") ReadTable(block, depth + 1);
                else if (block.Name == word + "sdt")
                { if (block.Element(word + "sdtContent") is { } content) Walk(content, depth + 1); }
                else if (block.Name == word + "customXml" || block.Name == word + "ins" || block.Name == word + "moveTo") Walk(block, depth + 1);
            }
        }
        void ReadTable(XElement table, int depth)
        {
            if (depth > 48) throw new InvalidDataException("Bảng Word lồng quá sâu.");
            var tableId = ++tables;
            string[]? headers = null;
            var rows = table.Descendants(word + "tr").Where(r => r.Ancestors(word + "tbl").First() == table).ToArray();
            for (var index = 0; index < rows.Length; index++)
            {
                var row = rows[index];
                var cells = row.Descendants(word + "tc").Where(c => c.Ancestors(word + "tr").First() == row).ToArray();
                var values = cells.Select(cell => string.Join("\n", cell.Descendants(word + "p")
                    .Where(p => p.Ancestors(word + "tbl").First() == table).Select(p => WordText(p, word)).Where(t => t.Length > 0))).ToArray();
                var isHeader = row.Element(word + "trPr")?.Element(word + "tblHeader") is { } header &&
                    ((string?)header.Attribute(word + "val")) is not ("0" or "false" or "off");
                if (index == 0 && values.Count(v => IsColumnHeader(v)) >= Math.Min(2, values.Length)) isHeader = true;
                if (isHeader) { headers = values; continue; }
                var labeled = values.Select((value, col) => value.Length == 0 ? "" : headers is not null && col < headers.Length
                    ? IsIndexHeader(headers[col]) ? "" : $"{headers[col]}: {value}" : value).Where(v => v.Length > 0);
                var rowKind = headers is not null && headers.Select((h, col) => (h, col)).Any(pair => NormalizeWord(pair.h) == "trang thai" &&
                    pair.col < values.Length && Regex.IsMatch(NormalizeWord(values[pair.col]), @"^(?:du kien|ke hoach|chua bat dau|chua thuc hien)")) ? "plan" : null;
                Add(string.Join("\n", labeled), $"Bảng {tableId} · dòng {index + 1}", rowKind);
                foreach (var cell in cells)
                    foreach (var nested in cell.Descendants(word + "tbl").Where(t => t.Ancestors(word + "tbl").First() == table)) ReadTable(nested, depth + 1);
            }
        }
    }

    private static XDocument LoadWordPart(ZipArchiveEntry part, int maxBytes)
    {
        if (part.Length > maxBytes) throw new InvalidDataException("Phần văn bản XML của Word vượt giới hạn xử lý.");
        using var source = part.Open();
        using var reader = XmlReader.Create(source, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null, MaxCharactersInDocument = maxBytes, IgnoreComments = true });
        return XDocument.Load(reader);
    }
    private static bool IsActionSentence(string text) => Regex.IsMatch(NormalizeWord(text),
        @"(?:frontend|backend|he thong|sinh vien|nguoi dung).*(?:goi|gui|nhan|kiem tra|hien thi|bam|luu|xoa)|githubapi\.|map(?:get|post|delete)|\b(?:get|post|delete)\b");

    private static int? HeadingLevel(XElement paragraph, string style, Dictionary<string, XElement> styles, XNamespace word)
    {
        static int? Outline(XElement? properties, XNamespace ns) => int.TryParse((string?)properties?.Element(ns + "outlineLvl")?.Attribute(ns + "val"), out var n) && n is >= 0 and <= 8 ? n + 1 : null;
        if (Outline(paragraph.Element(word + "pPr"), word) is { } direct) return direct;
        for (var depth = 0; depth < 12 && style.Length > 0; depth++)
        {
            if (Regex.Match(style, @"(?i)^Heading\s*([1-9])$") is { Success: true } match) return int.Parse(match.Groups[1].Value);
            if (style is "Title" or "Subtitle") return 0;
            if (!styles.TryGetValue(style, out var definition)) break;
            if (Outline(definition.Element(word + "pPr"), word) is { } outline) return outline;
            style = (string?)definition.Element(word + "basedOn")?.Attribute(word + "val") ?? "";
        }
        return null;
    }
    private static string WordText(XElement element, XNamespace word)
    {
        var builder = new StringBuilder();
        foreach (var node in element.Descendants().Where(e => e.Name == word + "t" || e.Name == word + "tab" || e.Name == word + "br" || e.Name == word + "cr"))
        {
            if (node.Ancestors().Any(a => a.Name == word + "drawing" || a.Name == word + "pict" || a.Name == word + "txbxContent" ||
                a.Name == word + "del" || a.Name == word + "moveFrom")) continue;
            builder.Append(node.Name == word + "t" ? node.Value : node.Name == word + "tab" ? "\t" : "\n");
        }
        return NormalizeWordWhitespace(builder.ToString());
    }
    private static string? HeadingKind(string title)
    {
        var text = NormalizeWord(title.TrimEnd(':'));
        if (text.Length > 180) return null;
        if (Regex.IsMatch(text, @"(?:^|\b)(?:ke hoach|cong viec tiep theo|du kien|muc tieu)\b")) return "plan";
        if (Regex.IsMatch(text, @"cong viec da (?:thuc hien|lam)|ket qua thuc hien|noi dung (?:da )?thuc hien|chuc nang da (?:xay dung|thuc hien|lam)|ket qua dat duoc|noi dung trien khai")) return "work";
        if (Regex.IsMatch(text, @"^(?:[\divx.]+\s*)?(?:thong tin chung|gioi thieu|tong quan|muc luc|tai lieu tham khao|kho khan|loi cam on|phu luc)\b")) return "context";
        return null;
    }
    private static bool LooksLikeWordAction(string text) => Regex.IsMatch(NormalizeWord(text),
        @"^(?:\d+(?:\.\d+)*[.)]?\s*)?(?:da |bo sung |them |xay dung |hien thuc |tao |tich hop |sua loi |cap nhat |kiem thu |phat trien |lien ket )");
    private static bool IsIndexHeader(string text) => Regex.IsMatch(NormalizeWord(text), @"^(?:stt|tt|so thu tu|#)$");
    private static bool IsColumnHeader(string text) => Regex.IsMatch(NormalizeWord(text.Trim().TrimEnd(':')),
        @"^(?:stt|tt|cong viec|ten cong viec|ten chuc nang|chuc nang|noi dung(?: da)? thuc hien|noi dung|mo ta(?: chi tiet)?|ket qua(?: dat duoc| thuc hien)?|dau vao|dau ra|input(?: ?/ ?output)?|output|trang thai|tien do|bang chung|minh chung|ghi chu|so thu tu|nguoi thuc hien|thoi gian|han hoan thanh)$");
    private static string NormalizeWordWhitespace(string text) => Regex.Replace(Regex.Replace(text.Replace('\u00a0', ' '), @"[^\S\r\n]+", " "), @"\s*\r?\n\s*", "\n").Trim();
    private static string NormalizeWord(string text) => string.Concat(text.Normalize(NormalizationForm.FormD)
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
        .Select(c => c is 'đ' or 'Đ' ? 'd' : char.ToLowerInvariant(c)));
    private static IEnumerable<string> SplitWordText(string text)
    {
        while (text.Length > MaxClaimCharacters)
        {
            var end = text.LastIndexOfAny(['\n', '.', ';', '!', '?'], MaxClaimCharacters - 1, MaxClaimCharacters);
            if (end < MaxClaimCharacters / 2) end = text.LastIndexOf(' ', MaxClaimCharacters - 1, MaxClaimCharacters);
            if (end < MaxClaimCharacters / 2) end = MaxClaimCharacters - 1;
            if (char.IsHighSurrogate(text[end]) && end + 1 < text.Length && char.IsLowSurrogate(text[end + 1])) end--;
            yield return text[..(end + 1)].Trim();
            text = text[(end + 1)..].Trim();
        }
        if (text.Length > 0) yield return text;
    }
    public static IReadOnlyList<WordReportLine> ValidateWordClaims(IReadOnlyList<WordReportLine>? claims, int maxItems = ClaimsPerRequest)
    {
        if (claims is null || claims.Count is < 1 || claims.Count > maxItems || claims.Any(c => c is null || c.Id < 1 || string.IsNullOrWhiteSpace(c.Text) || c.Text.Length > MaxClaimCharacters ||
                (c.Section?.Length ?? 0) > 1200 || (c.Location?.Length ?? 0) > 200 || (c.Context?.Length ?? 0) > MaxClaimCharacters) || claims.Select(c => c.Id).Distinct().Count() != claims.Count)
            throw new InvalidDataException($"Chọn từ 1 đến {maxItems} mục không trùng ID, mỗi mục tối đa {MaxClaimCharacters} ký tự.");
        return claims.Select(c => c with { Text = c.Text.Trim() }).ToArray();
    }
}
