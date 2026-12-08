using System.IO.Compression;
using System.Security;
using System.Text;

namespace ScoutPages.Api.Services;

/// <summary>
/// A one-sheet Excel workbook (.xlsx) of text cells: a bold header row that stays in view, a filter on every column,
/// and columns sized to their contents. Enough for roster downloads, with no spreadsheet library.
/// </summary>
public static class SimpleXlsx
{
    public static byte[] Write(string sheetName, IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string?>> rows)
    {
        var data = rows.ToList();
        var cols = Math.Max(headers.Count, data.Count == 0 ? 0 : data.Max(r => r.Count));
        var widths = Enumerable.Range(0, cols).Select(c =>
            Math.Clamp(new[] { headers.ElementAtOrDefault(c) }.Concat(data.Select(r => r.ElementAtOrDefault(c)))
                .Max(v => (v ?? "").Split('\n').Max(l => l.Length)) + 2, 8, 60)).ToList();

        var sheet = new StringBuilder();
        sheet.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">""");
        sheet.Append("""<sheetViews><sheetView workbookViewId="0"><pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews>""");
        sheet.Append("<cols>");
        for (var c = 0; c < cols; c++) sheet.Append($"""<col min="{c + 1}" max="{c + 1}" width="{widths[c]}" customWidth="1"/>""");
        sheet.Append("</cols><sheetData>");
        void Row(int index, IReadOnlyList<string?> values, bool header)
        {
            sheet.Append($"""<row r="{index}">""");
            for (var c = 0; c < values.Count; c++)
            {
                if (string.IsNullOrEmpty(values[c])) continue;
                sheet.Append($"""<c r="{Column(c)}{index}" t="inlineStr"{(header ? " s=\"1\"" : "")}><is><t xml:space="preserve">{Escape(values[c]!)}</t></is></c>""");
            }
            sheet.Append("</row>");
        }
        Row(1, headers.Cast<string?>().ToList(), true);
        for (var i = 0; i < data.Count; i++) Row(i + 2, data[i], false);
        sheet.Append("</sheetData>");
        if (cols > 0) sheet.Append($"""<autoFilter ref="A1:{Column(cols - 1)}{data.Count + 1}"/>""");
        sheet.Append("</worksheet>");

        var name = Escape(SheetName(sheetName));
        var parts = new Dictionary<string, string>
        {
            ["[Content_Types].xml"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/><Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/></Types>""",
            ["_rels/.rels"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>""",
            ["xl/workbook.xml"] = $"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="{name}" sheetId="1" r:id="rId1"/></sheets><definedNames><definedName name="_xlnm._FilterDatabase" localSheetId="0" hidden="1">'{name.Replace("'", "''")}'!$A$1:${Column(Math.Max(cols, 1) - 1)}${data.Count + 1}</definedName></definedNames></workbook>""",
            ["xl/_rels/workbook.xml.rels"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/><Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/></Relationships>""",
            ["xl/styles.xml"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><name val="Calibri"/></font></fonts><fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills><borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs><cellXfs count="2"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"><alignment vertical="top" wrapText="1"/></xf><xf numFmtId="0" fontId="1" fillId="0" borderId="0" xfId="0" applyFont="1"/></cellXfs><cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles></styleSheet>""",
            ["xl/worksheets/sheet1.xml"] = sheet.ToString(),
        };
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
            foreach (var (path, xml) in parts)
            {
                using var w = new StreamWriter(zip.CreateEntry(path, CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
                w.Write(xml);
            }
        return ms.ToArray();
    }

    /// <summary>A, B, … Z, AA, AB, … for a zero-based column.</summary>
    private static string Column(int index)
    {
        var s = "";
        for (index++; index > 0; index = (index - 1) / 26) s = (char)('A' + (index - 1) % 26) + s;
        return s;
    }

    /// <summary>XML-escaped, without characters XML can't hold.</summary>
    private static string Escape(string v) =>
        SecurityElement.Escape(new string(v.Where(ch => ch is '\t' or '\n' or '\r' || ch >= ' ').ToArray()));

    /// <summary>Excel sheet names: at most 31 characters, none of : \ / ? * [ ].</summary>
    private static string SheetName(string name)
    {
        var clean = new string(name.Where(ch => !":\\/?*[]".Contains(ch)).ToArray()).Trim();
        if (clean.Length == 0) clean = "Sheet1";
        return clean.Length > 31 ? clean[..31] : clean;
    }
}
