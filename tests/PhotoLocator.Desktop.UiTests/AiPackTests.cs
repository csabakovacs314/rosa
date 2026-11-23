using System.Text.Json;
using ImageMagick;
using PhotoLocator.Desktop.Services;

namespace PhotoLocator.Desktop.UiTests;

/// <summary>
/// Checks the C# side of the AI pack against the Python reference outputs. The pack is about 650 MB, so these
/// run only when PHOTOLOCATOR_AI_PACK points to it (on the build machine of the pack, and in the release check).
/// </summary>
public class AiPackTests
{
    private static string? Pack => Environment.GetEnvironmentVariable("PHOTOLOCATOR_AI_PACK") is { } p && File.Exists(Path.Combine(p, "vision.onnx")) ? p : null;

    [Fact]
    public void Tokenizer_matches_the_reference_tokenizer()
    {
        Assert.Equal(new[] { 49406, 320, 1125, 539, 320, 1929, 49407, 49407 }, ClipTokenizer.Shared.Encode("A photo of a dog").Take(8));
        Assert.Equal(77, ClipTokenizer.Shared.Encode("x").Length);
        // longer words are split into known pieces
        Assert.All(ClipTokenizer.Shared.Encode("Kauai waterfall, Hawaiʻi!"), id => Assert.InRange(id, 0, 49407));
    }

    [Fact]
    public void Picture_and_text_embeddings_match_python()
    {
        if (Pack is not { } pack)
        {
            return;
        }

        var reference = JsonDocument.Parse(File.ReadAllText(Path.Combine(pack, "reference.json"))).RootElement;
        float[] Ref(string name) => reference.GetProperty(name).EnumerateArray().Select(e => e.GetSingle()).ToArray();
        static float Cos(float[] a, float[] b)
        {
            double d = 0, na = 0, nb = 0;
            for (var i = 0; i < a.Length; i++)
            {
                d += a[i] * b[i];
                na += a[i] * a[i];
                nb += b[i] * b[i];
            }

            return (float)(d / Math.Sqrt(na) / Math.Sqrt(nb));
        }

        using var ai = new AiPack(pack);
        Assert.True(ai.IsInstalled);
        using var img = new MagickImage(Path.Combine(pack, "Kauai.png"));
        var r = ai.Analyse(AiPack.Preprocess(img));
        Assert.True(Cos(r.ClipEmbedding, Ref("clip")) > 0.97, $"clip {Cos(r.ClipEmbedding, Ref("clip"))}");
        var hint = r.Hints[0];
        Assert.InRange(hint.Latitude, 21.5, 22.5);
        Assert.InRange(hint.Longitude, -160.0, -159.0);
        Assert.Contains("United States", hint.Place);

        var text = ai.EmbedText("a photo of a dog");
        Assert.True(Cos(text, Ref("text")) > 0.999, $"text {Cos(text, Ref("text"))}");
        // the Kauai picture is closer to "a waterfall in a green valley" than to "a city street at night"
        Assert.True(AiPack.Cosine(r.ClipEmbedding, ai.EmbedText("a waterfall in a green valley")) >
                    AiPack.Cosine(r.ClipEmbedding, ai.EmbedText("a city street at night")));
        File.WriteAllText(Path.Combine(Ui.OutDir, "ai-hints.txt"), string.Join(Environment.NewLine, r.Hints));
    }
}
