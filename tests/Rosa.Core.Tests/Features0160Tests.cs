using System.Text.RegularExpressions;
using ClosedXML.Excel;
using Rosa.Core.Export;
using Rosa.Core.Text;

namespace Rosa.Core.Tests;

/// <summary>0.16.0: the Spanish table and how finished texts are matched (no global language is switched here).</summary>
public class Features0160Tests
{
    private static string Es(string english) => L.In(L.Spanish, english);

    [Fact]
    public void The_spanish_table_loads_and_every_entry_keeps_its_places()
    {
        var table = L.Entries(L.Spanish);
        Assert.True(table.Count > 2000, $"only {table.Count} entries");
        var places = new Regex(@"\{\d+\}");
        var wrong = table.Where(kv => !places.Matches(kv.Key).Select(m => m.Value).OrderBy(x => x)
            .SequenceEqual(places.Matches(kv.Value).Select(m => m.Value).OrderBy(x => x))).Select(kv => kv.Key).ToList();
        Assert.True(wrong.Count == 0, "Places differ: " + string.Join(" | ", wrong));
    }

    [Fact]
    public void Fixed_texts_and_texts_with_places_are_translated()
    {
        Assert.Equal("Agregar fotos", Es("Add photos"));
        Assert.Equal("Jornadas de campo", Es("Field days"));
        Assert.Equal("Agregar 3 plantas al estudio", Es("Add 3 plants to the study"));
        Assert.Equal("Agregar 1 planta al estudio", Es("Add 1 plant to the study"));
        Assert.Equal("Se agregaron 12 registros a \"Ballincollig 2026\".", Es("Added 12 records to \"Ballincollig 2026\"."));
        Assert.Equal("Planta 4: Rosa canina (Pl@ntNet 87 %).", Es("Plant 4: Rosa canina (Pl@ntNet 87 %)."));
        // a place that is a text of its own is translated too
        Assert.Equal("Planta 2: cf. Rosa canina (Escrita a mano, dudosa).", Es("Plant 2: cf. Rosa canina (Typed, not sure)."));
        // leading and trailing spaces stay
        Assert.Equal("  Agregar fotos ", Es("  Add photos "));
        // names, numbers and unknown texts stay as they are
        Assert.Equal("Impatiens glandulifera", Es("Impatiens glandulifera"));
        Assert.Equal("51.8853, -8.5874", Es("51.8853, -8.5874"));
        Assert.Equal("IMG_20261121_101500.jpg", Es("IMG_20261121_101500.jpg"));
    }

    [Fact]
    public void Texts_put_together_from_sentences_and_lines_are_translated_piece_by_piece()
    {
        Assert.Equal("Registros de 3 especies. Posiciones redondeadas a 1 km.",
            Es("Records of 3 species. Positions rounded to 1 km."));
        Assert.Equal("Esta foto llegó sin ubicación.\nSube el archivo original de la foto y vuelve a comprobar.",
            Es("This photo arrived without a location.\nUpload the original photo file instead, then check again."));
        // a sentence ROSA does not know stays English, the others are translated
        Assert.Equal("Registros de 3 especies. Something else.", Es("Records of 3 species. Something else."));
    }

    [Fact]
    public void English_needs_no_table_and_names_are_read_in_any_spelling()
    {
        Assert.Equal("Add photos", L.In(L.English, "Add photos"));
        Assert.Equal(L.Spanish, L.Normalize("spanish"));
        Assert.Equal(L.Spanish, L.Normalize("es-419"));
        Assert.Equal(L.Spanish, L.Normalize("Español"));
        Assert.Equal(L.English, L.Normalize("english"));
        Assert.Equal(L.English, L.Normalize(null));
        Assert.Equal(L.English, L.Normalize("fr"));
        // the interface of the tests is English: nothing changes
        Assert.True(L.IsEnglishUi);
        Assert.Equal("Add photos", L.T("Add photos"));
        Assert.Equal("Carpeta", L.Key("Carpeta"));
    }

    [Fact]
    public void Excel_workbooks_are_written_in_the_export_language()
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Records");
        ws.Cell(1, 1).Value = "Species or group";
        ws.Cell(1, 2).Value = "Recorder";
        ws.Cell(1, 3).Value = "How the name was found";
        ws.Cell(2, 1).Value = "Impatiens glandulifera";
        ws.Cell(2, 2).Value = "Maria";
        ws.Cell(2, 3).Value = "Pl@ntNet 87 %, checked";
        ws.Cell(2, 4).Value = 51.88;
        ws.Cell(3, 1).Value = "Yes";

        ExcelText.Translate(wb, L.English);
        Assert.Equal("Species or group", ws.Cell(1, 1).GetString());

        ExcelText.Translate(wb, L.Spanish);
        Assert.Equal("Registros", ws.Name);
        Assert.Equal("Especie o grupo", ws.Cell(1, 1).GetString());
        Assert.Equal("Observador", ws.Cell(1, 2).GetString());
        Assert.Equal("Cómo se encontró el nombre", ws.Cell(1, 3).GetString());
        Assert.Equal("Impatiens glandulifera", ws.Cell(2, 1).GetString());
        Assert.Equal("Maria", ws.Cell(2, 2).GetString());
        Assert.Equal("Pl@ntNet 87 %, revisada", ws.Cell(2, 3).GetString());
        Assert.Equal(51.88, ws.Cell(2, 4).GetDouble());
        Assert.Equal("Sí", ws.Cell(3, 1).GetString());
    }

    [Fact]
    public void Field_day_texts_of_the_core_are_in_the_table()
    {
        Assert.Equal("Tu forma de subirlas conserva la ubicación. Todo listo.", Es("Your upload keeps the location. Good to go."));
        Assert.Equal("todas con ubicación", Es("all with location"));
        Assert.Equal("Google Drive para computadoras, unidad G:", Es("Google Drive for desktop, drive G:"));
        Assert.Equal("desde el 21 nov 2026", Es("since 21 nov 2026"));
    }
}
