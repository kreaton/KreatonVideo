using KreatonVideo.Engine;
using Xunit;

namespace KreatonVideo.Tests;

public class ModelTests
{
    [Fact]
    public void Animated_value_moves_between_keyframes_and_holds_outside()
    {
        var a = new Animated(5);
        Assert.Equal(5, a.At(3));
        a.SetKey(1, 10, Easing.Linear);
        a.SetKey(3, 20, Easing.Linear);
        Assert.Equal(10, a.At(0));
        Assert.Equal(15, a.At(2), 6);
        Assert.Equal(20, a.At(9));
    }

    [Theory]
    [InlineData(Easing.Linear)] [InlineData(Easing.Smooth)] [InlineData(Easing.EaseIn)] [InlineData(Easing.EaseOut)] [InlineData(Easing.Bounce)]
    public void Easing_starts_at_0_and_ends_at_1(Easing e)
    {
        Assert.Equal(0, Animated.Ease(e, 0), 6);
        Assert.Equal(1, Animated.Ease(e, 1), 6);
    }

    [Fact]
    public void Splitting_keeps_the_animation_and_the_content_in_place()
    {
        var p = new Project();
        var clip = new VideoClip { Start = 2, Duration = 6, In = 1, SourceDuration = 20 };
        clip.X.SetKey(0, 0, Easing.Linear);
        clip.X.SetKey(6, 600, Easing.Linear);
        p.Place(clip, TrackKind.Visual);
        var second = (VideoClip)p.Split(clip, 5)!;
        Assert.Equal((2, 3, 5, 3), (clip.Start, clip.Duration, second.Start, second.Duration));
        Assert.Equal(4, second.In);
        Assert.Equal(400, second.X.At(1), 6);
        Assert.Same(clip, p.Tracks[0].Before(second));
    }

    [Fact]
    public void Project_survives_saving()
    {
        var p = new Project();
        var arrow = ShapeClip.Create(ShapeKind.Arrow, p, 1);
        Presets.Apply(arrow, AnimationPreset.DrawOn, p, 0);
        arrow.TransitionIn = new Transition { Kind = TransitionKind.Wipe, Duration = 0.4 };
        p.Place(arrow, TrackKind.Visual);
        p.Place(new AudioClip { Path = "a.wav", SourceDuration = 3, Duration = 3 }, TrackKind.Audio);
        var q = Project.FromJson(p.ToJson());
        Assert.Equal(p.ToJson(), q.ToJson());
        Assert.Equal(0, ((ShapeClip)q.Tracks[0].Clips[0]).Draw.At(0));
    }

    [Fact]
    public void Shapes_go_above_videos_and_overlaps_get_a_track_of_their_own()
    {
        var p = new Project();
        p.Place(ShapeClip.Create(ShapeKind.Star, p, 0), TrackKind.Visual);
        p.Place(new VideoClip { Duration = 9 }, TrackKind.Visual);
        var track = p.Place(ShapeClip.Create(ShapeKind.Star, p, 20), TrackKind.Visual);
        Assert.Same(p.Tracks[^1], track);
        Assert.Equal(3, p.Tracks.Count);
        Assert.Same(track, p.Place(ShapeClip.Create(ShapeKind.Star, p, 30), TrackKind.Visual));
    }

    [Fact]
    public void Cursor_smoothing_is_exact_at_clicks()
    {
        var c = new CursorTrack();
        for (int i = 0; i < 100; i++) c.Samples.Add(new(i * 0.01, i % 4 < 2 ? 100 : 110, 50, -1));
        c.Clicks.Add(new(0.5, 110, 50, 1));
        Assert.Equal(110, c.SmoothAt(0.5)!.X, 1);
        Assert.Equal(105, c.SmoothAt(0.2)!.X, 0.8);
    }

    [Fact]
    public void Cursor_at_rest_stays_put_until_it_moves_again()
    {
        var c = new CursorTrack { Samples = [new(0, 0, 0, -1), new(5, 100, 0, -1)] };
        Assert.Equal(0, c.At(4)!.X);
        Assert.Equal(100, c.At(5)!.X);
    }

    [Fact]
    public void Files_from_before_curves_give_straight_lines()
    {
        var p = Project.FromJson("""{ "Tracks": [ { "Kind": "Visual", "Clips": [ { "type": "shape", "Kind": "Line", "Width": { "Value": 300, "Keys": [] } } ] } ] }""");
        var line = Assert.IsType<ShapeClip>(p.Tracks[0].Clips[0]);
        Assert.False(line.IsCurved);
        Assert.Equal(2, Project.FromJson(Project.FromJson("""{ "Format": 1 }""").ToJson()).Format);
        Assert.Contains("newer", Assert.Throws<InvalidDataException>(() => Project.FromJson("""{ "Format": 3, "Tracks": "something else" }""")).Message);
    }

    [Fact]
    public void Bend_is_animated_and_survives_a_split_and_can_be_straightened()
    {
        var p = new Project();
        var line = ShapeClip.Create(ShapeKind.Line, p, 0);
        line.SetKeyframe(0);
        line.SetCurve(2, 0.25, -0.4, 0.75, -0.4);
        Assert.True(line.IsCurved);
        Assert.Equal(-0.15, line.CurveMiddle(1).Y, 6);
        p.Place(line, TrackKind.Visual);
        var second = (ShapeClip)p.Split(line, 1)!;
        Assert.Equal(-0.15, second.CurveMiddle(0).Y, 6);
        second.Straighten();
        Assert.False(second.IsCurved);
    }

    [Fact]
    public void Example_in_the_format_document_can_be_opened()
    {
        string root = typeof(ModelTests).Assembly.GetCustomAttributes(false).OfType<System.Reflection.AssemblyMetadataAttribute>().First(a => a.Key == "Root").Value!;
        string text = File.ReadAllText(Path.Combine(root, "docs", "PROJECT-FORMAT.md"));
        int from = text.IndexOf("```json", StringComparison.Ordinal) + 7;
        var p = Project.FromJson(text[from..text.IndexOf("```", from, StringComparison.Ordinal)]);
        Assert.Equal(["video", "shape", "audio"], p.AllClips.Select(c => c switch { VideoClip => "video", ShapeClip => "shape", _ => "audio" }));
        // Every setting there is has to be described
        var names = new[] { typeof(Project), typeof(Track), typeof(Transition), typeof(Animated), typeof(Keyframe), typeof(CursorSettings), typeof(VideoClip), typeof(ImageClip), typeof(ShapeClip), typeof(AudioClip), typeof(CursorTrack), typeof(CursorSample), typeof(CursorClick), typeof(CursorShape) }
            .SelectMany(t => t.GetProperties()).Where(x => !x.IsDefined(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute), true) && x.CanWrite).Select(x => x.Name)
            .Concat(new[] { typeof(ShapeKind), typeof(TransitionKind), typeof(TrackKind), typeof(Easing) }.SelectMany(Enum.GetNames)).Distinct();
        Assert.All(names, n => Assert.Contains($"`{n}`", text));
    }
}
