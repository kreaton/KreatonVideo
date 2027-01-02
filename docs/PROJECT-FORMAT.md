# Kreaton Video project format

A project is a `.kvproj` file: UTF-8 text holding one JSON object. This document describes format version 2.

- [The basics](#the-basics)
- [Example](#example)
- [Project](#project), [Track](#track), [Clips](#clips)
- [Animated values](#animated-values), [Transitions](#transitions)
- [The mouse file](#the-mouse-file)
- [The file with keypresses](#the-file-with-keypresses)
- [Rules for programs that write projects](#rules-for-programs-that-write-projects)

## The basics

- **Media are not in the file.** Clips point to video, sound and picture files by their full path. Move or delete those and the clips are empty. To take a project to another PC, take the files along and correct the paths.
- **Names** are case-sensitive and written as shown here.
- **Times** are in seconds, as decimal numbers.
- **Positions and sizes** are in pixels of the finished picture. (0, 0) is the top left corner, and Y goes down.
- **Colours** are text: `#RRGGBB`, or `#AARRGGBB` with the opacity first. `#00000000` means none.
- **What is left out** gets the default value listed below. Only a clip's `type` is required.
- **What is not known** is skipped when a project is opened, and is gone once it is saved again.

## Example

A recording with the mouse, an arrow that is drawn on and bends, and the recorded sound:

```json
{
  "Format": 2,
  "Width": 1920,
  "Height": 1080,
  "Fps": 30,
  "Tracks": [
    {
      "Kind": "Visual",
      "Name": "Video 1",
      "Clips": [
        {
          "type": "video",
          "Name": "Recording",
          "Path": "C:\\Videos\\KreatonVideo\\2026-12-31 12.00.00\\screen.mp4",
          "CursorPath": "C:\\Videos\\KreatonVideo\\2026-12-31 12.00.00\\mouse.json",
          "In": 0,
          "SourceDuration": 20,
          "Start": 0,
          "Duration": 12,
          "X": { "Value": 960 },
          "Y": { "Value": 540 },
          "Width": { "Value": 1920 },
          "Height": { "Value": 1080 },
          "Cursor": { "Scale": 2, "Highlight": true },
          "TransitionIn": { "Kind": "Dissolve", "Duration": 0.7 }
        }
      ]
    },
    {
      "Kind": "Visual",
      "Name": "Video 2",
      "Clips": [
        {
          "type": "shape",
          "Name": "Arrow",
          "Kind": "Arrow",
          "Stroke": "#E53935",
          "Thickness": 8,
          "Start": 3,
          "Duration": 4,
          "X": { "Value": 800 },
          "Y": { "Value": 400 },
          "Width": { "Value": 420 },
          "Height": { "Value": 80 },
          "Curve1Y": { "Value": -0.25 },
          "Curve2Y": { "Value": -0.25 },
          "Draw": {
            "Value": 1,
            "Keys": [
              { "Time": 0, "Value": 0, "Easing": "Smooth" },
              { "Time": 1, "Value": 1, "Easing": "Smooth" }
            ]
          }
        }
      ]
    },
    {
      "Kind": "Audio",
      "Name": "Audio 1",
      "Clips": [
        {
          "type": "audio",
          "Name": "System sound",
          "Path": "C:\\Videos\\KreatonVideo\\2026-12-31 12.00.00\\system.wav",
          "SourceDuration": 20,
          "Start": 0,
          "Duration": 12,
          "Volume": 0.8,
          "FadeOut": 1
        }
      ]
    }
  ]
}
```

## Project

| Name | Default | Meaning |
|---|---|---|
| `Format` | 2 | Version of this format. A file with a higher number than the program knows is not opened |
| `Width`, `Height` | 1920, 1080 | Size of the picture. An odd size loses one pixel in an MP4 |
| `Fps` | 30 | Frames a second in the exported video |
| `Tracks` | none | List of [tracks](#track) |
| `Library` | none | The [clip list](#clip-list): all files of the project, also those on no track |

There is no length: a project ends with its last clip.

## Track

| Name | Default | Meaning |
|---|---|---|
| `Kind` | `Visual` | `Visual` for video, pictures and shapes, or `Audio` for sound |
| `Name` | empty | Shown at the left of the timeline |
| `Off` | false | Hides a visual track or mutes an audio track, also in the export |
| `Volume` | 1 | Multiplied with the volume of each clip. Only for audio tracks |
| `Clips` | none | List of [clips](#clips), ordered by `Start` |

Visual tracks are drawn in the order of the file, so **the last one is on top**. (The timeline lists the top one first.) Clips on the same track must not overlap.

## Clip list

`Library` holds the files that the program lists at the left. It may be left out: files that are used on the tracks are added to it when the project is opened.

| Name | Default | Meaning |
|---|---|---|
| `Name` | empty | Shown in the list |
| `Clips` | none | The [clips](#clips) the file becomes when it is put on the tracks, the main one first: a video with its sound, or a recording with all its sounds. `Start` is not used |

## Clips

`type` says what kind of clip it is: `video`, `image`, `shape` or `audio`. **It must be the first name in the clip.**

### All clips

| Name | Default | Meaning |
|---|---|---|
| `Id` | a new one | GUID, different for each clip |
| `Name` | empty | Shown on the timeline |
| `Start` | 0 | Where it begins in the project |
| `Duration` | 5 | How long it is |
| `TransitionIn`, `TransitionOut` | none | See [Transitions](#transitions) |

### Video, image and shape clips

These are [animated values](#animated-values).

| Name | Default | Meaning |
|---|---|---|
| `X`, `Y` | 0 | The **centre** of the clip |
| `Width`, `Height` | 100 | Size before it is turned |
| `Rotation` | 0 | Degrees clockwise around the centre |
| `Opacity` | 1 | 0 is invisible, 1 is solid |
| `Draw` | 1 | How much of a shape is drawn, from 0 to 1. Lines and outlines are traced, text is typed, a block arrow grows, and highlights and emoticons appear from the left. No effect on video, images and blur |

### Video and audio clips

| Name | Default | Meaning |
|---|---|---|
| `Path` | empty | Full path of the file. For video, only the picture is used: its sound is a separate audio clip with the same path |
| `In` | 0 | Where in the file the clip begins |
| `SourceDuration` | 0 | Length of the whole file. Needed: a video can't be shown past it |

### Video clips

| Name | Default | Meaning |
|---|---|---|
| `CursorPath` | null | Full path of [the mouse file](#the-mouse-file) of a recording |
| `Cursor` | see below | How the mouse is drawn |
| `KeysPath` | null | Full path of [the file with keypresses](#the-file-with-keypresses) of a recording |
| `Keys` | see below | How keypresses are shown |

`Cursor` holds:

| Name | Default | Meaning |
|---|---|---|
| `Visible` | true | Draw the mouse |
| `Scale` | 1.5 | Size, where 1 is as recorded |
| `Smooth` | true | Even out the movement, except around clicks |
| `ClickRings` | true | A growing ring at each click |
| `Highlight` | false | A coloured disc behind the pointer |
| `HideWhenIdle` | false | Fade out after two seconds without movement |
| `Color` | `#FFC107` | Colour of rings and highlight |

`Keys` holds how the keypresses are shown:

| Name | Default | Meaning |
|---|---|---|
| `Visible` | true | Show the keypresses |
| `Scale` | 1 | Size |
| `Position` | `Bottom` | `Bottom`, `BottomLeft`, `BottomRight`, `Top`, `TopLeft` or `TopRight` |
| `Seconds` | 1.5 | How long a key stays in view |
| `Color` | `#26282C` | Colour of the keys. The letters are white or black, whichever shows best |
| `Removed` | empty | The times (`T`) of keypresses that are left out |

### Image clips

Only `Path`: the full path of the picture.

### Shape clips

| Name | Default | Used by | Meaning |
|---|---|---|---|
| `Kind` | `Rectangle` | all | See the list below |
| `Stroke` | `#E53935` | all with a line | Colour of the line. The thin arrow has only this colour |
| `Fill` | `#00000000` | closed shapes, highlight | Colour of the inside |
| `Thickness` | 8 | all with a line | Width of the line; 0 for none. It lies inside the box |
| `CornerRadius` | 12 | rectangle, callout, highlight, blur | Rounding of the corners |
| `Shadow` | true | all but blur | Soft shadow below |
| `Text` | empty | text, callout, emoticon | The text, or the emoticon as Unicode characters |
| `FontSize` | 64 | text, callout | In pixels. Text is centred and wraps at the box |
| `TextColor` | `#FFFFFF` | text, callout | |
| `BlurAmount` | 14 | blur | Strength in pixels |
| `Curve1X`, `Curve1Y` | 0.3333, 0 | line, arrow | First bezier handle, [animated](#animated-values) |
| `Curve2X`, `Curve2Y` | 0.6667, 0 | line, arrow | Second bezier handle, [animated](#animated-values) |

The defaults are those of the format. Shapes added in the program start with colours and sizes of their own.

Kinds:

| `Kind` | |
|---|---|
| `Rectangle`, `Ellipse`, `Star` | Fill the box |
| `Line`, `Arrow` | Run from the middle of the box's left side to the middle of its right side. Use `Rotation` for other directions. The height limits the size of the arrow's head |
| `BlockArrow` | A full arrow pointing right |
| `Callout` | A speech balloon with its tail at the bottom left |
| `Text` | Text without a background |
| `Emoji` | An emoticon, as large as fits in the box |
| `Highlight` | A marker stroke; `Fill` should be see-through |
| `Blur` | Blurs what lies below it |

**Bezier curves.** A line or arrow is a cubic bezier curve. Its handles are measured in lengths of the line (`Width`), so the curve keeps its form when the line gets longer. X runs along the line, from 0 at its start to 1 at its end. Y goes to the side: down is positive before the line is turned. A line from the left to the right side of its box with handles (`Curve1X`, `Curve1Y`) = (0.25, -0.25) and (`Curve2X`, `Curve2Y`) = (0.75, -0.25) arches upwards. With both Y at 0, and X at a third and two thirds, it is straight.

### Audio clips

| Name | Default | Meaning |
|---|---|---|
| `Volume` | 1 | 0 is silent, 2 is twice as loud. Not used when there are keyframes |
| `VolumeKeys` | none | Keyframes for the volume, ordered by `Time`. They are the same as in an [animated value](#animated-values) |
| `FadeIn`, `FadeOut` | 0 | Length of the fade at the start and the end |

## Animated values

An animated value is an object:

| Name | Default | Meaning |
|---|---|---|
| `Value` | 0 | The value when there are no keyframes |
| `Keys` | none | Keyframes, ordered by `Time`. When there are any, `Value` is not used |

A keyframe:

| Name | Default | Meaning |
|---|---|---|
| `Time` | 0 | Seconds from the **start of the clip**, not of the project |
| `Value` | 0 | The value at that moment |
| `Easing` | `Smooth` | How it gets from here to the next keyframe |

Before the first keyframe the value is that of the first, and after the last one that of the last.

| `Easing` | |
|---|---|
| `Linear` | At a steady speed |
| `Smooth` | Starts and ends gently |
| `EaseIn` | Speeds up |
| `EaseOut` | Slows down |
| `Bounce` | Bounces when it arrives |
| `Hold` | Stays, then jumps at the next keyframe |

## Transitions

| Name | Default | Meaning |
|---|---|---|
| `Kind` | `None` | See below |
| `Duration` | 0.7 | Length in seconds, no more than that of the clip |

`TransitionIn` runs during the first seconds of its clip. When another clip ends right where this one starts, on the same track, it leads over from that clip, which goes on past its end as far as its file has more. A video that has no more stands still. Otherwise it leads in from nothing.

`TransitionOut` runs during the last seconds and leads to nothing. It isn't used when the clip that follows directly has a `TransitionIn`.

| `Kind` | |
|---|---|
| `None` | A plain cut |
| `Dissolve` | One picture fades into the other |
| `SlideLeft`, `SlideUp` | The new clip slides over the old one |
| `Push` | The new clip pushes the old one out to the left |
| `Wipe` | The new clip is uncovered from left to right |
| `Circle` | The new clip is uncovered by a growing circle |
| `Zoom` | One zooms away while the other zooms in |
| `FadeBlack`, `FadeWhite` | The old clip turns black or white in the first half, and the new one comes out of that colour in the second. Only the clips are coloured, not what is around them. New in version 2 |

Blur shapes always fade. For audio clips every kind but `None` is a crossfade; the program writes `Dissolve`.

## The mouse file

A recording is a folder with `screen.mp4` (without the mouse), `mouse.json`, and `system.wav` and `microphone.wav` when those were recorded. All of them start at the same moment.

`mouse.json` is a JSON object. Times are seconds from the start of the recording, and positions are pixels of the recorded picture.

| Name | Meaning |
|---|---|
| `Samples` | Where the mouse was, ordered by time: `T` (time), `X`, `Y` and `Shape`. Only changes are listed, so a gap means that the mouse was still |
| `Clicks` | Buttons that were pressed: `T`, `X`, `Y` and `Button` (1 left, 2 right, 3 middle) |
| `Shapes` | The pointers that were seen: `Png` (a PNG picture in Base64), and `HotX`, `HotY` (the pixel of the picture that points) |

`Shape` is a place in the list `Shapes`, counted from 0, or -1 when the mouse was hidden.

## The file with keypresses

`keys.json` is in the folder of a recording only when keypresses were recorded. It holds one list, `Presses`, ordered by time:

| Name | Meaning |
|---|---|
| `T` | Seconds from the start of the recording |
| `Keys` | The names of the keys, those held down first: `["Ctrl", "S"]`. For typed text it is the character |
| `Typed` | true for ordinary typing, and false for shortcuts and special keys |

`Text` is there for reading only.

## Rules for programs that write projects

1. Write `type` first in each clip.
2. Give each clip its own `Id`.
3. Order clips by `Start` and keyframes by `Time`, and don't let clips on a track overlap.
4. Put only audio clips on audio tracks, and only other clips on visual tracks.
5. Keep `In` + `Duration` within `SourceDuration`.
6. Escape the backslashes in paths: `C:\\Videos\\clip.mp4`.

When the format changes in a way that older programs can't read, `Format` goes up by one. New settings that older programs can safely skip don't change it.

| Version | New |
|---|---|
| 1 | The first one |
| 2 | The transitions `FadeBlack` and `FadeWhite` |
