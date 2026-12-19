using System.IO.Compression;
using System.Text;
using Nexaflow.Features.Common;
using Nexaflow.Features.Images.Editing.Made;
using Nexaflow.Media.Pictures.Metadata;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Viewers.Images;

/// <summary>
/// Pictures other apps drew: A1111's and Forge's <c>parameters</c>, InvokeAI's <c>invokeai_metadata</c>, read from the PNG's text
/// in whichever chunk the app wrote it, into a record whose model is another app's — and a picture carrying Nexaflow's own record
/// read by it, ComfyUI's graph by nothing.
/// </summary>
[TestClass]
[CoversNode("images-foreign-recall")]
public class ForeignRecordsTests
{
    private const string A1111 =
        "A lighthouse on a cliff at dusk,\nOil painting\n"
        + "Negative prompt: blurry, low quality\n"
        + "Steps: 28, Sampler: DPM++ 2M, Schedule type: Karras, CFG scale: 6.5, Seed: 12345, Size: 832x1216, Model hash: 31e35c80fc, "
        + "Model: sd_xl_base_1.0, Lora hashes: \"detail: a1b2, film \\\"grain\\\": c3d4\", Version: f2.0.1v1.10.1-previous";

    private const string InvokeAi =
        """{"generation_mode":"sdxl_txt2img","positive_prompt":"A fox in the snow","negative_prompt":"","width":1024,"height":768,"seed":987654,"cfg_scale":5.5,"steps":30,"model":{"key":"abc","name":"Juggernaut XL v9","base":"sdxl"},"app_version":"5.6.0"}""";

    /// <summary>A small PNG carrying <paramref name="chunks"/> — each its type and its data — as an app would write them.</summary>
    private static byte[] Png(params (string Type, byte[] Data)[] chunks)
        => new PngMetadata().Write(Nexaflow.Media.Png.PngEncoder.EncodeRgb(new byte[2 * 2 * 3], 2, 2),
                                   new MetadataBlocks { PngText = [.. chunks.Select(c => (byte[])[.. Encoding.ASCII.GetBytes(c.Type), .. c.Data])] });

    private static (string, byte[]) Text(string keyword, string text) => ("tEXt", [.. Encoding.Latin1.GetBytes(keyword), 0, .. Encoding.Latin1.GetBytes(text)]);

    private static (string, byte[]) International(string keyword, string text) => ("iTXt", [.. Encoding.Latin1.GetBytes(keyword), 0, 0, 0, 0, 0, .. Encoding.UTF8.GetBytes(text)]);

    private static (string, byte[]) Compressed(string keyword, string text)
    {
        using var packed = new MemoryStream();
        using (var zlib = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true)) zlib.Write(Encoding.Latin1.GetBytes(text));
        return ("zTXt", [.. Encoding.Latin1.GetBytes(keyword), 0, 0, .. packed.ToArray()]);
    }

    [TestMethod]
    public void A1111sParameters_ReadAsTheRecord_TheModelAnotherAppsAndAQuotedValueKeptWhole()
    {
        foreach (var chunk in new[] { Text("parameters", A1111), Compressed("parameters", A1111), International("parameters", A1111) })
        {
            var made = PictureMadeRecord.Of(Png(chunk));

            Assert.IsNotNull(made, chunk.Item1);
            Assert.AreEqual("A lighthouse on a cliff at dusk,\nOil painting", made.Prompt, "the prompt, every line of it");
            Assert.AreEqual("blurry, low quality", made.NegativePrompt);
            Assert.AreEqual((28, 6.5, (int?)12345, 832, 1216), (made.Steps, made.Guidance, made.Seed, made.Width, made.Height));
            Assert.AreEqual(("sd_xl_base_1.0", true, "Forge"), (made.Model.Name, made.Model.Foreign, made.App), "Forge, by its version");
            Assert.AreEqual(MakingKind.Drawn, made.Kind);
        }
        Assert.AreEqual("AUTOMATIC1111", ForeignRecords.FromA1111("a heron\nSteps: 20, Seed: 3000000000, Version: v1.9.4")!.App);
        Assert.IsNull(ForeignRecords.FromA1111("a heron\nSteps: 20, Seed: 3000000000")!.Seed, "a seed past what a record holds is left out");
    }

    [TestMethod]
    public void InvokeAIsMetadata_ReadAsTheRecord_ByTheModelsName()
    {
        var made = PictureMadeRecord.Of(Png(Text("invokeai_metadata", InvokeAi)));

        Assert.IsNotNull(made);
        Assert.AreEqual(("A fox in the snow", (string?)null), (made.Prompt, made.NegativePrompt), "an empty keep-out is none");
        Assert.AreEqual((30, 5.5, (int?)987654, 1024, 768), (made.Steps, made.Guidance, made.Seed, made.Width, made.Height));
        Assert.AreEqual(("Juggernaut XL v9", true, "InvokeAI"), (made.Model.Name, made.Model.Foreign, made.App));
        Assert.AreEqual("an old one", ForeignRecords.FromInvokeAi("""{"positive_prompt":"a","model":{"model_name":"an old one"}}""")!.Model.Name,
                        "named as InvokeAI 3 named it");
    }

    [TestMethod]
    public void APictureOfOurOwn_IsReadByItsOwnRecord_AndComfyUIsGraphOrNoTextByNothing()
    {
        var ours = new MadeWith { Kind = MakingKind.Drawn, Prompt = "a heron", Model = new MadeModel("Nexaflow", "z-image-turbo", "Z-Image Turbo", HighQuality: false) };
        var both = PictureXmp.WithProperties(Png(Text("parameters", A1111)), MadeWith.Namespace, MadeWith.Prefix, ours.Properties(), MadeWith.Lists);
        Assert.AreEqual("a heron", PictureMadeRecord.Of(both)?.Prompt, "its own record before another app's");

        Assert.IsNull(PictureMadeRecord.Of(Png(Text("prompt", """{"3":{"class_type":"KSampler"}}"""))), "ComfyUI's graph is not read");
        Assert.IsNull(PictureMadeRecord.Of(Png()));
        Assert.IsNull(PictureMadeRecord.Of(Png(Text("parameters", ""))), "no prompt, no record");
    }
}
