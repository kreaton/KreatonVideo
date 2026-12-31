using SkiaSharp;

namespace KreatonVideo.Engine;

public static class Exporter
{
    /// <summary>Writes the project to an MP4 file. A cancelled or failed export leaves no file behind.</summary>
    public static async Task Export(Project project, string path, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        project = project.Clone();      // editing can go on meanwhile
        if (project.Duration <= 0) throw new InvalidOperationException("There is nothing to export yet.");
        await Mixer.Prepare(project).WaitAsync(cancel);
        string part = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, $"~{Guid.NewGuid():N}.mp4");
        try
        {
            await Task.Run(() => Write(project, part, progress, cancel), cancel);
            File.Move(part, path, true);
        }
        finally { if (File.Exists(part)) File.Delete(part); }
    }

    static void Write(Project project, string path, IProgress<double>? progress, CancellationToken cancel)
    {
        int width = project.Width & ~1, height = project.Height & ~1, fps = project.Fps;
        bool sound = project.Tracks.Any(t => t is { Kind: TrackKind.Audio, Off: false, Clips.Count: > 0 });
        int bitrate = (int)Math.Clamp((long)width * height * fps * 16 / 100, 2_000_000, 80_000_000);

        using var library = new MediaLibrary();
        using var writer = new Mp4Writer(path, width, height, fps, bitrate, sound);
        var compositor = new Compositor(library);
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);

        int frames = (int)Math.Ceiling(project.Duration * fps - 0.001);
        long audioFrame = 0;
        for (int i = 0; i < frames; i++)
        {
            cancel.ThrowIfCancellationRequested();
            double time = (double)i / fps;
            library.NextPass();
            library.Preload(project, time);
            compositor.Render(canvas, project, time);
            canvas.Flush();
            if (library.Errors.Count > 0)
                throw new IOException(string.Join("\n", library.Errors.Select(e => $"{Path.GetFileName(e.Key)}: {e.Value}")));
            writer.WriteVideo(bitmap.GetPixels(), bitmap.RowBytes, time, 1.0 / fps);

            if (sound)
            {
                long until = (long)(i + 1) * AudioData.Rate / fps;
                int count = (int)(until - audioFrame) * 2;
                var mix = new float[count];
                Mixer.Mix(project, audioFrame, mix);
                var pcm = new short[count];
                for (int k = 0; k < count; k++) pcm[k] = (short)Math.Round(mix[k] * 32767);
                writer.WriteAudio(pcm, count, (double)audioFrame / AudioData.Rate);
                audioFrame = until;
            }
            progress?.Report((i + 1.0) / frames);
        }
        writer.Finish();
    }
}
