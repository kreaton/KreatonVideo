using KreatonVideo.Engine;
using Xunit;

namespace KreatonVideo.Tests;

public class ModelTests
{
    /// <summary>Gives every setting that can be written another value than it has by itself, all the way down.</summary>
    static void ChangeAll(object o)
    {
        foreach (var p in o.GetType().GetProperties().Where(p => p is { CanRead: true, CanWrite: true } && !p.IsDefined(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute), false)))
            switch (p.GetValue(o))
            {
                case int n: p.SetValue(o, n + 2); break;
                case double d: p.SetValue(o, d + 0.123456789); break;
                case bool b: p.SetValue(o, !b); break;
                case Enum: p.SetValue(o, Enum.GetValues(p.PropertyType).GetValue(1)); break;
                case string s: p.SetValue(o, s + "æ"); break;
                case null when p.PropertyType == typeof(string): p.SetValue(o, "x"); break;
                case List<Keyframe> keys: keys.Add(new Keyframe { Time = 0.1, Value = 2, Easing = Easing.Bounce }); break;
                case List<double> numbers: numbers.Add(1.5); break;
                case Guid or null or System.Collections.IEnumerable: break;
                case var inner: ChangeAll(inner); break;
            }
    }

    [Fact]
    public void Snapshots_hold_everything_and_share_what_stays_the_same()
    {
        var p = new Project();
        Clip[] clips = [new VideoClip(), new ImageClip(), new ShapeClip(), new AudioClip()];
        foreach (var c in clips)
        {
            ChangeAll(c);
            var track = p.AddTrack(c is AudioClip ? TrackKind.Audio : TrackKind.Visual);
            track.Add(c);
            ChangeAll(track);
        }
        ChangeAll(p);
        p.Library.Add(new LibraryItem { Name = "file", Clips = [new VideoClip { Path = "a.mp4" }] });
        var snapshots = new Snapshots();
        var one = snapshots.Take(p);
        string before = p.ToJson();
        Assert.Equal(before, one.ToJson());
        Assert.Empty(one.AllClips.Intersect(p.AllClips));

        // Only what changes is copied, and the earlier snapshot stays as it was
        clips[2].Name = "other";
        p.Tracks[0].Off = !p.Tracks[0].Off;
        var two = snapshots.Take(p);
        Assert.Equal(p.ToJson(), two.ToJson());
        Assert.Equal(before, one.ToJson());
        Assert.Equal([true, true, false, true], one.AllClips.Zip(two.AllClips, ReferenceEquals));
        Assert.Same(one.Library[0], two.Library[0]);

        // Going back gives objects that can be changed without touching the snapshot, and goes on sharing with it
        var back = snapshots.Restore(one);
        Assert.Equal(before, back.ToJson());
        Assert.Empty(back.AllClips.Intersect(one.AllClips));
        ((VideoClip)back.AllClips.First()).Cursor.Scale = 9;
        var three = snapshots.Take(back);
        Assert.Equal(back.ToJson(), three.ToJson());
        Assert.Equal(before, one.ToJson());
        Assert.Equal([false, true, true, true], one.AllClips.Zip(three.AllClips, ReferenceEquals));
    }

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
    public void Ordinary_typing_is_left_out_of_shortcuts()
    {
        static string? Short(int key, HeldKeys held = HeldKeys.None) => KeyRecorder.Describe(key, held, KeyCapture.Shortcuts, 0)?.Text;
        Assert.Equal("Ctrl+S", Short('S', HeldKeys.Ctrl));
        Assert.Equal("Win+Shift+S", Short('S', HeldKeys.Shift | HeldKeys.Win));
        Assert.Equal("Ctrl+Space", Short(' ', HeldKeys.Ctrl));
        Assert.Equal("Enter", Short(0x0D));
        Assert.Equal("Shift+Tab", Short(0x09, HeldKeys.Shift));
        Assert.Equal("F5", Short(0x74));
        Assert.Null(Short('A'));
        Assert.Null(Short('A', HeldKeys.Shift));
        Assert.Null(Short(' '));
        Assert.Null(Short('2', HeldKeys.AltGr));            // @ on many keyboards
        Assert.Null(Short('Q', HeldKeys.AltGr | HeldKeys.Shift));
        Assert.Null(Short(0x65));                           // number pad
        Assert.Null(Short(0x65, HeldKeys.Alt));             // a character by its number
        Assert.Null(Short(0x10, HeldKeys.Shift));           // Shift itself
        Assert.Null(Short(0xA2, HeldKeys.Ctrl));
        Assert.Null(KeyRecorder.Describe('S', HeldKeys.Ctrl, KeyCapture.None, 0));
        var typed = KeyRecorder.Describe('A', HeldKeys.Shift, KeyCapture.Everything, 3)!;
        Assert.True(typed.Typed);
        Assert.Equal(("A", 3.0), (typed.Text.ToUpperInvariant(), typed.T));
    }

    [Fact]
    public void Keypresses_are_grouped_removed_and_erased()
    {
        var track = new KeyTrack { Presses = [new(1, ["h"], true), new(1.2, ["i"], true), new(1.5, ["Ctrl", "Z"], false), new(1.8, ["Ctrl", "Z"], false), new(9, ["Ctrl", "Z"], false)] };
        var keys = new KeySettings();
        Assert.Equal(["hi", "Ctrl+Z ×2", "Ctrl+Z"], track.Groups(keys).Select(g => g.Text));
        Assert.Equal(["Ctrl+Z"], track.Groups(keys, 5).Select(g => g.Text));
        keys.Removed.AddRange([1, 1.2, 1.8]);
        Assert.Equal(["Ctrl+Z", "Ctrl+Z"], track.Groups(keys).Select(g => g.Text));
        string path = Path.GetTempFileName();
        try
        {
            track.Save(path);
            KeyTrack.Erase(path, keys);
            Assert.Equal([1.5, 9], KeyTrack.Load(path).Presses.Select(p => p.T));
            Assert.DoesNotContain("\"h\"", File.ReadAllText(path));
        }
        finally { File.Delete(path); }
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
        var names = new[] { typeof(Project), typeof(LibraryItem), typeof(Track), typeof(Transition), typeof(Animated), typeof(Keyframe), typeof(CursorSettings), typeof(KeySettings), typeof(KeyTrack), typeof(KeyPress), typeof(VideoClip), typeof(ImageClip), typeof(ShapeClip), typeof(AudioClip), typeof(CursorTrack), typeof(CursorSample), typeof(CursorClick), typeof(CursorShape) }
            .SelectMany(t => t.GetProperties()).Where(x => !x.IsDefined(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute), true) && x.CanWrite).Select(x => x.Name)
            .Concat(new[] { typeof(ShapeKind), typeof(TransitionKind), typeof(TrackKind), typeof(Easing), typeof(KeyPosition) }.SelectMany(Enum.GetNames)).Distinct();
        Assert.All(names, n => Assert.Contains($"`{n}`", text));
    }

    [Fact]
    public void Pasted_clips_keep_their_distance_and_tracks()
    {
        var p = new Project();
        Track low = p.AddTrack(TrackKind.Visual), sound = p.AddTrack(TrackKind.Audio), high = p.AddTrack(TrackKind.Visual);
        var video = new VideoClip { Name = "clip-5", Start = 2, Duration = 3, SourceDuration = 9 };
        var music = new AudioClip { Name = "music", Start = 3, Duration = 4, SourceDuration = 9 };
        music.Level.SetKey(1, 0.5);
        var next = new VideoClip { Name = "clip-5", Start = 5, Duration = 1, SourceDuration = 9 };
        low.Add(video); low.Add(next); sound.Add(music);
        var copied = new CopiedClips(p, [next, music, video]);
        Assert.Equal(3, copied.Count);

        var a = copied.Paste(p, 10);
        Assert.Equal([(10.0, "clip-5-1"), (13.0, "clip-5-2"), (11.0, "music-1")], a.Select(c => (c.Start, c.Name)));
        Assert.Equal([low, low, sound], a.Select(p.TrackOf));
        Assert.Equal(6, p.AllClips.Select(c => c.Id).Distinct().Count());
        Assert.Equal(0.5, ((AudioClip)a[2]).VolumeKeys.Single().Value);

        // On top of what is there: the next track above, and a new one for the sound
        var b = copied.Paste(p, 10);
        Assert.Equal([high, high, p.Tracks[3]], b.Select(p.TrackOf));
        Assert.Equal(["clip-5-3", "clip-5-4", "music-2"], b.Select(c => c.Name));
        Assert.Equal(TrackKind.Audio, p.Tracks[3].Kind);

        // A copy of a copy goes on with the same numbers, and the first free one is taken
        p.TrackOf(a[2])!.Clips.Remove(a[2]);
        Assert.Equal("music-1", new CopiedClips(p, [b[2]]).Paste(p, 30).Single().Name);

        var other = new Project();
        Assert.Equal([0.0, 3, 1], copied.Paste(other, 0).Select(c => c.Start));
        Assert.Equal([TrackKind.Visual, TrackKind.Audio], other.Tracks.Select(t => t.Kind));
    }

    [Fact]
    public void Clip_list_knows_the_files_on_the_tracks_and_puts_them_where_there_is_room()
    {
        // From an older file: a video that was cut in two and zoomed, with its sound
        var p = new Project();
        p.Place(new VideoClip { Name = "a", Path = @"C:\x\a.mp4", In = 2, Duration = 3, SourceDuration = 9, CursorPath = "c.json", Width = new(1920), Height = new(1080) }, TrackKind.Visual);
        p.Place(new VideoClip { Name = "a", Path = @"C:\X\A.mp4", In = 5, Start = 3, Duration = 1, SourceDuration = 9 }, TrackKind.Visual);
        p.Place(new AudioClip { Name = "a", Path = @"C:\x\a.mp4", Duration = 4, SourceDuration = 9 }, TrackKind.Audio);
        p.Place(ShapeClip.Create(ShapeKind.Star, p, 0), TrackKind.Visual);
        p.CompleteLibrary();
        p.CompleteLibrary();
        var item = Assert.Single(p.Library);
        Assert.Equal(("a", 2, 9.0, "c.json"), (item.Name, item.Clips.Count, item.Main.Duration, ((VideoClip)item.Main).CursorPath));
        Assert.True(item.IsUsed(p));
        Assert.Equal(p.ToJson(), Project.FromJson(p.ToJson()).ToJson());

        Track low = p.Tracks[0], sound = p.Tracks[1];
        // In the middle of what is there it goes right behind it, together with its sound
        var added = Importer.Add(p, item, 3.5, low);
        Assert.Equal((4.0, low), (added.Start, p.TrackOf(added)));
        Assert.Equal(4, sound.Clips[1].Start);
        // On the sound track, the sound decides, and the picture finds a place of its own
        added = Importer.Add(p, item, 20, sound);
        Assert.Equal((20, 20), (added.Start, sound.Clips[2].Start));
        // No track: a new one when none has room
        int before = p.Tracks.Count;
        (p.Width, p.Height) = (640, 360);
        added = Importer.Add(p, item, 1);
        Assert.Equal((1, 640.0, 320.0), (added.Start, ((VisualClip)added).Width.Value, ((VisualClip)added).X.Value));
        Assert.Equal(before + 2, p.Tracks.Count);
    }
}
