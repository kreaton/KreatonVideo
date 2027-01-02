using System.Runtime.InteropServices;
using SkiaSharp;
using Vortice.MediaFoundation;

namespace KreatonVideo.Engine;

public static class Mf
{
    static readonly Lazy<bool> Started = new(() => { MediaFactory.MFStartup(false).CheckError(); return true; });
    public static void Start() => _ = Started.Value;

    public static readonly Guid Duration = new("6c990d33-bb8e-477a-8598-0d5d96fcd88a");
    public const double Ticks = 10_000_000;
    public static ulong Pack(int high, int low) => (ulong)(uint)high << 32 | (uint)low;
}

public sealed record MediaInfo(double Duration, int Width, int Height, bool HasAudio)
{
    public bool HasVideo => Width > 0;

    public static MediaInfo Read(string path)
    {
        Mf.Start();
        using var reader = MediaFactory.MFCreateSourceReaderFromURL(path, null);
        double duration = Convert.ToDouble(reader.GetPresentationAttribute(SourceReaderIndex.MediaSource, Mf.Duration).Value) / Mf.Ticks;
        int w = 0, h = 0;
        bool audio = false;
        try
        {
            using var type = reader.GetNativeMediaType(SourceReaderIndex.FirstVideoStream, 0);
            ulong size = type.GetUInt64(MediaTypeAttributeKeys.FrameSize);
            (w, h) = ((int)(size >> 32), (int)(size & 0xffffffff));
            // Phones store upright video lying down, with a note to turn it
            if (type.GetUInt32(MediaTypeAttributeKeys.VideoRotation, out uint rotation).Success && rotation is 90 or 270) (w, h) = (h, w);
        }
        catch (SharpGen.Runtime.SharpGenException) { /* no video stream */ }
        try
        {
            using var type = reader.GetNativeMediaType(SourceReaderIndex.FirstAudioStream, 0);
            audio = true;
        }
        catch (SharpGen.Runtime.SharpGenException) { /* no audio stream */ }
        return new MediaInfo(duration, w, h, audio);
    }
}

/// <summary>Decodes a video file and finds the frame shown at any moment. Goes by the time stamps, so uneven frame rates are fine.</summary>
public sealed class VideoReader : IDisposable
{
    readonly IMFSourceReader _reader;
    IMFSample? _current, _next;
    double _currentTime, _nextTime;
    bool _ended;
    SKImage? _image;
    double _imageTime = -1;
    readonly double _duration;

    public string Path { get; }
    public int Width { get; private set; }
    public int Height { get; private set; }
    public int Rotation { get; private set; }
    int _stride;

    public double Position => _current == null ? 0 : _currentTime;

    public VideoReader(string path)
    {
        Mf.Start();
        Path = path;
        using var attributes = MediaFactory.MFCreateAttributes(2);
        attributes.Set(SourceReaderAttributeKeys.EnableAdvancedVideoProcessing, 1u);
        _reader = MediaFactory.MFCreateSourceReaderFromURL(path, attributes);
        _duration = Convert.ToDouble(_reader.GetPresentationAttribute(SourceReaderIndex.MediaSource, Mf.Duration).Value) / Mf.Ticks;
        _reader.SetStreamSelection(SourceReaderIndex.AllStreams, false);
        _reader.SetStreamSelection(SourceReaderIndex.FirstVideoStream, true);
        using var type = MediaFactory.MFCreateMediaType();
        type.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
        type.Set(MediaTypeAttributeKeys.Subtype, VideoFormatGuids.Rgb32);
        _reader.SetCurrentMediaType(SourceReaderIndex.FirstVideoStream, type);
        KeepFrameTimes();
        ReadFormat();
    }

    static readonly Guid DisableFrameRateConversion = new("2c0afa19-7a97-4d5a-9ee8-16d4fc518d8c");     // MF_XVP_DISABLE_FRC

    /// <summary>Without this, the conversion to RGB also evens out the frame rate of videos from phones, so that frames go missing or come early.</summary>
    void KeepFrameTimes()
    {
        using var ex = _reader.QueryInterface<IMFSourceReaderEx>();
        for (int i = 0; ; i++)
        {
            IMFTransform? transform;
            Guid category;
            try { ex.GetTransformForStream((int)SourceReaderIndex.FirstVideoStream, i, out category, out transform); }
            catch (SharpGen.Runtime.SharpGenException) { return; }
            if (transform == null || transform.NativePointer == 0) return;      // that was the last one
            using (transform)
            {
                if (category != TransformCategoryGuids.VideoProcessor) continue;
                using var attributes = transform.Attributes;
                attributes.Set(DisableFrameRateConversion, 1u);
            }
        }
    }

    void ReadFormat()
    {
        using var type = _reader.GetCurrentMediaType(SourceReaderIndex.FirstVideoStream);
        ulong size = type.GetUInt64(MediaTypeAttributeKeys.FrameSize);
        Width = (int)(size >> 32);
        Height = (int)(size & 0xffffffff);
        _stride = type.GetUInt32(MediaTypeAttributeKeys.DefaultStride, out uint stride).Success ? (int)stride : Width * 4;
        Rotation = type.GetUInt32(MediaTypeAttributeKeys.VideoRotation, out uint rotation).Success ? (int)rotation : 0;
    }

    IMFSample? Read(out double time)
    {
        while (true)
        {
            var sample = _reader.ReadSample(SourceReaderIndex.FirstVideoStream, SourceReaderControlFlag.None, out _, out SourceReaderFlag flags, out long ticks);
            time = ticks / Mf.Ticks;
            if ((flags & SourceReaderFlag.CurrentMediaTypeChanged) != 0) ReadFormat();
            if ((flags & (SourceReaderFlag.EndOfStream | SourceReaderFlag.Error)) != 0) { sample?.Dispose(); return null; }
            if (sample != null && sample.NativePointer != 0) return sample;
        }
    }

    void Seek(double time)
    {
        _current?.Dispose(); _next?.Dispose();
        _current = _next = null;
        _ended = false;
        _reader.SetCurrentPosition((long)(Math.Clamp(time, 0, Math.Max(0, _duration - 0.01)) * Mf.Ticks));
        _current = Read(out _currentTime);
        if (_current == null) { _ended = true; return; }
        _next = Read(out _nextTime);
        _ended = _next == null;
    }

    /// <summary>The frame shown at a time. The image stays valid until the next call.</summary>
    public SKImage? FrameAt(double time)
    {
        time += 0.0005;     // stored time stamps are rounded
        if (_current == null || time < _currentTime || !_ended && time > _nextTime + 1.5) Seek(time);
        // Seeking right to the end can give nothing at all
        for (double back = 0.2; _current == null && back < 10; back *= 2) Seek(Math.Min(time, _duration) - back);
        while (!_ended && time >= _nextTime)
        {
            _current?.Dispose();
            (_current, _currentTime) = (_next, _nextTime);
            _next = Read(out _nextTime);
            _ended = _next == null;
        }
        if (_current == null) return null;
        if (_image != null && _imageTime == _currentTime) return _image;
        _image?.Dispose();
        _image = ToImage(_current);
        _imageTime = _currentTime;
        return _image;
    }

    SKImage ToImage(IMFSample sample)
    {
        using var buffer = sample.ConvertToContiguousBuffer();
        buffer.Lock(out nint data, out _, out int length);
        try
        {
            int stride = Math.Abs(_stride);
            if (length < stride * Height) throw new InvalidDataException("The video frame is smaller than expected.");
            var info = new SKImageInfo(Width, Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
            if (_stride > 0 && Rotation == 0) return SKImage.FromPixelCopy(info, data, stride);

            using var raw = SKImage.FromPixels(info, data, stride);
            bool turned = Rotation is 90 or 270;
            using var surface = SKSurface.Create(new SKImageInfo(turned ? Height : Width, turned ? Width : Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
            var c = surface.Canvas;
            c.Translate(surface.Canvas.DeviceClipBounds.Width / 2f, surface.Canvas.DeviceClipBounds.Height / 2f);
            c.RotateDegrees(Rotation);
            if (_stride < 0) c.Scale(1, -1);
            c.DrawImage(raw, -Width / 2f, -Height / 2f);
            c.Flush();
            return surface.Snapshot();
        }
        finally { buffer.Unlock(); }
    }

    public void Dispose()
    {
        _image?.Dispose(); _current?.Dispose(); _next?.Dispose(); _reader.Dispose();
    }
}

/// <summary>Keeps the open files of a project. For use from one thread.</summary>
/// <param name="largestImage">Pictures with a longer side than this are replaced by a smaller copy, which is much quicker to draw.</param>
public sealed class MediaLibrary(int largestImage = int.MaxValue) : IFrameSource, IDisposable
{
    sealed class Slot { public required Task<VideoReader?> Reader; public required string Path; public long Used; }

    readonly Dictionary<Guid, Slot> _slots = [];
    readonly Dictionary<string, SKImage?> _images = [];
    readonly Dictionary<string, CursorTrack?> _cursors = [];
    readonly Dictionary<string, KeyTrack?> _keys = [];
    long _pass;

    /// <summary>Files that could not be read, with the reason.</summary>
    public Dictionary<string, string> Errors { get; } = [];

    /// <summary>Call before drawing each moment.</summary>
    public void NextPass()
    {
        _pass++;
        while (_slots.Count > 8)
        {
            var (id, slot) = _slots.MinBy(s => s.Value.Used);
            if (slot.Used >= _pass - 1) break;
            _slots.Remove(id);
            slot.Reader.ContinueWith(t => t.Result?.Dispose());
        }
    }

    Slot Open(VideoClip clip, double time)
    {
        if (_slots.TryGetValue(clip.Id, out var slot) && slot.Path == clip.Path) return slot;
        // After a cut, the next part usually goes on in the same file: take over the decoder that is already there
        foreach (var (id, other) in _slots)
        {
            if (other.Path != clip.Path || other.Used >= _pass || !other.Reader.IsCompleted) continue;
            if (other.Reader.Result is not { } r || Math.Abs(r.Position - time) > 0.3) continue;
            _slots.Remove(id);
            return _slots[clip.Id] = other;
        }
        string path = clip.Path;
        return _slots[clip.Id] = new Slot
        {
            Path = path,
            Used = _pass,
            Reader = Task.Run(() =>
            {
                try
                {
                    var reader = new VideoReader(path);
                    reader.FrameAt(time);
                    return reader;
                }
                catch (Exception e)
                {
                    lock (Errors) Errors[path] = e.Message;
                    return null;
                }
            }),
        };
    }

    /// <summary>Opens the videos that begin within the next second, so playback doesn't stop at a cut.</summary>
    public void Preload(Project project, double time)
    {
        foreach (var clip in project.AllClips.OfType<VideoClip>())
        {
            if (clip.Start <= time || clip.Start > time + 1 || _slots.ContainsKey(clip.Id)) continue;
            bool continues = project.TrackOf(clip)?.Before(clip) is VideoClip b && b.Path == clip.Path && Math.Abs(b.In + b.Duration - clip.In) < 0.3;
            if (!continues || clip.TransitionIn.Active) Open(clip, clip.In).Used = _pass;
        }
    }

    public SKImage? VideoFrame(VideoClip clip, double sourceTime)
    {
        var slot = Open(clip, sourceTime);
        slot.Used = _pass;
        return slot.Reader.GetAwaiter().GetResult()?.FrameAt(sourceTime);
    }

    public SKImage? Image(string path)
    {
        if (_images.TryGetValue(path, out var image)) return image;
        try { image = Smaller(SKImage.FromEncodedData(path)); }
        catch (Exception e) { lock (Errors) Errors[path] = e.Message; }
        return _images[path] = image;
    }

    SKImage? Smaller(SKImage? image)
    {
        if (image == null || Math.Max(image.Width, image.Height) <= largestImage) return image;
        using (image)
        {
            float k = (float)largestImage / Math.Max(image.Width, image.Height);
            var size = new SKSizeI(Math.Max(1, (int)Math.Round(image.Width * k)), Math.Max(1, (int)Math.Round(image.Height * k)));
            using var surface = SKSurface.Create(new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
            surface.Canvas.DrawImage(image, new SKRect(0, 0, size.Width, size.Height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            return surface.Snapshot();
        }
    }

    public CursorTrack? Cursor(string path)
    {
        if (_cursors.TryGetValue(path, out var cursor)) return cursor;
        try { cursor = CursorTrack.Load(path); }
        catch (Exception e) { lock (Errors) Errors[path] = e.Message; }
        return _cursors[path] = cursor;
    }

    public KeyTrack? Keys(string path)
    {
        if (_keys.TryGetValue(path, out var keys)) return keys;
        try { keys = KeyTrack.Load(path); }
        catch (Exception e) { lock (Errors) Errors[path] = e.Message; }
        return _keys[path] = keys;
    }

    public void Dispose()
    {
        foreach (var slot in _slots.Values) slot.Reader.GetAwaiter().GetResult()?.Dispose();
        foreach (var image in _images.Values) image?.Dispose();
        _slots.Clear(); _images.Clear();
    }
}

/// <summary>Writes an MP4 file with H.264 video and, when wanted, AAC sound.</summary>
public sealed class Mp4Writer : IDisposable
{
    readonly IMFSinkWriter _writer;
    readonly int _video, _audio = -1;
    readonly int _width, _height;
    /// <summary>True when the graphics card encodes the video, and false when Windows does.</summary>
    public bool Hardware { get; }
    public const int SampleRate = 48000;

    public Mp4Writer(string path, int width, int height, int fps, int bitrate, bool audio, int rotation = 0)
    {
        Mf.Start();
        if ((width | height) % 2 != 0) throw new ArgumentException("The size of an MP4 video must be even.");
        (_width, _height) = (width, height);
        if (!SoftwareOnly)
        {
            try
            {
                (_writer, _video, _audio) = Create(path, width, height, fps, bitrate, audio, rotation, hardware: true);
                if (Hardware = UsesHardware(_writer)) return;
                _writer.Dispose();
            }
            catch (SharpGen.Runtime.SharpGenException) { /* hardware encoders turn down some sizes; the one in Windows takes them */ }
        }
        (_writer, _video, _audio) = Create(path, width, height, fps, bitrate, audio, rotation, hardware: false);
    }

    /// <summary>Does as a PC without a hardware encoder. For tests, and for graphics drivers that make bad videos.</summary>
    public static bool SoftwareOnly { get; set; } = Environment.GetEnvironmentVariable("KREATONVIDEO_SOFTWARE_ENCODER") == "1";

    /// <summary>Hardware can be asked for, but Windows takes its own encoder without a word when there is none.</summary>
    static bool UsesHardware(IMFSinkWriter writer)
    {
        using var ex = writer.QueryInterface<IMFSinkWriterEx>();
        for (int i = 0; ; i++)
        {
            IMFTransform? transform;
            Guid category;
            try { ex.GetTransformForStream(0, i, out category, out transform); }
            catch (SharpGen.Runtime.SharpGenException) { return false; }
            if (transform == null || transform.NativePointer == 0) return false;        // that was the last one
            using (transform)
            {
                if (category != TransformCategoryGuids.VideoEncoder) continue;
                using var attributes = transform.Attributes;
                return attributes.GetUInt32(TransformAttributeKeys.TransformAsync, out uint own).Success && own != 0;     // hardware ones always are
            }
        }
    }

    static (IMFSinkWriter, int, int) Create(string path, int width, int height, int fps, int bitrate, bool audio, int rotation, bool hardware)
    {
        using var attributes = MediaFactory.MFCreateAttributes(2);
        attributes.Set(SinkWriterAttributeKeys.ReadwriteEnableHardwareTransforms, hardware ? 1u : 0u);
        var writer = MediaFactory.MFCreateSinkWriterFromURL(path, null, attributes);
        try
        {
            using var h264 = VideoType(VideoFormatGuids.H264, width, height, fps);
            h264.Set(MediaTypeAttributeKeys.AvgBitrate, (uint)bitrate);
            h264.Set(MediaTypeAttributeKeys.Mpeg2Profile, 100u);                    // High
            h264.Set(MediaTypeAttributeKeys.MaxKeyframeSpacing, (uint)fps);          // one a second keeps scrubbing quick
            h264.Set(MediaTypeAttributeKeys.VideoNominalRange, 2u);                  // 16-235
            h264.Set(MediaTypeAttributeKeys.YuvMatrix, 1u);                          // BT.709
            h264.Set(MediaTypeAttributeKeys.VideoPrimaries, 2u);                     // BT.709
            h264.Set(MediaTypeAttributeKeys.TransferFunction, 5u);                   // BT.709
            if (rotation != 0) h264.Set(MediaTypeAttributeKeys.VideoRotation, (uint)rotation);
            int video = writer.AddStream(h264);
            // A hardware encoder is given the pictures as they are. The one in Windows needs help: it reads small pictures
            // with other colours than it says in the file, and its B-frames make all frames come out one frame late
            using var input = VideoType(hardware ? VideoFormatGuids.Rgb32 : VideoFormatGuids.NV12, width, height, fps);
            input.Set(MediaTypeAttributeKeys.DefaultStride, (uint)(hardware ? width * 4 : width));       // positive: top row first
            using var encoder = hardware ? null : MediaFactory.MFCreateAttributes(1);
            encoder?.Set(BFrames, 0u);
            writer.SetInputMediaType(video, input, encoder);

            int sound = -1;
            if (audio)
            {
                using var aac = AudioType(AudioFormatGuids.Aac);
                aac.Set(MediaTypeAttributeKeys.AudioAvgBytesPerSecond, 24000u);
                sound = writer.AddStream(aac);
                using var pcm = AudioType(AudioFormatGuids.Pcm);
                pcm.Set(MediaTypeAttributeKeys.AudioBlockAlignment, 4u);
                pcm.Set(MediaTypeAttributeKeys.AudioAvgBytesPerSecond, SampleRate * 4u);
                writer.SetInputMediaType(sound, pcm, null);
            }
            writer.BeginWriting();
            return (writer, video, sound);
        }
        catch { writer.Dispose(); throw; }
    }

    static readonly Guid BFrames = new("8d390aac-dc5c-4200-b57f-814d04babab2");     // CODECAPI_AVEncMPVDefaultBPictureCount

    static IMFMediaType VideoType(Guid subtype, int width, int height, int fps)
    {
        var type = MediaFactory.MFCreateMediaType();
        type.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
        type.Set(MediaTypeAttributeKeys.Subtype, subtype);
        type.Set(MediaTypeAttributeKeys.FrameSize, Mf.Pack(width, height));
        type.Set(MediaTypeAttributeKeys.FrameRate, Mf.Pack(fps, 1));
        type.Set(MediaTypeAttributeKeys.PixelAspectRatio, Mf.Pack(1, 1));
        type.Set(MediaTypeAttributeKeys.InterlaceMode, 2u);
        return type;
    }

    static IMFMediaType AudioType(Guid subtype)
    {
        var type = MediaFactory.MFCreateMediaType();
        type.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Audio);
        type.Set(MediaTypeAttributeKeys.Subtype, subtype);
        type.Set(MediaTypeAttributeKeys.AudioBitsPerSample, 16u);
        type.Set(MediaTypeAttributeKeys.AudioSamplesPerSecond, (uint)SampleRate);
        type.Set(MediaTypeAttributeKeys.AudioNumChannels, 2u);
        return type;
    }

    /// <summary>Adds a picture of 32-bit BGRA pixels.</summary>
    public unsafe void WriteVideo(nint pixels, int stride, double time, double duration)
    {
        int row = _width * 4;
        Write(_video, Hardware ? row * _height : _width * _height * 3 / 2, time, duration, target =>
        {
            if (!Hardware) { ToNv12(pixels, stride, target, _width, _height); return; }
            for (int y = 0; y < _height; y++)
                Buffer.MemoryCopy((byte*)pixels + (long)y * stride, (byte*)target + (long)y * row, row, row);
        });
    }

    /// <summary>
    /// Turns BGRA into what encoders work with: brightness for every pixel, and colour for every two by two, in BT.709 from 16 to 235.
    /// </summary>
    static unsafe void ToNv12(nint pixels, int stride, nint target, int width, int height) => Parallel.For(0, height / 2, pair =>
    {
        byte* top = (byte*)pixels + (long)pair * 2 * stride, bottom = top + stride;
        byte* light = (byte*)target + (long)pair * 2 * width, below = light + width;
        byte* colour = (byte*)target + (long)width * height + (long)pair * width;
        static byte Light(byte* p) => (byte)((p[2] * 11966 + p[1] * 40254 + p[0] * 4064 + (16 << 16) + 32768) >> 16);
        for (int x = 0; x < width; x += 2, top += 8, bottom += 8)
        {
            light[x] = Light(top); light[x + 1] = Light(top + 4);
            below[x] = Light(bottom); below[x + 1] = Light(bottom + 4);
            int b = top[0] + top[4] + bottom[0] + bottom[4], g = top[1] + top[5] + bottom[1] + bottom[5], r = top[2] + top[6] + bottom[2] + bottom[6];
            colour[x] = (byte)((b * 28785 - r * 6596 - g * 22189 + (128 << 18) + 131072) >> 18);
            colour[x + 1] = (byte)((r * 28785 - g * 26145 - b * 2640 + (128 << 18) + 131072) >> 18);
        }
    });

    /// <summary>Adds 48 kHz stereo sound.</summary>
    public void WriteAudio(short[] samples, int count, double time) =>
        Write(_audio, count * 2, time, count / 2.0 / SampleRate, target => Marshal.Copy(samples, 0, target, count));

    void Write(int stream, int bytes, double time, double duration, Action<nint> fill)
    {
        using var buffer = MediaFactory.MFCreateMemoryBuffer(bytes);
        buffer.Lock(out nint data, out _, out _);
        try { fill(data); }
        finally { buffer.Unlock(); }
        buffer.CurrentLength = bytes;
        using var sample = MediaFactory.MFCreateSample();
        sample.AddBuffer(buffer);
        sample.SampleTime = (long)Math.Round(time * Mf.Ticks);
        sample.SampleDuration = (long)Math.Round(duration * Mf.Ticks);
        _writer.WriteSample(stream, sample);
    }

    /// <summary>Completes the file. Without this it cannot be played.</summary>
    public void Finish() => _writer.Finalize();
    public void Dispose() => _writer.Dispose();
}
