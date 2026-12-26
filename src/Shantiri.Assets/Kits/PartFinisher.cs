using System.Numerics;
using System.Security.Cryptography;
using Shantiri.Assets.Content;
using Shantiri.Assets.Exchange;
using Shantiri.Core;

namespace Shantiri.Assets.Kits;

/// <summary>Zakłada części własne tekstury i zmieniony materiał. Pliki z gry zostają nietknięte, bo używają ich też inne części i modele.</summary>
internal static class PartFinisher
{
    // Połysk z samej tekstury koloru jest za słaby, bo tkaniny i metal są na niej ciemne.
    private const float GlossGain = 1.6f;
    private const int PlainSize = 16; // Mniejszy obraz DXT nie ma poziomu, którego używa gra.

    /// <param name="original">Część przed dołożeniem obrazów z gry. Materiał, którego tekstura się nie zmienia, zostaje z niej.</param>
    /// <param name="part">Ta sama część z obrazami.</param>
    /// <param name="read">Czyta plik tekstury z folderu zestawu.</param>
    public static ReadyPart Cover(ReadyPart original, ReadyPart part, IReadOnlyList<KitTexture> textures, Func<string, byte[]> read)
    {
        var (materials, images, looks) = (original.Materials.ToArray(), part.Images.ToList(), original.Looks.ToArray());
        for (var number = 0; number < materials.Length; number++)
        {
            if (textures.FirstOrDefault(texture => texture.Material == original.Materials[number].Name) is not { } texture)
                continue;
            var file = read(texture.File);
            // Nazwa z pliku ma w sobie skrót treści, więc dwie własne tekstury nie nadpisują się w modzie.
            materials[number] = SetImage(part.Materials[number], images, Path.GetFileNameWithoutExtension(texture.File).Replace('.', '_'), file);
            SetTexture(part, looks, number, PngFile.Read(file));
        }
        return part with { Materials = materials, Images = images, Looks = looks };
    }

    /// <summary>Zakłada na wybrane materiały gotowe obrazy.</summary>
    /// <param name="original">Część przed dołożeniem obrazów z gry.</param>
    /// <param name="part">Ta sama część z obrazami.</param>
    public static ReadyPart Replace(ReadyPart original, ReadyPart part, IEnumerable<(int Material, TextureImage Image)> changed)
    {
        var (materials, images, looks) = (original.Materials.ToArray(), part.Images.ToList(), original.Looks.ToArray());
        foreach (var (number, image) in changed)
        {
            var file = PngFile.Write(image, isQuick: true);
            materials[number] = SetImage(part.Materials[number], images, $"{part.Materials[number].Name}_{Convert.ToHexString(SHA256.HashData(file))[..8].ToLowerInvariant()}", file);
            SetTexture(part, looks, number, image);
        }
        return part with { Materials = materials, Images = images, Looks = looks };
    }

    /// <summary>Obrazy części, po jednym na materiał. Null, gdy materiał go nie ma.</summary>
    public static TextureImage?[] ReadImages(ReadyPart part) => [.. part.Materials.AsParallel().AsOrdered().Select(material => material.Image < 0 ? null : PngFile.Read(part.Images[material.Image].File))];

    /// <param name="part">Część z obrazami.</param>
    /// <param name="sources">Wynik <see cref="ReadImages"/>.</param>
    public static ReadyPart Finish(ReadyPart part, TextureImage?[] sources, KitFinish finish)
    {
        var (materials, images, looks) = (part.Materials.ToArray(), part.Images.ToList(), part.Looks.ToArray());
        Parallel.ForEach(part.Meshes.Select(mesh => mesh.Material).Distinct().ToArray(), number =>
        {
            var look = looks[part.Meshes.Index().First(mesh => mesh.Item.Material == number).Index];
            var image = sources[number];
            var gloss = finish.Gloss is > 0 and var strength ? CreateGloss(look.Gloss?.Levels[0] ?? image, look.Gloss is null ? strength * GlossGain : strength) : null;
            if (finish.Opacity is < 1 and var opacity)
            {
                image = Fade(image, opacity, isSolid: look.Alpha == MaterialAlpha.Opaque);
                var faded = PngFile.Write(image, isQuick: true);
                lock (images)
                    materials[number] = SetImage(materials[number], images, $"{materials[number].Name}_{(int)MathF.Round(opacity * 100)}", faded) with { Alpha = "BLEND" };
                SetTexture(part, looks, number, image);
            }
            var isSharpened = finish.Gloss is > 0 || finish.Sharpness is not null;
            var specFactor = isSharpened ? MinSharpness + Math.Clamp(finish.Sharpness ?? FindSharpness(look), 0, 1) * (MaxSharpness - MinSharpness) : look.SpecFactor;
            materials[number] = materials[number] with { IsUnlit = finish.IsGlowing ?? materials[number].IsUnlit, Finish = new(finish, gloss, specFactor) };
            foreach (var (index, _) in part.Meshes.Index().Where(mesh => mesh.Item.Material == number))
                looks[index] = Change(looks[index], materials[number].Finish!);
        });
        return part with { Materials = materials, Images = images, Looks = looks };
    }

    /// <summary>Materiał, który ma część bez zmian.</summary>
    public static KitFinish Describe(ModelMaterial look) => new(look.Gloss is null ? 0 : 1, FindSharpness(look), Math.Clamp(look.MetalMirror, 0, 1), look.IsSelfLit, 1);

    // Bez połysku pole SpecFactor nic nie znaczy, więc suwak zaczyna od średniej ostrości.
    private static float FindSharpness(ModelMaterial look) => look.Gloss is null ? 1 / 3f : Math.Clamp((look.SpecFactor - MinSharpness) / (MaxSharpness - MinSharpness), 0, 1);

    // Poza tym zakresem gra nie zmienia już odblasku. H5-Render: docs/pseudocode/shaders.md §4, VA 00897535
    private const float MinSharpness = 8, MaxSharpness = 32;

    /// <summary>To samo, co <see cref="MaterialImporter"/> zapisze w polach materiału.</summary>
    private static ModelMaterial Change(ModelMaterial look, MaterialFinish finish) => look with
    {
        Gloss = finish.Gloss is { } gloss ? Compress(gloss, look.Texture) : finish.Fields.Gloss is 0 ? null : look.Gloss,
        SpecFactor = finish.SpecFactor,
        MetalMirror = finish.Fields.Mirror ?? look.MetalMirror,
        DielMirror = finish.Fields.Mirror is 0 ? 0 : look.DielMirror,
        IsSelfLit = finish.Fields.IsGlowing ?? look.IsSelfLit,
        Alpha = finish.Fields.Opacity is < 1 ? MaterialAlpha.Transparent : look.Alpha,
    };

    /// <summary>Maska połysku w kolorach części, żeby metal błyszczał jak metal, a szwy zostały matowe.</summary>
    // Tak samo robią autorzy gry: kopuły i smok mają kolor połysku z własnej tekstury. H5-Render: docs/pseudocode/shaders.md §8
    private static TextureImage CreateGloss(TextureImage? image, float strength)
    {
        image ??= new(PlainSize, PlainSize, [.. Enumerable.Repeat<byte>(255, PlainSize * PlainSize * 4)]);
        return image with { Pixels = [.. image.Pixels.Select((value, i) => i % 4 == 3 ? (byte)255 : (byte)Math.Min(255, MathF.Round(value * strength)))] };
    }

    /// <param name="isSolid">Materiał nie używał przezroczystości z tekstury, więc to, co w niej jest, nic nie znaczy.</param>
    private static TextureImage Fade(TextureImage? image, float opacity, bool isSolid)
    {
        image ??= new(PlainSize, PlainSize, [.. Enumerable.Repeat<byte>(255, PlainSize * PlainSize * 4)]);
        return image with { Pixels = [.. image.Pixels.Select((value, i) => i % 4 != 3 ? value : (byte)MathF.Round((isSolid ? 255 : value) * Math.Clamp(opacity, 0, 1)))] };
    }

    private static GltfMaterial SetImage(GltfMaterial material, List<GltfImage> images, string name, byte[] file)
    {
        images.Add(new(name, file));
        return material with { Name = name, Color = Vector4.One, Image = images.Count - 1, Game = material.Game is { } game ? game with { IsRepainted = true } : null };
    }

    private static void SetTexture(ReadyPart part, ModelMaterial[] looks, int material, TextureImage image)
    {
        var texture = Compress(image, null);
        foreach (var (index, _) in part.Meshes.Index().Where(mesh => mesh.Item.Material == material))
            looks[index] = looks[index] with { Texture = looks[index].Texture is { } known ? known with { Levels = texture.Levels } : texture };
    }

    private static ModelTexture Compress(TextureImage image, ModelTexture? wrap) => new(DdsReader.ReadLevels(DdsWriter.Write(image, DdsWriter.ChooseFormat(image))), wrap?.WrapX ?? true, wrap?.WrapY ?? true);
}
