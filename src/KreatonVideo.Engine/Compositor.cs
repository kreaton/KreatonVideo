using SkiaSharp;

namespace KreatonVideo.Engine;

/// <summary>Supplies the pictures of video and image files.</summary>
public interface IFrameSource
{
    /// <summary>The picture shown at a time in the file, or null when there is none. Owned by the source.</summary>
    SKImage? VideoFrame(VideoClip clip, double sourceTime);
    SKImage? Image(string path);
    CursorTrack? Cursor(string path);
    KeyTrack? Keys(string path);
}

/// <summary>Draws one moment of a project. The preview and the export both use this, so they look the same.</summary>
public sealed class Compositor(IFrameSource source)
{
    /// <summary>Smaller copies of the picture are only needed, and only worth their time, below half size.</summary>
    static SKSamplingOptions SamplingFor(SKCanvas canvas, float drawn, float original) =>
        canvas.TotalMatrix.MapRadius(drawn) < original * 0.49f ? new(SKFilterMode.Linear, SKMipmapMode.Linear) : new(SKFilterMode.Linear);

    SKSize _size;

    /// <summary>Draws in project coordinates; the caller scales the canvas when it wants another size.</summary>
    public void Render(SKCanvas canvas, Project project, double time)
    {
        _size = new SKSize(project.Width, project.Height);
        canvas.Clear(SKColors.Black);
        canvas.Save();
        canvas.ClipRect(new SKRect(0, 0, project.Width, project.Height));
        foreach (var track in project.Tracks)
            if (track.Kind == TrackKind.Visual && !track.Off) RenderTrack(canvas, project, track, time);
        canvas.Restore();
    }

    void RenderTrack(SKCanvas canvas, Project project, Track track, double time)
    {
        if (track.At(time) is not VisualClip clip) return;
        var before = track.Before(clip) as VisualClip;
        double sinceStart = time - clip.Start, untilEnd = clip.End - time;

        var tin = clip.TransitionIn;
        double inLength = Math.Min(tin.Duration, clip.Duration);
        if (tin.Active && sinceStart < inLength)
        {
            RenderTransition(canvas, project, before, clip, tin.Kind, Animated.Ease(Easing.Smooth, sinceStart / inLength), time);
            return;
        }

        var tout = clip.TransitionOut;
        double outLength = Math.Min(tout.Duration, clip.Duration);
        if (tout.Active && untilEnd < outLength && track.After(clip)?.TransitionIn.Active != true)
        {
            RenderTransition(canvas, project, clip, null, tout.Kind, Animated.Ease(Easing.Smooth, 1 - untilEnd / outLength), time);
            return;
        }
        RenderClip(canvas, clip, time, 1);
    }

    void RenderTransition(SKCanvas canvas, Project project, VisualClip? from, VisualClip? to, TransitionKind kind, double progress, double time)
    {
        float w = project.Width, h = project.Height, p = (float)progress;

        // A blur works on what lies below it, which a separate layer would hide: it always fades
        if (from is ShapeClip { Kind: ShapeKind.Blur } || to is ShapeClip { Kind: ShapeKind.Blur })
        {
            if (from != null) RenderClip(canvas, from, time, 1 - p);
            if (to != null) RenderClip(canvas, to, time, p);
            return;
        }

        if (kind == TransitionKind.Dissolve)
        {
            // Adding the two weighted pictures keeps the brightness; drawing one over the other would dip to the background
            canvas.SaveLayer();
            Layer(canvas, from, time, 1 - p, SKBlendMode.SrcOver);
            Layer(canvas, to, time, p, SKBlendMode.Plus);
            canvas.Restore();
            return;
        }

        void Shifted(VisualClip? clip, float dx, float dy)
        {
            if (clip == null) return;
            canvas.Save();
            canvas.Translate(dx, dy);
            RenderClip(canvas, clip, time, 1);
            canvas.Restore();
        }

        void Clipped(VisualClip? clip, SKPath path, SKClipOperation op)
        {
            if (clip == null) return;
            canvas.Save();
            canvas.ClipPath(path, op, true);
            RenderClip(canvas, clip, time, 1);
            canvas.Restore();
        }

        switch (kind)
        {
            case TransitionKind.FadeBlack:
            case TransitionKind.FadeWhite:
            {
                // The old clip takes on the colour in the first half, and the new one comes out of it in the second.
                // Only the clip itself is coloured, so what lies around it on lower tracks stays
                bool old = to == null || from != null && p < 0.5f;
                float colour = from == null ? 1 - p : to == null ? p : 1 - Math.Abs(2 * p - 1);
                canvas.SaveLayer();
                RenderClip(canvas, (old ? from : to)!, time, 1);
                canvas.DrawColor((kind == TransitionKind.FadeBlack ? SKColors.Black : SKColors.White).WithAlpha((byte)Math.Round(colour * 255)), SKBlendMode.SrcATop);
                canvas.Restore();
                break;
            }
            case TransitionKind.SlideLeft:
                // The new clip slides over the old one; without a new clip the old one slides away
                Shifted(from, to == null ? -w * p : 0, 0);
                Shifted(to, w * (1 - p), 0);
                break;
            case TransitionKind.SlideUp:
                Shifted(from, 0, to == null ? -h * p : 0);
                Shifted(to, 0, h * (1 - p));
                break;
            case TransitionKind.Push:
                Shifted(from, -w * p, 0);
                Shifted(to, w * (1 - p), 0);
                break;
            case TransitionKind.Wipe:
                using (var path = new SKPath())
                {
                    path.AddRect(new SKRect(0, 0, w * p, h));
                    Clipped(from, path, SKClipOperation.Difference);
                    Clipped(to, path, SKClipOperation.Intersect);
                }
                break;
            case TransitionKind.Circle:
                using (var path = new SKPath())
                {
                    path.AddCircle(w / 2, h / 2, MathF.Sqrt(w * w + h * h) / 2 * p);
                    Clipped(from, path, SKClipOperation.Difference);
                    Clipped(to, path, SKClipOperation.Intersect);
                }
                break;
            case TransitionKind.Zoom:
                canvas.SaveLayer();
                canvas.Save();
                canvas.Scale(1 + p * 0.5f, 1 + p * 0.5f, w / 2, h / 2);
                Layer(canvas, from, time, 1 - p, SKBlendMode.SrcOver);
                canvas.Restore();
                canvas.Save();
                canvas.Scale(0.6f + 0.4f * p, 0.6f + 0.4f * p, w / 2, h / 2);
                Layer(canvas, to, time, p, SKBlendMode.Plus);
                canvas.Restore();
                canvas.Restore();
                break;
        }
    }

    void Layer(SKCanvas canvas, VisualClip? clip, double time, float opacity, SKBlendMode mode)
    {
        if (clip == null || opacity <= 0) return;
        using var paint = new SKPaint { Color = SKColors.White.WithAlpha((byte)Math.Round(opacity * 255)), BlendMode = mode };
        canvas.SaveLayer(paint);
        RenderClip(canvas, clip, time, 1);
        canvas.Restore();
    }

    void RenderClip(SKCanvas canvas, VisualClip clip, double time, float extraOpacity)
    {
        double local = time - clip.Start;
        float w = (float)clip.Width.At(local), h = (float)clip.Height.At(local);
        float opacity = (float)Math.Clamp(clip.Opacity.At(local), 0, 1) * extraOpacity;
        if (opacity <= 0 || w <= 0 || h <= 0) return;

        canvas.Save();
        canvas.Translate((float)clip.X.At(local), (float)clip.Y.At(local));
        canvas.RotateDegrees((float)clip.Rotation.At(local));
        var bounds = new SKRect(-w / 2, -h / 2, w / 2, h / 2);

        switch (clip)
        {
            case ShapeClip { Kind: ShapeKind.Blur } blur:
                // The backdrop is what has been drawn so far, blurred within the shape
                canvas.ClipRoundRect(new SKRoundRect(bounds, (float)blur.CornerRadius), SKClipOperation.Intersect, true);
                using (var filter = SKImageFilter.CreateBlur((float)blur.BlurAmount, (float)blur.BlurAmount, SKShaderTileMode.Clamp))
                using (var paint = new SKPaint { Color = SKColors.White.WithAlpha((byte)(opacity * 255)) })
                {
                    canvas.SaveLayer(new SKCanvasSaveLayerRec { Bounds = bounds, Backdrop = filter, Paint = paint });
                    canvas.Restore();
                }
                break;
            case ShapeClip shape:
                if (opacity < 1) SaveOpacity(canvas, opacity);
                ShapePainter.Draw(canvas, shape, bounds, (float)Math.Clamp(clip.Draw.At(local), 0, 1), local);
                if (opacity < 1) canvas.Restore();
                break;
            case ImageClip image:
                if (source.Image(image.Path) is { } still) DrawPicture(canvas, still, bounds, opacity);
                break;
            case VideoClip video:
                double t = Math.Clamp(video.In + local, 0, Math.Max(0, video.SourceDuration));
                if (source.VideoFrame(video, t) is not { } frame) break;
                if (opacity < 1) SaveOpacity(canvas, opacity);
                DrawPicture(canvas, frame, bounds, 1);
                if (video.CursorPath != null && video.Cursor.Visible && source.Cursor(video.CursorPath) is { } mouse)
                    DrawCursor(canvas, mouse, video.Cursor, t, bounds, frame.Width, frame.Height);
                if (video.KeysPath != null && video.Keys.Visible && source.Keys(video.KeysPath) is { } keys)
                {
                    // In the part of the clip that can be seen, so that zooming in doesn't push the keys out of the picture
                    var seen = bounds;
                    if (clip.Rotation.At(local) == 0) seen.Intersect(SKRect.Create(-(float)clip.X.At(local), -(float)clip.Y.At(local), _size.Width, _size.Height));
                    KeyPainter.Draw(canvas, keys, video.Keys, t, seen);
                }
                if (opacity < 1) canvas.Restore();
                break;
        }
        canvas.Restore();
    }

    static void SaveOpacity(SKCanvas canvas, float opacity)
    {
        using var paint = new SKPaint { Color = SKColors.White.WithAlpha((byte)Math.Round(opacity * 255)) };
        canvas.SaveLayer(paint);
    }

    static void DrawPicture(SKCanvas canvas, SKImage image, SKRect bounds, float opacity)
    {
        using var paint = new SKPaint { Color = SKColors.White.WithAlpha((byte)Math.Round(opacity * 255)) };
        canvas.DrawImage(image, bounds, SamplingFor(canvas, bounds.Width, image.Width), paint);
    }

    static void DrawCursor(SKCanvas canvas, CursorTrack mouse, CursorSettings settings, double t, SKRect bounds, int width, int height)
    {
        if ((settings.Smooth ? mouse.SmoothAt(t) : mouse.At(t)) is not { } at) return;
        float activity = settings.HideWhenIdle ? (float)mouse.Activity(t) : 1;
        SKColor color = SKColor.TryParse(settings.Color, out var c) ? c : SKColors.Gold;

        canvas.Save();
        canvas.ClipRect(bounds);
        canvas.Translate(bounds.Left, bounds.Top);
        canvas.Scale(bounds.Width / width, bounds.Height / height);
        float size = (float)settings.Scale;

        if (settings.Highlight && activity > 0)
        {
            using var glow = new SKPaint { Color = color.WithAlpha((byte)(90 * activity)), IsAntialias = true };
            canvas.DrawCircle(at.X, at.Y, 26 * size, glow);
        }
        if (settings.ClickRings)
        {
            foreach (var click in mouse.Clicks)
            {
                double age = t - click.T;
                if (age < 0 || age > 0.5) continue;
                float p = (float)(age / 0.5);
                using var ring = new SKPaint
                {
                    Color = color.WithAlpha((byte)(255 * (1 - p))), IsAntialias = true,
                    Style = SKPaintStyle.Stroke, StrokeWidth = 5 * size * (1 - p) + 1,
                };
                canvas.DrawCircle(click.X, click.Y, (6 + 30 * (float)Animated.Ease(Easing.EaseOut, p)) * size, ring);
            }
        }
        if (activity > 0 && mouse.Image(at.Shape) is { } image)
        {
            var shape = mouse.Shapes[at.Shape];
            using var paint = new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * activity)) };
            canvas.DrawImage(image, SKRect.Create(at.X - shape.HotX * size, at.Y - shape.HotY * size, image.Width * size, image.Height * size), SamplingFor(canvas, size, 1), paint);
        }
        canvas.Restore();
    }
}
