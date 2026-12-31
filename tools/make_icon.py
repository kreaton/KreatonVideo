"""Draws the Kreaton Video icon: a white filmstrip on green. Writes src/KreatonVideo/Assets/app.ico (every Windows size),
app-256.png beside it and tools/app-512.png. Needs Python with Pillow:  python tools/make_icon.py"""
from pathlib import Path
from PIL import Image, ImageDraw

S = 1024  # the drawing is made on this size and scaled down
ROOT = Path(__file__).resolve().parent.parent
DARK, BRIGHT, FILM = (13, 74, 42), (46, 170, 88), (255, 255, 255)


def draw(holes):
    """Fewer and larger holes keep the small sizes clear."""
    ground = Image.new("RGBA", (S, S))
    d = ImageDraw.Draw(ground)
    for i in range(2 * S):  # from dark at the top left to bright at the bottom right
        t = i / (2 * S)
        d.line([(i, 0), (0, i)], fill=tuple(round(a + (b - a) * t) for a, b in zip(DARK, BRIGHT)) + (255,), width=2)
    plate = Image.new("L", (S, S), 0)
    ImageDraw.Draw(plate).rounded_rectangle((32, 32, S - 32, S - 32), radius=200, fill=255)

    # The strip, with its frames and holes cut out so that the green shows through
    strip = Image.new("L", (S, S), 0)
    d = ImageDraw.Draw(strip)
    left, top = (212, 152) if holes > 3 else (160, 112)
    right, bottom = S - left, S - top
    d.rounded_rectangle((left, top, right, bottom), radius=44, fill=255)
    side = 136 if holes > 3 else 176
    gap, mid = 40 if holes > 3 else 64, S / 2
    for y1, y2 in ((top + gap, mid - gap / 2), (mid + gap / 2, bottom - gap)):
        d.rounded_rectangle((left + side, y1, right - side, y2), radius=22, fill=0)
    pitch = (bottom - top) / holes
    w, h = side * 0.5, pitch * 0.5
    for i in range(holes):
        y = top + pitch * (i + 0.5)
        for x in (left + side / 2, right - side / 2):
            d.rounded_rectangle((x - w / 2, y - h / 2, x + w / 2, y + h / 2), radius=16, fill=0)

    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    img.paste(ground, (0, 0), plate)
    img.paste(Image.new("RGBA", (S, S), FILM + (255,)), (0, 0), strip)
    return img


if __name__ == "__main__":
    large, small = draw(6), draw(3)
    assets = ROOT / "src" / "KreatonVideo" / "Assets"
    large.resize((512, 512), Image.LANCZOS).save(ROOT / "tools" / "app-512.png")
    large.resize((256, 256), Image.LANCZOS).save(assets / "app-256.png")
    sizes = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]
    frames = [(small if n <= 32 else large).resize((n, n), Image.LANCZOS) for n in sizes]
    frames[-1].save(assets / "app.ico", sizes=[(n, n) for n in sizes], append_images=frames[:-1])
    print("Wrote app.ico, app-256.png and tools/app-512.png")
