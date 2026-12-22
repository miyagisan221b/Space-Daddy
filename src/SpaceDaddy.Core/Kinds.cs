using System.Collections.Frozen;

namespace SpaceDaddy.Core;

/// <summary>What sort of file something is, going by the end of its name.</summary>
public static class Kinds
{
    public const string Other = "Everything else";

    private static readonly (string Name, string Hint, string Endings)[] Known =
    [
        ("Video", "Films, clips and recordings", "mp4 mkv avi mov wmv webm m4v mpg mpeg flv m2ts mts vob mxf braw r3d ogv 3gp"),
        ("Pictures", "Photos and artwork", "jpg jpeg png gif bmp tif tiff webp heic heif raw cr2 cr3 nef arw dng psd psb ai svg ico exr hdr tga kra xcf"),
        ("Audio", "Music, podcasts and samples", "mp3 flac wav m4a aac ogg opus wma aif aiff mid m4b"),
        ("Documents", "Text, spreadsheets, slides and email", "pdf doc docx xls xlsx xlsm ppt pptx odt ods odp rtf epub mobi csv pst ost one md"),
        ("Zips and installers", "Archives, compressed backups and setup files", "zip rar 7z tar gz tgz bz2 xz zst cab msi msix msixbundle appx appxbundle msp nupkg whl jar apk"),
        ("Programs", "Apps and the parts they need", "exe dll sys ocx lib so node pyd winmd mui drv"),
        ("Game files", "Levels, textures and other game data", "pak ucas utoc uasset umap ubulk vpk bundle assets ress unity3d bsa ba2 esm wad rpf forge pck gcf bnk wem arc fsb bk2 bik"),
        ("Disk images", "Virtual machines, Docker and discs", "vhdx vhd vmdk vdi qcow2 iso img wim esd avhdx hdd"),
        ("AI models", "Weights for local models", "safetensors gguf ggml ckpt onnx pt pth tflite pb h5"),
        ("Databases and backups", "Saved data and copies of it", "db sqlite sqlite3 db3 mdf ldf ndf bak bacpac dump sql edb mdb accdb parquet vscdb"),
        ("Code and logs", "Source, build output and log files", "cs js ts tsx jsx mjs cjs py java kt c cc cpp h hpp rs go rb php css scss html htm xml json yaml yml toml map pdb ipdb iobj obj o a pch ilk log etl txt tlog cache"),
    ];

    private static readonly FrozenDictionary<string, int> ByEnding = Known.SelectMany((k, i) => k.Endings.Split(' ').Select(e => KeyValuePair.Create("." + e, i)))
        .ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    // Looks endings up without making a string for each of the millions of files in a scan.
    private static readonly FrozenDictionary<string, int>.AlternateLookup<ReadOnlySpan<char>> Endings = ByEnding.GetAlternateLookup<ReadOnlySpan<char>>();

    internal static int Count => Known.Length + 1;

    public static string Of(string fileName) => NameOf(IndexOf(fileName));

    public static string HintFor(string kind) => Known.FirstOrDefault(k => k.Name == kind).Hint ?? "Anything it doesn't recognise";

    internal static int IndexOf(ReadOnlySpan<char> fileName) => Endings.TryGetValue(Path.GetExtension(fileName), out var kind) ? kind : Known.Length;

    internal static string NameOf(int index) => index < Known.Length ? Known[index].Name : Other;
}
