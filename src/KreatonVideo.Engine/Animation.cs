using System.Text.Json.Serialization;

namespace KreatonVideo.Engine;

public enum Easing { Linear, Smooth, EaseIn, EaseOut, Bounce, Hold }

public sealed class Keyframe
{
    /// <summary>Seconds from the start of the clip.</summary>
    public double Time { get; set; }
    public double Value { get; set; }
    /// <summary>How the value travels from this keyframe to the next one.</summary>
    public Easing Easing { get; set; } = Easing.Smooth;
}

/// <summary>A number that is either constant or changes over time through keyframes.</summary>
public sealed class Animated
{
    public const double SameTime = 0.001;

    public double Value { get; set; }
    public List<Keyframe> Keys { get; set; } = [];

    [JsonIgnore] public bool IsAnimated => Keys.Count > 0;

    public Animated() { }
    public Animated(double value) => Value = value;

    public double At(double time)
    {
        if (Keys.Count == 0) return Value;
        if (time <= Keys[0].Time) return Keys[0].Value;
        for (int i = 1; i < Keys.Count; i++)
        {
            if (time >= Keys[i].Time) continue;
            Keyframe a = Keys[i - 1], b = Keys[i];
            double p = (time - a.Time) / (b.Time - a.Time);
            return a.Value + (b.Value - a.Value) * Ease(a.Easing, p);
        }
        return Keys[^1].Value;
    }

    /// <summary>Changes the value at a time: moves the constant, or sets a keyframe when the value is animated.</summary>
    public void Set(double time, double value)
    {
        if (IsAnimated) SetKey(time, value);
        else Value = value;
    }

    public void SetKey(double time, double value, Easing easing = Easing.Smooth)
    {
        var existing = Keys.Find(k => Math.Abs(k.Time - time) < SameTime);
        if (existing != null) { existing.Value = value; return; }
        Keys.Add(new Keyframe { Time = time, Value = value, Easing = easing });
        Keys.Sort((a, b) => a.Time.CompareTo(b.Time));
    }

    public void RemoveKey(double time)
    {
        double last = At(time);
        Keys.RemoveAll(k => Math.Abs(k.Time - time) < SameTime);
        if (Keys.Count == 0) Value = last;
    }

    /// <summary>Moves the keyframes when the start of the clip moves within its content, keeping what is seen in place.</summary>
    public void Shift(double seconds)
    {
        foreach (var k in Keys) k.Time += seconds;
    }

    public static double Ease(Easing easing, double p) => easing switch
    {
        Easing.Linear => p,
        Easing.Smooth => p * p * (3 - 2 * p),
        Easing.EaseIn => p * p * p,
        Easing.EaseOut => 1 - Math.Pow(1 - p, 3),
        Easing.Bounce => Bounce(p),
        _ => 0,
    };

    static double Bounce(double p)
    {
        const double n = 7.5625, d = 2.75;
        if (p < 1 / d) return n * p * p;
        if (p < 2 / d) return n * (p -= 1.5 / d) * p + 0.75;
        if (p < 2.5 / d) return n * (p -= 2.25 / d) * p + 0.9375;
        return n * (p -= 2.625 / d) * p + 0.984375;
    }
}
