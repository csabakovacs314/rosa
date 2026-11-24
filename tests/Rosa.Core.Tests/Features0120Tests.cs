using System.Net;
using System.Text;
using ClosedXML.Excel;
using Microsoft.Data.Sqlite;
using Rosa.Core.Export;
using Rosa.Core.Import;
using Rosa.Core.Models;
using Rosa.Core.Species;
using Rosa.Core.Storage;

namespace Rosa.Core.Tests;

/// <summary>Answers like Pl@ntNet without leaving the machine, and remembers what was asked.</summary>
internal sealed class FakePlantNet : HttpMessageHandler
{
    public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
    public string Body { get; set; } = Features0120Tests.Answer;
    public TimeSpan? RetryAfter { get; set; }
    public List<(HttpMethod Method, Uri Uri, string Body)> Requests { get; } = new();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content != null ? Encoding.Latin1.GetString(await request.Content.ReadAsByteArrayAsync(ct)) : "";
        Requests.Add((request.Method, request.RequestUri!, body));
        var r = new HttpResponseMessage(Status) { Content = new StringContent(Body, Encoding.UTF8, "application/json") };
        if (RetryAfter is { } d)
        {
            r.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(d);
        }

        return r;
    }
}

/// <summary>0.12.0: the species of each photo (schema 6) and the Pl@ntNet client.</summary>
public class Features0120Tests
{
    // shaped like the documented answer of POST /v2/identify (gbif id as a string, as Pl@ntNet sends it)
    internal const string Answer = """
        {
          "query": { "project": "all", "images": ["a1"], "organs": ["flower"], "includeRelatedImages": false, "noReject": false },
          "predictedOrgans": [ { "image": "a1", "filename": "photo1.jpg", "organ": "flower", "score": 0.93 } ],
          "language": "en",
          "preferedReferential": "k-world-flora",
          "bestMatch": "Impatiens glandulifera Royle",
          "results": [
            { "score": 0.08112,
              "species": { "scientificNameWithoutAuthor": "Impatiens balfourii", "scientificNameAuthorship": "Hook.f.",
                "genus": { "scientificNameWithoutAuthor": "Impatiens" }, "family": { "scientificNameWithoutAuthor": "Balsaminaceae" },
                "commonNames": ["Balfour's touch-me-not"], "scientificName": "Impatiens balfourii Hook.f." },
              "gbif": { "id": "2891776" }, "powo": { "id": "380185-1" } },
            { "score": 0.87342,
              "species": { "scientificNameWithoutAuthor": "Impatiens glandulifera", "scientificNameAuthorship": "Royle",
                "genus": { "scientificNameWithoutAuthor": "Impatiens" }, "family": { "scientificNameWithoutAuthor": "Balsaminaceae" },
                "commonNames": ["Himalayan balsam", "Indian balsam", "Policeman's helmet"], "scientificName": "Impatiens glandulifera Royle" },
              "gbif": { "id": "2891770" }, "powo": { "id": "380281-1" } }
          ],
          "version": "2025-01-17 (7.3)",
          "remainingIdentificationRequests": 487
        }
        """;

    private static readonly byte[] Jpeg = { 0xFF, 0xD8, 0xFF, 0xD9 };

    [Fact]
    public void Answer_is_read_best_first_with_family_common_names_and_quota()
    {
        var a = PlantNetClient.Parse(Answer);
        Assert.Equal(2, a.Suggestions.Count);
        var top = a.Suggestions[0];
        Assert.Equal("Impatiens glandulifera", top.Name);
        Assert.Equal("Royle", top.Author);
        Assert.Equal("Balsaminaceae", top.Family);
        Assert.Equal(87, top.Percent);
        Assert.Equal(2891770, top.GbifId);
        Assert.Equal(new[] { "Himalayan balsam", "Indian balsam", "Policeman's helmet" }, top.CommonNames);
        Assert.Equal(487, a.Remaining);
        Assert.Equal("flower", a.PredictedOrgan);
        Assert.Equal("2025-01-17 (7.3)", a.Engine);
        Assert.Equal("Impatiens glandulifera Royle", a.BestMatch);
    }

    [Fact]
    public void Odd_answers_do_not_break_the_reader()
    {
        Assert.Empty(PlantNetClient.Parse("{}").Suggestions);
        var a = PlantNetClient.Parse("""{ "results": [ { "score": 1.7, "species": { "scientificNameWithoutAuthor": "Bellis perennis" }, "gbif": { "id": 3117424 } }, { "score": 0.2 } ] }""");
        var s = Assert.Single(a.Suggestions);
        Assert.Equal(1, s.Score);
        Assert.Equal(3117424, s.GbifId);
        Assert.Null(s.Family);
        Assert.Null(a.Remaining);
    }

    [Fact]
    public async Task Request_sends_pictures_and_organs_with_the_key_as_a_query_parameter()
    {
        var fake = new FakePlantNet();
        using var client = new PlantNetClient(" my key ", fake);
        var a = await client.IdentifyAsync(new[] { new PlantNetImage(Jpeg, "flower"), new PlantNetImage(Jpeg, "nonsense") }, "k-world-flora");
        Assert.Equal(2, a.Suggestions.Count);
        var (method, uri, body) = Assert.Single(fake.Requests);
        Assert.Equal(HttpMethod.Post, method);
        Assert.Equal("my-api.plantnet.org", uri.Host);
        Assert.Equal("/v2/identify/k-world-flora", uri.AbsolutePath);
        Assert.Contains("api-key=my%20key", uri.Query);
        Assert.Contains("no-reject=false", uri.Query);
        Assert.Contains("lang=en", uri.Query);
        Assert.Contains("include-related-images=false", uri.Query);
        Assert.Equal(2, CountOf(body, "name=images"));
        Assert.Equal(2, CountOf(body, "name=organs"));
        Assert.Contains("flower", body);
        Assert.Contains("auto", body); // an unknown organ is sent as auto
        Assert.Equal(2, CountOf(body, "image/jpeg"));
    }

    private static int CountOf(string hay, string needle) => (hay.Length - hay.Replace(needle, "").Length) / needle.Length;

    [Fact]
    public async Task Try_anyway_turns_the_plant_check_off()
    {
        var fake = new FakePlantNet();
        using var client = new PlantNetClient("k", fake);
        await client.IdentifyAsync(new[] { new PlantNetImage(Jpeg) }, noReject: true);
        Assert.Contains("no-reject=true", fake.Requests[0].Uri.Query);
        Assert.Equal("/v2/identify/all", fake.Requests[0].Uri.AbsolutePath);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, PlantNetProblem.NoPlantFound)]
    [InlineData(HttpStatusCode.Unauthorized, PlantNetProblem.KeyRejected)]
    [InlineData(HttpStatusCode.Forbidden, PlantNetProblem.KeyRejected)]
    [InlineData(HttpStatusCode.TooManyRequests, PlantNetProblem.DailyLimit)]
    [InlineData(HttpStatusCode.RequestEntityTooLarge, PlantNetProblem.TooLarge)]
    [InlineData(HttpStatusCode.BadRequest, PlantNetProblem.BadRequest)]
    [InlineData(HttpStatusCode.InternalServerError, PlantNetProblem.ServiceError)]
    public async Task Errors_become_plain_problems(HttpStatusCode status, PlantNetProblem problem)
    {
        var fake = new FakePlantNet { Status = status, Body = """{ "statusCode": 400, "error": "Bad Request", "message": "organs: wrong value" }""" };
        if (status == HttpStatusCode.TooManyRequests)
        {
            fake.RetryAfter = TimeSpan.FromHours(3);
        }

        using var client = new PlantNetClient("secret-key", fake);
        var ex = await Assert.ThrowsAsync<PlantNetException>(() => client.IdentifyAsync(new[] { new PlantNetImage(Jpeg) }));
        Assert.Equal(problem, ex.Problem);
        Assert.DoesNotContain("secret-key", ex.Message);
        if (problem == PlantNetProblem.DailyLimit)
        {
            Assert.NotNull(ex.RetryAfter);
            Assert.Contains("midnight UTC", ex.Message);
        }

        if (problem == PlantNetProblem.BadRequest)
        {
            Assert.Contains("organs: wrong value", ex.Message);
        }
    }

    [Fact]
    public async Task No_key_and_too_many_pictures_are_refused_before_anything_is_sent()
    {
        var fake = new FakePlantNet();
        using (var none = new PlantNetClient("  ", fake))
        {
            var ex = await Assert.ThrowsAsync<PlantNetException>(() => none.IdentifyAsync(new[] { new PlantNetImage(Jpeg) }));
            Assert.Equal(PlantNetProblem.NoKey, ex.Problem);
        }

        using var client = new PlantNetClient("k", fake);
        await Assert.ThrowsAsync<ArgumentException>(() => client.IdentifyAsync(Enumerable.Repeat(new PlantNetImage(Jpeg), 6).ToList()));
        await Assert.ThrowsAsync<ArgumentException>(() => client.IdentifyAsync(Array.Empty<PlantNetImage>()));
        Assert.Empty(fake.Requests);
    }

    [Fact]
    public async Task Floras_are_read_flat_or_in_groups_and_sorted_for_a_place()
    {
        var fake = new FakePlantNet
        {
            Body = """
                [ { "id": "k-world-flora", "title": "World flora", "description": "Plants of the world flora", "speciesCount": 73591 },
                  { "id": "invasion", "title": "Invasive plants", "speciesCount": 1087 },
                  { "id": "th", "title": "Themes", "projects": [ { "id": "weeds", "title": "Weeds", "speciesCount": 1426 }, { "id": "invasion", "title": "Invasive plants" } ] } ]
                """,
        };
        using var client = new PlantNetClient("k", fake);
        var list = await client.FlorasAsync(51.8985, -8.4756);
        Assert.Equal(new[] { "k-world-flora", "invasion", "weeds" }, list.Select(f => f.Id));
        Assert.Equal("Invasive plants (1,087 species)", list[1].Display);
        Assert.Equal(HttpMethod.Get, fake.Requests[0].Method);
        Assert.Equal("/v2/projects", fake.Requests[0].Uri.AbsolutePath);
        Assert.Contains("lat=51.899", fake.Requests[0].Uri.Query);
        Assert.Contains("lon=-8.476", fake.Requests[0].Uri.Query);
    }

    // ----- schema 6 -----

    private static (PhotoRepository Repo, PhotoRecord Photo) OnePhoto()
    {
        var repo = new PhotoRepository(Samples.TempFile(".db"));
        var rec = new ImportService(repo).Analyze(Samples.Path_("phone_dublin.jpg"), "x");
        repo.Insert(rec);
        return (repo, repo.GetAll().Single());
    }

    [Fact]
    public void Species_and_the_last_identification_are_kept()
    {
        var (repo, p) = OnePhoto();
        Assert.Null(p.Species);
        Assert.Equal(SpeciesSource.None, p.SpeciesSource);
        p.Species = "Impatiens glandulifera";
        p.SpeciesSource = SpeciesSource.PlantNet;
        p.SpeciesScore = 0.87342;
        p.PlantId = new PlantIdentification
        {
            WhenUtc = new DateTime(2026, 11, 24, 13, 5, 0, DateTimeKind.Utc), Project = "k-world-flora", Organ = "flower", PredictedOrgan = "flower",
            Engine = "2025-01-17 (7.3)", PhotosTogether = 2, Group = "g1", Suggestions = PlantNetClient.Parse(Answer).Suggestions.ToList(),
        };
        repo.SaveSpecies(new[] { p });

        var back = repo.GetAll().Single();
        Assert.Equal("Impatiens glandulifera", back.Species);
        Assert.Equal(SpeciesSource.PlantNet, back.SpeciesSource);
        Assert.Equal(0.87342, back.SpeciesScore!.Value, 5);
        Assert.Equal("k-world-flora", back.PlantId!.Project);
        Assert.Equal("g1", back.PlantId.Group);
        Assert.Equal(2, back.PlantId.PhotosTogether);
        Assert.Equal(87, back.PlantId.Suggestions[0].Percent);
        Assert.Equal("Himalayan balsam", back.PlantId.Suggestions[0].CommonNames[0]);
        Assert.Equal(1, repo.SpeciesCounts()["impatiens glandulifera"]);

        // tags and ratings saved later keep the species (one record in memory, saved in full)
        back.Rating = 4;
        back.Tags.Add("riverbank");
        repo.SaveExtras(new[] { back });
        var again = repo.GetAll().Single();
        Assert.Equal("Impatiens glandulifera", again.Species);
        Assert.Equal(4, again.Rating);

        // undo of Remove brings the species back
        repo.Remove(new[] { again.Id });
        repo.Restore(new[] { again });
        Assert.Equal("Impatiens glandulifera", repo.GetAll().Single().Species);
    }

    [Fact]
    public void Clearing_the_species_keeps_the_suggestions_and_an_empty_name_is_no_species()
    {
        var (repo, p) = OnePhoto();
        p.Species = "  ";
        p.SpeciesSource = SpeciesSource.You;
        p.SpeciesScore = 0.5;
        p.PlantId = new PlantIdentification { WhenUtc = DateTime.UtcNow };
        repo.SaveSpecies(new[] { p });
        var back = repo.GetAll().Single();
        Assert.Null(back.Species);
        Assert.Equal(SpeciesSource.None, back.SpeciesSource);
        Assert.Null(back.SpeciesScore);
        Assert.NotNull(back.PlantId);
        Assert.Empty(back.PlantId!.Suggestions);
    }

    [Fact]
    public void A_damaged_answer_is_dropped_and_the_species_stays()
    {
        var (repo, p) = OnePhoto();
        p.Species = "Buddleja davidii";
        p.SpeciesSource = SpeciesSource.You;
        repo.SaveSpecies(new[] { p });
        using (var c = new SqliteConnection($"Data Source={repo.DatabasePath};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "UPDATE photos SET plant_id = '{not json';";
            cmd.ExecuteNonQuery();
        }

        var back = repo.GetAll().Single();
        Assert.Equal("Buddleja davidii", back.Species);
        Assert.Null(back.PlantId);
    }

    [Fact]
    public void Version_5_library_gets_the_species_columns()
    {
        var (repo, _) = OnePhoto();
        var path = repo.DatabasePath;
        SqliteConnection.ClearAllPools();
        using (var c = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = """
                DROP INDEX ix_photos_species;
                ALTER TABLE photos DROP COLUMN species; ALTER TABLE photos DROP COLUMN species_source;
                ALTER TABLE photos DROP COLUMN species_score; ALTER TABLE photos DROP COLUMN plant_id;
                PRAGMA user_version = 5;
                """;
            cmd.ExecuteNonQuery();
            cmd.CommandText = "SELECT COUNT(*) FROM pragma_table_info('photos') WHERE name = 'species';";
            Assert.Equal(0L, (long)cmd.ExecuteScalar()!);
        }

        SqliteConnection.ClearAllPools();
        var again = new PhotoRepository(path);
        var p = again.GetAll().Single();
        Assert.Null(p.Species);
        p.Species = "Gunnera tinctoria";
        again.SaveSpecies(new[] { p });
        Assert.Equal("Gunnera tinctoria", new PhotoRepository(path).GetAll().Single().Species);
    }

    [Fact]
    public void Species_or_first_tag_is_what_maps_use()
    {
        var p = new PhotoRecord { Tags = { "Fallopia japonica", "roadside" } };
        Assert.Equal("Fallopia japonica", p.SpeciesOrFirstTag);
        p.Species = "Reynoutria japonica";
        Assert.Equal("Reynoutria japonica", p.SpeciesOrFirstTag);
        p.Species = " ";
        Assert.Equal("Fallopia japonica", p.SpeciesOrFirstTag);
    }

    [Fact]
    public void Excel_has_the_species_and_who_set_it()
    {
        var (repo, p) = OnePhoto();
        p.Species = "Impatiens glandulifera";
        p.SpeciesSource = SpeciesSource.PlantNet;
        p.SpeciesScore = 0.873;
        repo.SaveSpecies(new[] { p });
        var path = Samples.TempFile(".xlsx");
        new ExcelExporter().Export(repo.GetAll(), path);
        using var wb = new XLWorkbook(path);
        var ws = wb.Worksheet("Photos");
        Assert.Equal("Species", ws.Cell(1, 2).GetString());
        Assert.Equal("Species set by", ws.Cell(1, 3).GetString());
        Assert.Equal("Impatiens glandulifera", ws.Cell(2, 2).GetString());
        Assert.Equal("Pl@ntNet 87 %, accepted by you", ws.Cell(2, 3).GetString());
    }
}
