using ClosedXML.Excel;
using Rosa.Core.Text;

namespace Rosa.Core.Export;

/// <summary>
/// 0.16.0: the texts of a finished workbook (headers, sheet names, fixed values such as "Yes" or "No edit signs") in
/// the export language. Values typed by people (notes, file names, species) are left alone unless they are, word for
/// word, one of ROSA's own texts.
/// </summary>
public static class ExcelText
{
    public static void Translate(XLWorkbook wb, string? language = null)
    {
        var lang = L.Normalize(language ?? L.Export);
        if (lang == L.English)
        {
            return;
        }

        string X(string s) => L.In(lang, s);

        foreach (var ws in wb.Worksheets.ToList())
        {
            foreach (var cell in ws.CellsUsed().ToList())
            {
                if (cell.DataType == XLDataType.Text && cell.GetString() is { Length: > 0 } s && !cell.HasHyperlink)
                {
                    var t = X(s);
                    if (t != s)
                    {
                        cell.Value = t;
                    }
                }
                else if (cell.HasHyperlink && cell.DataType == XLDataType.Text)
                {
                    var link = cell.GetHyperlink();
                    var t = X(cell.GetString());
                    cell.Value = t;
                    cell.SetHyperlink(link);
                }
            }

            var name = X(ws.Name);
            if (name != ws.Name)
            {
                name = new string(name.Where(c => c is not ('\\' or '/' or '?' or '*' or '[' or ']' or ':')).ToArray());
                name = name.Length > 31 ? name[..31] : name;
                if (!wb.Worksheets.Any(w => w != ws && w.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                {
                    ws.Name = name;
                }
            }
        }
    }
}
