using System.Globalization;
using SkiaSharp;
using Windows.Storage;

namespace KreatonVideo.Engine;

/// <summary>What there is to know about a file in the clip list: a small picture of it, and what the file and its maker say.</summary>
public sealed class FileDetails
{
    public required string Name { get; init; }
    public required string Folder { get; init; }
    public string? Type { get; private set; }
    public string? Size { get; private set; }
    public DateTime? Changed { get; private set; }
    public string? PictureSize { get; private set; }
    public string? Length { get; private set; }
    public DateTime? Taken { get; private set; }
    /// <summary>Why the file can't be used, if so.</summary>
    public string? Problem { get; private set; }
    public byte[]? Thumbnail { get; private set; }
    /// <summary>What the camera, the phone or the maker has put into the file, such as the lens or the artist. Only for showing.</summary>
    public IReadOnlyList<(string Name, string Value)> Meta { get; private set; } = [];

    /// <summary>What is known about the file itself, for showing.</summary>
    public IReadOnlyList<(string Name, string Value)> File => [.. new (string Name, string? Value)[]
    {
        ("File", Name), ("Folder", Folder), ("Problem", Problem), ("Type", Type), ("Size", Size), ("Changed", Changed?.ToString("g")), ("Picture size", PictureSize), ("Length", Length),
    }.Where(x => x.Value != null).Select(x => (x.Name, x.Value!))];

    const int Widest = 600, Highest = 440;

    /// <summary>Reads everything on a thread of its own, as a large photo takes a while. Nothing here throws for a file that is gone or broken.</summary>
    public static Task<FileDetails> Read(LibraryItem item) => Task.Run(async () =>
    {
        string path = item.Paths.First();
        var details = new FileDetails { Name = Path.GetFileName(path), Folder = Path.GetDirectoryName(path) ?? "" };
        var info = new FileInfo(path);
        if (!info.Exists)
        {
            details.Problem = "The file is not there any more.";
            return details;
        }
        var known = await Properties(path);
        details.Type = known.GetValueOrDefault("System.ItemTypeText") is string { Length: > 0 } type ? type : null;
        details.Size = Bytes(info.Length);
        details.Changed = info.LastWriteTime;
        details.Taken = new[] { "System.Photo.DateTaken", "System.Media.DateEncoded" }.Select(name => known.GetValueOrDefault(name)).OfType<DateTimeOffset>().Select(t => (DateTime?)t.LocalDateTime).FirstOrDefault();
        details.Meta = About(known, details.Taken);
        try
        {
            (details.Thumbnail, var size) = item.Main switch { ImageClip => Picture(path), VideoClip v => Frame(v), _ => (null, default) };
            if (size.Width > 0) details.PictureSize = $"{size.Width} × {size.Height}";
        }
        catch (Exception e) { details.Problem = e.Message; }
        if (item.Main is IMediaClip { SourceDuration: var length }) details.Length = $"{(int)length / 60}:{length % 60:00.0}";
        return details;
    });

    static string Bytes(long bytes) => bytes < 1024 * 1024 ? $"{Math.Max(1, bytes / 1024.0):0} KB" : bytes < 1L << 30 ? $"{bytes / 1048576.0:0.0} MB" : $"{bytes / 1073741824.0:0.00} GB";

    static (byte[]?, SKSizeI) Picture(string path)
    {
        using var image = SKImage.FromEncodedData(path) ?? throw new InvalidDataException("The picture could not be read.");
        float k = Math.Min(1, Math.Min((float)Widest / image.Width, (float)Highest / image.Height));
        return (Draw(image.Width * k, image.Height * k, c => c.DrawImage(image, new SKRect(0, 0, image.Width * k, image.Height * k), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear))),
            new SKSizeI(image.Width, image.Height));
    }

    static (byte[]?, SKSizeI) Frame(VideoClip video)
    {
        var info = MediaInfo.Read(video.Path);
        if (!info.HasVideo) return (null, default);
        // Drawn as in the project, so that upright video stands up. A little into the clip, as the very first frame is often black
        var clip = new VideoClip { Path = video.Path, Duration = video.SourceDuration, SourceDuration = video.SourceDuration, X = new(info.Width / 2.0), Y = new(info.Height / 2.0), Width = new(info.Width), Height = new(info.Height) };
        var project = new Project { Width = info.Width, Height = info.Height };
        project.Place(clip, TrackKind.Visual);
        float k = Math.Min(1, Math.Min((float)Widest / info.Width, (float)Highest / info.Height));
        using var library = new MediaLibrary();
        return (Draw(info.Width * k, info.Height * k, c =>
        {
            c.Scale(k);
            new Compositor(library).Render(c, project, video.In + Math.Min(1, video.Duration / 2));
        }), new SKSizeI(info.Width, info.Height));
    }

    static byte[] Draw(float width, float height, Action<SKCanvas> draw)
    {
        using var surface = SKSurface.Create(new SKImageInfo(Math.Max(1, (int)Math.Round(width)), Math.Max(1, (int)Math.Round(height)), SKColorType.Bgra8888, SKAlphaType.Premul));
        draw(surface.Canvas);
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 90);
        return data.ToArray();
    }

    static readonly string[] Names =
    [
        "System.ItemTypeText", "System.Title", "System.Author", "System.Copyright", "System.Comment", "System.Keywords",
        "System.Photo.DateTaken", "System.Photo.CameraManufacturer", "System.Photo.CameraModel", "System.Photo.LensModel", "System.Photo.ExposureTime", "System.Photo.FNumber",
        "System.Photo.ISOSpeed", "System.Photo.FocalLength", "System.GPS.LatitudeDecimal", "System.GPS.LongitudeDecimal",
        "System.Media.DateEncoded", "System.Video.FrameRate", "System.Music.Artist", "System.Music.AlbumTitle", "System.Audio.SampleRate", "System.Audio.ChannelCount",
    ];

    /// <summary>What Windows knows about the file, which is the same as Explorer shows.</summary>
    static async Task<Dictionary<string, object>> Properties(string path)
    {
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(path));
            return (await file.Properties.RetrievePropertiesAsync(Names)).Where(p => p.Value != null).ToDictionary(p => p.Key, p => p.Value);
        }
        catch (Exception) { return []; }        // some network drives don't take part in this
    }

    static List<(string, string)> About(Dictionary<string, object> known, DateTime? taken)
    {
        var all = new List<(string, string)>();
        string? Text(string name) => known.GetValueOrDefault(name) switch { string s => s.Trim(), string[] many => string.Join(", ", many), _ => null };
        double? Number(string name) => known.GetValueOrDefault(name) is IConvertible n and not string ? n.ToDouble(CultureInfo.InvariantCulture) : null;
        void Add(string label, string? value) { if (!string.IsNullOrWhiteSpace(value)) all.Add((label, value)); }

        Add("Title", Text("System.Title"));
        Add("Artist", Text("System.Music.Artist"));
        Add("Album", Text("System.Music.AlbumTitle"));
        Add("Taken", taken?.ToString("g"));
        string maker = Text("System.Photo.CameraManufacturer") ?? "", model = Text("System.Photo.CameraModel") ?? "";
        // Many cameras say who made them in both places
        Add("Camera", model.StartsWith(maker, StringComparison.OrdinalIgnoreCase) ? model : $"{maker} {model}".Trim());
        Add("Lens", Text("System.Photo.LensModel"));
        if (Number("System.Photo.ExposureTime") is > 0 and var s) Add("Shutter", s < 0.5 ? $"1/{1 / s:0} s" : $"{s:0.#} s");
        if (Number("System.Photo.FNumber") is > 0 and var f) Add("Aperture", $"f/{f:0.#}");
        if (Number("System.Photo.ISOSpeed") is > 0 and var iso) Add("ISO", $"{iso:0}");
        if (Number("System.Photo.FocalLength") is > 0 and var mm) Add("Focal length", $"{mm:0.#} mm");
        if (Number("System.GPS.LatitudeDecimal") is { } north && Number("System.GPS.LongitudeDecimal") is { } east)
            Add("Place", $"{Math.Abs(north):0.0000}° {(north < 0 ? "S" : "N")}, {Math.Abs(east):0.0000}° {(east < 0 ? "W" : "E")}");
        if (Number("System.Video.FrameRate") is > 0 and var rate) Add("Frames", $"{rate / 1000:0.##} a second");
        if (Number("System.Audio.SampleRate") is > 0 and var hz)
            Add("Sound", $"{hz / 1000:0.#} kHz" + (Number("System.Audio.ChannelCount") switch { 1 => ", mono", 2 => ", stereo", { } n => $", {n} channels", _ => "" }));
        Add("Author", Text("System.Author"));
        Add("Copyright", Text("System.Copyright"));
        Add("Keywords", Text("System.Keywords"));
        Add("Comment", Text("System.Comment"));
        return all;
    }
}
