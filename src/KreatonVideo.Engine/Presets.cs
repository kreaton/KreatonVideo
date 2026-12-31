namespace KreatonVideo.Engine;

public enum AnimationPreset { FadeIn, FadeOut, DrawOn, PopIn, SlideInLeft, SlideInBottom, Pulse, Spin, DropIn }

/// <summary>Ready-made animations. They only write ordinary keyframes, so they can be adjusted afterwards.</summary>
public static class Presets
{
    public static void Apply(VisualClip c, AnimationPreset preset, Project project, double at)
    {
        double len = Math.Min(0.6, c.Duration / 2);
        void In(Animated p, double from, Easing easing = Easing.EaseOut)
        {
            double to = p.At(len);
            p.Keys.RemoveAll(k => k.Time < len);
            p.SetKey(0, from, easing);
            p.Keys[0].Easing = easing;
            p.SetKey(len, to);
        }

        switch (preset)
        {
            case AnimationPreset.FadeIn: In(c.Opacity, 0, Easing.Linear); break;
            case AnimationPreset.FadeOut:
                double from = c.Opacity.At(c.Duration - len);
                c.Opacity.Keys.RemoveAll(k => k.Time > c.Duration - len);
                c.Opacity.SetKey(c.Duration - len, from, Easing.Linear);
                c.Opacity.SetKey(c.Duration, 0);
                break;
            case AnimationPreset.DrawOn:
                len = Math.Min(1, c.Duration / 2);
                In(c.Draw, 0, Easing.Smooth);
                break;
            case AnimationPreset.PopIn:
                In(c.Width, 0); In(c.Height, 0); In(c.Opacity, 0, Easing.Linear);
                break;
            case AnimationPreset.SlideInLeft: In(c.X, -c.Width.At(len) / 2 - 20); break;
            case AnimationPreset.SlideInBottom: In(c.Y, project.Height + c.Height.At(len) / 2 + 20); break;
            case AnimationPreset.DropIn: In(c.Y, -c.Height.At(len) / 2 - 20, Easing.Bounce); break;
            case AnimationPreset.Pulse:
                double t = Math.Clamp(at, 0, Math.Max(0, c.Duration - 0.6));
                foreach (var p in new[] { c.Width, c.Height })
                {
                    double v = p.At(t), after = p.At(t + 0.6);
                    p.Keys.RemoveAll(k => k.Time > t && k.Time < t + 0.6);
                    p.SetKey(t, v); p.SetKey(t + 0.3, v * 1.2); p.SetKey(t + 0.6, after);
                }
                break;
            case AnimationPreset.Spin:
                double s = Math.Clamp(at, 0, Math.Max(0, c.Duration - 1));
                double angle = c.Rotation.At(s);
                c.Rotation.Keys.RemoveAll(k => k.Time > s);
                c.Rotation.SetKey(s, angle); c.Rotation.SetKey(Math.Min(s + 1, c.Duration), angle + 360);
                break;
        }
    }
}
