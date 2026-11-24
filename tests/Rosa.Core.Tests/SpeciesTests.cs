using Rosa.Core.Species;

namespace Rosa.Core.Tests;

/// <summary>Builds the species file once for all tests in this class (about 20 seconds).</summary>
public sealed class SpeciesFixture
{
    public SpeciesIndex Index { get; }

    public SpeciesFixture()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rosa-species-test");
        Index = new SpeciesIndex(dir);
        Index.EnsureReadyAsync().GetAwaiter().GetResult();
    }
}

public class SpeciesTests : IClassFixture<SpeciesFixture>
{
    private readonly SpeciesIndex _ix;

    public SpeciesTests(SpeciesFixture f) => _ix = f.Index;

    [Theory]
    [InlineData("Impatiens glandulifera", "impatiens glandulifera")]
    [InlineData("  Impatiens   glandulifera Royle ", "impatiens glandulifera")]
    [InlineData("Pueraria montana var. lobata", "pueraria montana lobata")]
    [InlineData("Reynoutria × bohemica", "reynoutria bohemica")]
    [InlineData("Fallopia japonica (Houtt.) Ronse Decr.", "fallopia japonica")]
    [InlineData("Impatiens Glandulifera", "impatiens glandulifera")]
    public void Key_ignores_authors_rank_words_and_hybrid_signs(string input, string key) =>
        Assert.Equal(key, SpeciesIndex.Key(input));

    [Fact]
    public void Accepted_name_with_family()
    {
        var c = _ix.Check("Impatiens glandulifera");
        Assert.Equal(NameMatch.Accepted, c.Match);
        Assert.Equal("Balsaminaceae", c.Accepted!.Family);
        Assert.Equal("Accepted name · Balsaminaceae", c.Summary);
    }

    [Fact]
    public void Synonym_points_to_the_accepted_name()
    {
        var c = _ix.Check("Fallopia japonica");
        Assert.Equal(NameMatch.Synonym, c.Match);
        Assert.Equal("Reynoutria japonica", c.Accepted!.Display);
        Assert.Equal("Synonym of Reynoutria japonica", c.Summary);
    }

    [Fact]
    public void Variety_is_shown_with_its_rank_word()
    {
        var c = _ix.Check("Pueraria montana var. lobata");
        Assert.Equal(NameMatch.Accepted, c.Match);
        Assert.Equal("Pueraria montana var. lobata", c.Accepted!.Display);
    }

    [Fact]
    public void Typo_gets_close_names()
    {
        var c = _ix.Check("Impatiens glandulfera");
        Assert.Equal(NameMatch.NotFound, c.Match);
        Assert.Equal("Impatiens glandulifera", c.Suggestions[0]);
        Assert.StartsWith("Not in the plant list. Did you mean Impatiens glandulifera?", c.Summary);
    }

    [Fact]
    public void Autocomplete_puts_accepted_names_first()
    {
        var s = _ix.Suggest("Heracleum mant");
        Assert.Equal("Heracleum mantegazzianum", s[0]);
        Assert.Empty(_ix.Suggest("He"));
    }

    [Fact]
    public void Invasive_in_Ireland_and_on_the_EU_list()
    {
        var s = _ix.StatusFor("Impatiens glandulifera", "IE");
        Assert.Contains(s, x => x.IsEuList && x.Year == "2017");
        Assert.Contains(s, x => x.ListCode == "G" && x.Region == "IE" && x.Invasive);
        Assert.Equal("EU invasive species of Union concern (listed 2017)", s[0].Text(c => c ?? ""));
    }

    [Fact]
    public void Synonym_finds_the_lists_of_the_accepted_name()
    {
        // the EU list says Reynoutria japonica; GRIIS Ireland may use either name
        var s = _ix.StatusFor("Fallopia japonica", "IE");
        Assert.Contains(s, x => x.IsEuList);
    }

    [Fact]
    public void Native_species_is_not_listed_where_it_is_native_and_the_EU_list_stays_out_of_Britain()
    {
        Assert.Empty(_ix.StatusFor("Rhododendron ponticum", "ES"));
        Assert.Contains(_ix.StatusFor("Rhododendron ponticum", "IE"), x => x.Invasive);
        Assert.DoesNotContain(_ix.StatusFor("Impatiens glandulifera", "GB"), x => x.IsEuList);
    }

    [Fact]
    public void No_country_no_status() => Assert.Empty(_ix.StatusFor("Impatiens glandulifera", null));

    // ----- 0.11.0: island areas, the island of Ireland, the Irish 2013 lists, the user's own lists -----

    [Fact]
    public void Canary_Islands_have_their_own_list()
    {
        Assert.Contains("IC", SpeciesIndex.RegionsOf(28.3, -16.5)); // Tenerife
        var s = _ix.StatusAt("Carpobrotus edulis", 28.3, -16.5);
        var ic = Assert.Single(s, x => x.Region == "IC");
        Assert.True(ic.Invasive);
        Assert.Contains("the Canary Islands", ic.Text(c => c ?? ""));
        Assert.DoesNotContain("IC", SpeciesIndex.RegionsOf(40.4, -3.7)); // Madrid
    }

    [Fact]
    public void Irish_2013_lists_cover_the_whole_island()
    {
        var dublin = _ix.StatusFor("Rhododendron ponticum", "IE");
        var high = Assert.Single(dublin, x => x.ListCode == "N");
        Assert.Equal("High impact", high.Category);
        Assert.Contains("High impact in the island of Ireland", high.Text(c => c ?? ""));

        Assert.Contains("IE-ISLAND", SpeciesIndex.RegionsOf(54.597, -5.93)); // Belfast
        Assert.Contains(_ix.StatusAt("Rhododendron ponticum", 54.597, -5.93), x => x.ListCode == "N");
        Assert.DoesNotContain("IE-ISLAND", SpeciesIndex.RegionsOf(51.507, -0.128)); // London
    }

    [Fact]
    public void Watch_list_species_are_flagged_as_watch_list()
    {
        var s = _ix.StatusFor("Sander lucioperca", "IE");
        var w = Assert.Single(s, x => x.ListCode == "N");
        Assert.True(w.Invasive);
        Assert.Equal("Watch list", w.Category);
        Assert.Equal("Watch list (Ireland 2013)", SpeciesIndex.ShortStatus(s));
        Assert.StartsWith("Watch list for the island of Ireland", w.Text(c => c ?? ""));
    }

    [Theory]
    [InlineData("High", "High impact", true)]
    [InlineData("medium impact", "Medium impact", true)]
    [InlineData("Watch", "Watch list", true)]
    [InlineData("low", "Low impact", false)]
    [InlineData("non-native", "Introduced", false)]
    [InlineData("", "Invasive", true)]
    public void Categories_from_a_list_file(string text, string category, bool invasive) =>
        Assert.Equal((category, invasive), SpeciesIndex.CategoryOf(text, "Invasive"));

    [Fact]
    public void Own_list_from_a_file_applies_where_it_says_and_finds_synonyms()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rosa-list-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        var csv = Path.Combine(dir, "NBDC medium impact.csv");
        File.WriteAllText(csv, "Species,Common name,Impact\nFallopia japonica,Japanese knotweed,High\nBuddleja davidii,Butterfly-bush,Medium\nAcer pseudoplatanus,Sycamore,low\n,,\n");
        var rows = SpeciesIndex.ReadListFile(csv);
        Assert.Equal(3, rows.Count);
        var txt = Path.Combine(dir, "watch.txt");
        File.WriteAllText(txt, "# my watch list\nLudwigia grandiflora\n\nCrassula helmsii\n");
        Assert.Equal(2, SpeciesIndex.ReadListFile(txt).Count);

        var list = _ix.AddUserList("NBDC medium impact", "IE-ISLAND", rows, "Invasive", "NBDC medium impact.csv");
        try
        {
            Assert.Equal(3, list.Entries.Count);
            var buddleja = _ix.StatusFor("Buddleja davidii", "IE").Single(x => x.ListCode == "U");
            Assert.Equal("Medium impact", buddleja.Category);
            Assert.Contains("NBDC medium impact", buddleja.Text(c => c ?? ""));
            // the list says Fallopia japonica; the accepted name finds it too
            Assert.Contains(_ix.StatusFor("Reynoutria japonica", "IE"), x => x.ListCode == "U" && x.Category == "High impact");
            // low impact counts as listed, not invasive
            Assert.False(_ix.StatusFor("Acer pseudoplatanus", "IE").Single(x => x.ListCode == "U").Invasive);
            // not in Spain
            Assert.DoesNotContain(_ix.StatusFor("Buddleja davidii", "ES"), x => x.ListCode == "U");
            // kept on disk
            Assert.Contains(new SpeciesIndex(Path.GetDirectoryName(_ix.FilePath)!).UserLists, l => l.Name == "NBDC medium impact");
        }
        finally
        {
            _ix.RemoveUserList(list);
        }

        Assert.DoesNotContain(_ix.UserLists, l => l.Name == "NBDC medium impact");
    }
}
