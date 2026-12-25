using System.Text;
using Shantiri.Assets.Database;
using Shantiri.Assets.Mods;

namespace Shantiri.Assets.Exchange;

/// <summary>Opis tekstury, czyli plik XDB, który stoi obok pliku DDS.</summary>
internal static class TextureObject
{
    /// <summary>Formaty, których nazwy w plikach XDB są znane. Pozostałe trzeba zapisać jako jeden z nich.</summary>
    // Nazwy z tekstur gry: H5-Render: research/reports/RN-06G.md.
    public static bool IsKnown(DdsFormat format) => format is DdsFormat.Dxt1 or DdsFormat.Dxt3 or DdsFormat.Dxt5 or DdsFormat.Argb8888;

    /// <param name="image">Nazwa pliku DDS w tym samym folderze.</param>
    /// <param name="wrap">Na przykład WRAP albo CLAMP.</param>
    // Pola i ich kolejność jak w teksturach z gry.
    public static byte[] Create(string image, DdsFormat format, int width, int height, string wrap) => Encoding.UTF8.GetBytes($"""
        <?xml version="1.0" encoding="UTF-8"?>
        <Texture>
        	<SrcName href=""/>
        	<DestName href="{image}"/>
        	<Type>REGULAR</Type>
        	<ConversionType>CONVERT_ORDINARY</ConversionType>
        	<AddrType>{wrap}</AddrType>
        	<Format>{NameOf(format)}</Format>
        	<Width>{width}</Width>
        	<Height>{height}</Height>
        	<MappingSize>0</MappingSize>
        	<NMips>0</NMips>
        	<Gain>0</Gain>
        	<AverageColor>0</AverageColor>
        	<InstantLoad>false</InstantLoad>
        	<IsDXT>{(format == DdsFormat.Argb8888 ? "false" : "true")}</IsDXT>
        	<FlipY>false</FlipY>
        	<StandardExport>true</StandardExport>
        	<UseS3TC>false</UseS3TC>
        </Texture>

        """.ReplaceLineEndings("\r\n"));

    /// <summary>Kopia opisu z innym obrazem. Zawijanie i pozostałe ustawienia zostają.</summary>
    public static byte[] Change(XdbText old, string image, DdsFormat format, int width, int height)
    {
        var texture = new ObjectText(old, old.Root);
        texture.Set("DestName", $"<DestName href=\"{image}\"/>");
        texture.SetValue("Format", NameOf(format));
        texture.SetValue("Width", $"{width}");
        texture.SetValue("Height", $"{height}");
        texture.SetValue("IsDXT", format == DdsFormat.Argb8888 ? "false" : "true");
        // Plik źródłowy twórców gry dotyczył starego obrazu.
        if (texture.Find("SrcName") is { } source)
            old.SetChild(old.Root, source, "<SrcName href=\"\"/>");
        return old.Write(keepsFolder: true);
    }

    private static string NameOf(DdsFormat format) => format switch { DdsFormat.Dxt1 => "TF_DXT1", DdsFormat.Dxt3 => "TF_DXT3", DdsFormat.Dxt5 => "TF_DXT5", _ => "TF_8888" };
}
