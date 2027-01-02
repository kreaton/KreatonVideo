using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using KreatonVideo.Engine;
using SkiaSharp;

namespace KreatonVideo;

/// <summary>Draws the preview on a thread of its own, so the window stays quick. Only the newest request counts.</summary>
sealed class PreviewRenderer : IDisposable
{
    sealed record Request(Project Project, double Time, int Width, int Height);

    /// <summary>As wide as most previews at most, so that it can be drawn without making it smaller once more for each frame. The export uses the whole picture.</summary>
    const int LargestImage = 1920;

    readonly AutoResetEvent _wake = new(false);
    readonly SemaphoreSlim _shown = new(1);
    readonly WriteableBitmap?[] _bitmaps = new WriteableBitmap?[2];
    readonly Thread _thread;
    Request? _request;
    volatile bool _stop;
    int _next;

    public event Action<Bitmap>? Ready;
    public event Action<string>? Failed;

    public PreviewRenderer()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "Preview" };
        _thread.Start();
    }

    public void Show(Project project, double time, int width, int height)
    {
        Interlocked.Exchange(ref _request, new Request(project, time, Math.Max(16, width), Math.Max(16, height)));
        _wake.Set();
    }

    void Run()
    {
        using var library = new MediaLibrary(LargestImage);
        var compositor = new Compositor(library);
        SKBitmap? picture = null;
        string? lastError = null;
        while (true)
        {
            _wake.WaitOne();
            if (_stop) break;
            if (Interlocked.Exchange(ref _request, null) is not { } r) continue;
            try
            {
                if (picture == null || picture.Width != r.Width || picture.Height != r.Height)
                {
                    picture?.Dispose();
                    picture = new SKBitmap(new SKImageInfo(r.Width, r.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
                }
                using (var canvas = new SKCanvas(picture))
                {
                    canvas.Scale((float)r.Width / r.Project.Width, (float)r.Height / r.Project.Height);
                    library.NextPass();
                    library.Preload(r.Project, r.Time);
                    compositor.Render(canvas, r.Project, r.Time);
                }
                Publish(picture);
                string? error = null;
                lock (library.Errors)
                    if (library.Errors.Count > 0) error = string.Join("; ", library.Errors.Select(e => $"{Path.GetFileName(e.Key)}: {e.Value}"));
                if (error != null && error != lastError) Dispatcher.UIThread.Post(() => Failed?.Invoke(error));
                lastError = error;
            }
            catch (Exception e)
            {
                if (e.Message != lastError) Dispatcher.UIThread.Post(() => Failed?.Invoke(e.Message));
                lastError = e.Message;
            }
        }
        picture?.Dispose();
    }

    unsafe void Publish(SKBitmap picture)
    {
        // Waits until the last picture has been handed over, so that one that is in use is not written to
        _shown.Wait(500);
        _next ^= 1;
        var target = _bitmaps[_next];
        if (target == null || target.PixelSize.Width != picture.Width || target.PixelSize.Height != picture.Height)
            target = _bitmaps[_next] = new WriteableBitmap(new PixelSize(picture.Width, picture.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using (var locked = target.Lock())
            for (int y = 0; y < picture.Height; y++)
                Buffer.MemoryCopy((byte*)picture.GetPixels() + (long)y * picture.RowBytes, (byte*)locked.Address + (long)y * locked.RowBytes, locked.RowBytes, picture.Width * 4);
        Dispatcher.UIThread.Post(() =>
        {
            Ready?.Invoke(target);
            if (_shown.CurrentCount == 0) _shown.Release();
        }, DispatcherPriority.Render);
    }

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
        _thread.Join(1000);
    }
}
