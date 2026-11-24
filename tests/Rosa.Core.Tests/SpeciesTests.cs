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
}
