"""Generate multi-resolution dusk-coast application & tray icons (#405).

Large frames (48, 64, 128, 256 px) render the dusk-bay coastal tram + clock scene
matching PRD #377 (暮蓝金霞 · 开往小屋的列车).
Small frames (16, 24, 32 px) render a dedicated simplified pearl clock dial +
twilight indigo frame + coral base silhouette (never downscaled from large art)
for crisp legibility at 100% / 125% / 150% / 200% on both light and dark bars.
"""

from __future__ import annotations

import io
import math
import struct
from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter

LARGE_SIZES = (48, 64, 128, 256)
SMALL_SIZES = (16, 24, 32)
ALL_SIZES = SMALL_SIZES + LARGE_SIZES


def _lerp(a: float, b: float, t: float) -> float:
    return a + (b - a) * t


def _lerp_rgb(c1: tuple[int, int, int], c2: tuple[int, int, int], t: float) -> tuple[int, int, int]:
    t = max(0.0, min(1.0, t))
    return (
        int(round(_lerp(c1[0], c2[0], t))),
        int(round(_lerp(c1[1], c2[1], t))),
        int(round(_lerp(c1[2], c2[2], t))),
    )


def _rounded_mask(width: int, height: int, box: tuple[float, float, float, float], radius: float) -> Image.Image:
    mask = Image.new("L", (width, height), 0)
    ImageDraw.Draw(mask).rounded_rectangle(box, radius=radius, fill=255)
    return mask


def _draw_four_point_star(
    draw: ImageDraw.ImageDraw,
    cx: float,
    cy: float,
    rx: float,
    ry: float,
    fill: tuple[int, int, int, int],
) -> None:
    inner_x = rx * 0.28
    inner_y = ry * 0.28
    pts = [
        (cx, cy - ry),
        (cx + inner_x, cy - inner_y),
        (cx + rx, cy),
        (cx + inner_x, cy + inner_y),
        (cx, cy + ry),
        (cx - inner_x, cy + inner_y),
        (cx - rx, cy),
        (cx - inner_x, cy - inner_y),
    ]
    draw.polygon(pts, fill=fill)


def _draw_clock_hands(
    draw: ImageDraw.ImageDraw,
    cx: float,
    cy: float,
    minute_len: float,
    hour_len: float,
    width: float,
    hub_radius: float,
    minute_color: tuple[int, int, int, int],
    hour_color: tuple[int, int, int, int],
    hub_color: tuple[int, int, int, int],
    hour_deg_clockwise: float = 122.0,
) -> None:
    half_w = width / 2.0
    # Minute hand straight up (12 o'clock)
    draw.rounded_rectangle(
        (cx - half_w, cy - minute_len, cx + half_w, cy + half_w * 0.6),
        radius=half_w * 0.6,
        fill=minute_color,
    )

    # Hour hand (~4 o'clock) drawn as a crisp rotated polygon with rounded endcap
    rad = math.radians(hour_deg_clockwise - 90.0)
    dx = math.cos(rad)
    dy = math.sin(rad)
    nx = -dy
    ny = dx
    hx = cx + dx * hour_len
    hy = cy + dy * hour_len
    draw.polygon(
        [
            (cx + nx * half_w, cy + ny * half_w),
            (hx + nx * half_w, hy + ny * half_w),
            (hx - nx * half_w, hy - ny * half_w),
            (cx - nx * half_w, cy - ny * half_w),
        ],
        fill=hour_color,
    )
    draw.ellipse((hx - half_w, hy - half_w, hx + half_w, hy + half_w), fill=hour_color)

    # Center hub
    draw.ellipse((cx - hub_radius, cy - hub_radius, cx + hub_radius, cy + hub_radius), fill=hub_color)


def render_large_icon(size: int) -> Image.Image:
    """Render the detailed dusk-bay coastal tram + clock icon for 48..256 px."""
    scale = 4 if size <= 128 else 2
    s = size * scale
    u = s / 256.0  # Design unit in 256px reference space

    canvas = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    outer_pad = 4.0 * u
    outer_radius = 56.0 * u
    frame_thickness = 10.5 * u if size >= 64 else 11.5 * u
    inner_pad = outer_pad + frame_thickness
    inner_radius = max(12.0 * u, outer_radius - frame_thickness * 0.85)

    # 1. Outer warm pearl frame + subtle twilight outer hairline for light-background separation
    outer_draw = ImageDraw.Draw(canvas)
    outer_draw.rounded_rectangle(
        (outer_pad - 1.2 * u, outer_pad - 1.2 * u, s - outer_pad + 1.2 * u, s - outer_pad + 1.2 * u),
        radius=outer_radius + 1.0 * u,
        fill=(180, 173, 212, 130),
    )
    outer_draw.rounded_rectangle(
        (outer_pad, outer_pad, s - outer_pad, s - outer_pad),
        radius=outer_radius,
        fill=(255, 247, 234, 255),
    )

    # 2. Inner coastal scene rendered onto its own layer and clipped to the inner squircle
    scene = Image.new("RGBA", (s, s), (0, 0, 0, 255))
    sd = ImageDraw.Draw(scene)

    # Sky vertical gradient (dusk periwinkle -> soft lilac -> warm sunset gold)
    sky_stops = [
        (0.00, (144, 152, 232)),
        (0.24, (176, 174, 238)),
        (0.45, (224, 198, 226)),
        (0.60, (255, 224, 172)),
        (0.70, (255, 212, 154)),
    ]
    horizon_y = int(round(145.0 * u))
    for y in range(0, min(s, horizon_y + 2)):
        t = y / max(1, horizon_y)
        color = sky_stops[-1][1]
        for idx in range(len(sky_stops) - 1):
            t0, c0 = sky_stops[idx]
            t1, c1 = sky_stops[idx + 1]
            if t0 <= t <= t1:
                color = _lerp_rgb(c0, c1, (t - t0) / max(1e-6, t1 - t0))
                break
        sd.line((0, y, s, y), fill=(*color, 255))

    # Sunset orb & warm glow near right horizon (RGB-matched zero-alpha prevents dark blur fringes)
    sun_layer = Image.new("RGBA", (s, s), (255, 232, 174, 0))
    sun_d = ImageDraw.Draw(sun_layer)
    sun_cx, sun_cy = 190.0 * u, 130.0 * u
    sun_d.ellipse((sun_cx - 42 * u, sun_cy - 42 * u, sun_cx + 42 * u, sun_cy + 42 * u), fill=(255, 232, 174, 145))
    sun_d.ellipse((sun_cx - 24 * u, sun_cy - 24 * u, sun_cx + 24 * u, sun_cy + 24 * u), fill=(255, 246, 214, 225))
    sun_layer = sun_layer.filter(ImageFilter.GaussianBlur(radius=6.0 * u))
    scene = Image.alpha_composite(scene, sun_layer)
    sd = ImageDraw.Draw(scene)

    # Soft twilight clouds (RGB-matched zero-alpha for luminous pastel edges)
    cloud_layer = Image.new("RGBA", (s, s), (246, 204, 222, 0))
    cd = ImageDraw.Draw(cloud_layer)
    cd.ellipse((24 * u, 108 * u, 96 * u, 132 * u), fill=(244, 198, 218, 170))
    cd.ellipse((46 * u, 100 * u, 92 * u, 126 * u), fill=(250, 214, 226, 185))
    cd.ellipse((190 * u, 94 * u, 252 * u, 118 * u), fill=(242, 204, 224, 140))
    cloud_layer = cloud_layer.filter(ImageFilter.GaussianBlur(radius=3.5 * u))
    scene = Image.alpha_composite(scene, cloud_layer)
    sd = ImageDraw.Draw(scene)

    # Stars in upper dusk sky
    _draw_four_point_star(sd, 44 * u, 58 * u, 4.8 * u, 7.0 * u, (255, 250, 236, 230))
    _draw_four_point_star(sd, 228 * u, 48 * u, 3.8 * u, 5.5 * u, (255, 250, 236, 220))
    for sx, sy, sr in (
        (28, 42, 1.5),
        (56, 36, 1.3),
        (76, 48, 1.2),
        (194, 34, 1.4),
        (216, 62, 1.6),
        (36, 80, 1.2),
    ):
        sd.ellipse(((sx - sr) * u, (sy - sr) * u, (sx + sr) * u, (sy + sr) * u), fill=(255, 250, 238, 200))

    # Distant coastal mountain silhouettes
    sd.polygon(
        [
            (0, 146 * u),
            (28 * u, 128 * u),
            (66 * u, 134 * u),
            (102 * u, 124 * u),
            (136 * u, 135 * u),
            (164 * u, 145 * u),
            (0, 148 * u),
        ],
        fill=(220, 172, 202, 225),
    )
    sd.polygon(
        [
            (0, 147 * u),
            (24 * u, 136 * u),
            (58 * u, 142 * u),
            (92 * u, 137 * u),
            (132 * u, 147 * u),
        ],
        fill=(186, 144, 184, 210),
    )

    # Sea surface gradient + golden sunset shimmer
    sea_top = int(round(145.0 * u))
    sea_bottom = int(round(198.0 * u))
    for y in range(sea_top, min(s, sea_bottom)):
        t = (y - sea_top) / max(1, sea_bottom - sea_top)
        base = _lerp_rgb((112, 142, 186), (72, 102, 148), t)
        sd.line((0, y, s, y), fill=(*base, 255))

    # Warm golden reflection band on right half of bay
    shimmer = Image.new("RGBA", (s, s), (255, 222, 168, 0))
    shd = ImageDraw.Draw(shimmer)
    shd.polygon(
        [
            (120 * u, 145 * u),
            (244 * u, 145 * u),
            (244 * u, 198 * u),
            (152 * u, 198 * u),
        ],
        fill=(255, 222, 168, 180),
    )
    shimmer = shimmer.filter(ImageFilter.GaussianBlur(radius=4.5 * u))
    scene = Image.alpha_composite(scene, shimmer)
    sd = ImageDraw.Draw(scene)

    for wy, wx0, wx1, alpha in (
        (151, 162, 224, 225),
        (157, 172, 218, 210),
        (164, 166, 228, 200),
        (171, 176, 222, 190),
        (179, 172, 228, 175),
        (187, 180, 216, 160),
        (160, 18, 56, 120),
        (172, 16, 48, 110),
    ):
        sd.line((wx0 * u, wy * u, wx1 * u, wy * u), fill=(255, 245, 214, alpha), width=max(1, int(round(2.0 * u))))

    # Station cottage peeking on the right edge
    sd.rectangle((226 * u, 160 * u, 252 * u, 200 * u), fill=(254, 238, 212, 255))
    sd.polygon([(214 * u, 164 * u), (244 * u, 134 * u), (256 * u, 134 * u), (256 * u, 164 * u)], fill=(208, 72, 54, 255))
    sd.line((214 * u, 164 * u, 244 * u, 134 * u), fill=(154, 48, 38, 255), width=max(1, int(round(3.0 * u))))
    # Warm lit cottage window
    sd.rounded_rectangle((234 * u, 170 * u, 246 * u, 186 * u), radius=2.0 * u, fill=(104, 78, 86, 255))
    sd.rounded_rectangle((236 * u, 172 * u, 244 * u, 184 * u), radius=1.2 * u, fill=(255, 228, 148, 255))

    # Catenary pole and overhead trolley wire
    pole_x = 213.0 * u
    sd.line((pole_x, 130 * u, pole_x, 199 * u), fill=(122, 92, 82, 255), width=max(1, int(round(3.2 * u))))
    sd.line((204 * u, 136 * u, 222 * u, 136 * u), fill=(104, 78, 72, 255), width=max(1, int(round(2.6 * u))))
    sd.line((8 * u, 144 * u, 212 * u, 137 * u), fill=(92, 72, 84, 195), width=max(1, int(round(1.6 * u))))

    # Coastal viaduct deck + three twilight stone arches
    sd.rectangle((0, 198 * u, s, 218 * u), fill=(176, 98, 72, 255))
    sd.rectangle((0, 198 * u, s, 203 * u), fill=(230, 168, 118, 255))
    sd.rectangle((0, 206 * u, s, 211 * u), fill=(214, 140, 96, 255))
    sd.rectangle((0, 215 * u, s, 256 * u), fill=(96, 68, 82, 255))

    # Track sleeper ticks
    for tx in range(14, 244, 10):
        sd.rectangle((tx * u, 198 * u, (tx + 3) * u, 202.5 * u), fill=(120, 66, 54, 215))

    # Bridge stone arches revealing twilight blue water below
    for arch_cx in (56.0, 128.0, 200.0):
        ar_outer = 29.0 * u
        ar_inner = 23.0 * u
        arch_cy = 247.0 * u
        sd.pieslice(
            (arch_cx * u - ar_outer, arch_cy - ar_outer, arch_cx * u + ar_outer, arch_cy + ar_outer),
            start=180,
            end=360,
            fill=(232, 186, 144, 255),
        )
        sd.pieslice(
            (arch_cx * u - ar_inner, arch_cy - ar_inner, arch_cx * u + ar_inner, arch_cy + ar_inner),
            start=180,
            end=360,
            fill=(58, 84, 146, 255),
        )
        sd.line(
            (arch_cx * u - 10 * u, 236 * u, arch_cx * u + 8 * u, 236 * u),
            fill=(192, 214, 246, 175),
            width=max(1, int(round(1.8 * u))),
        )

    # Foreground coastal blossoms peeking along bottom edge
    for fx, fy, fr, fc in (
        (98, 237, 6.2, (246, 142, 114)),
        (132, 235, 7.0, (248, 176, 68)),
        (158, 238, 4.8, (255, 250, 242)),
        (206, 235, 5.8, (255, 248, 238)),
        (220, 238, 5.2, (248, 146, 124)),
        (82, 242, 4.6, (88, 146, 118)),
        (182, 241, 5.0, (82, 142, 116)),
    ):
        sd.ellipse(((fx - fr) * u, (fy - fr) * u, (fx + fr) * u, (fy + fr) * u), fill=(*fc, 255))
        if fc[0] > 235 and fc[1] > 235:
            sd.ellipse(((fx - 2.0) * u, (fy - 2.0) * u, (fx + 2.0) * u, (fy + 2.0) * u), fill=(246, 176, 64, 255))

    # 3. Iconic Coral-Red & Cream Coastal Tram
    tram_x0, tram_x1 = 22.0 * u, 190.0 * u
    tram_y0, tram_y1 = 148.0 * u, 194.5 * u
    tram_r = 9.0 * u

    # Bogie undercarriage & wheels resting on track
    sd.rectangle((31 * u, 191 * u, 181 * u, 197 * u), fill=(88, 56, 56, 255))
    for wx in (46.0, 62.0, 150.0, 166.0):
        wr = 5.4 * u
        sd.ellipse((wx * u - wr, 195.0 * u - wr, wx * u + wr, 195.0 * u + wr), fill=(58, 42, 52, 255))
        sd.ellipse((wx * u - wr * 0.42, 195.0 * u - wr * 0.42, wx * u + wr * 0.42, 195.0 * u + wr * 0.42), fill=(134, 110, 114, 255))

    # Roof pantograph & roof trim
    panto_cx = 97.0 * u
    sd.line((panto_cx - 14 * u, 147 * u, panto_cx, 139.5 * u), fill=(72, 52, 68, 255), width=max(1, int(round(2.4 * u))))
    sd.line((panto_cx, 139.5 * u, panto_cx + 15 * u, 147 * u), fill=(72, 52, 68, 255), width=max(1, int(round(2.4 * u))))
    sd.rounded_rectangle((32 * u, 143.5 * u, 48 * u, 148.5 * u), radius=2.0 * u, fill=(142, 46, 40, 255))
    sd.rounded_rectangle((28 * u, 145.0 * u, 184 * u, 149.5 * u), radius=2.0 * u, fill=(242, 224, 198, 255))

    # Tram shell clipped nicely to rounded body
    tram_layer = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    td = ImageDraw.Draw(tram_layer)
    # Upper warm cream cabin
    td.rounded_rectangle((tram_x0, tram_y0, tram_x1, tram_y1), radius=tram_r, fill=(255, 242, 214, 255))
    # Lower coral-red body band
    td.rectangle((tram_x0, 174.5 * u, tram_x1, tram_y1), fill=(224, 66, 54, 255))
    td.rectangle((tram_x0, 184.5 * u, tram_x1, tram_y1), fill=(198, 48, 42, 255))
    # Cream horizontal beltline & coral roof stripe
    td.rectangle((tram_x0, 148.0 * u, tram_x1, 152.0 * u), fill=(216, 66, 52, 255))
    td.rectangle((tram_x0, 179.5 * u, tram_x1, 182.2 * u), fill=(255, 224, 176, 255))

    # Glowing amber windows (4 bold windows at 48px, 6 crisp windows at 64..256px)
    if size <= 48:
        win_specs = [(30, 56), (63, 94), (101, 132), (139, 166), (171, 184)]
    else:
        win_specs = [(27, 40), (45, 68), (73, 96), (101, 124), (129, 152), (157, 168), (173, 185)]
    for wx0, wx1 in win_specs:
        td.rounded_rectangle((wx0 * u, 155.0 * u, wx1 * u, 172.0 * u), radius=3.0 * u, fill=(92, 68, 78, 255))
        td.rounded_rectangle(((wx0 + 2.0) * u, 157.0 * u, (wx1 - 2.0) * u, 170.0 * u), radius=1.8 * u, fill=(246, 198, 108, 255))
        td.rectangle(((wx0 + 2.0) * u, 157.0 * u, (wx1 - 2.0) * u, 162.5 * u), fill=(255, 222, 148, 210))

    # Center golden tram emblem & glowing front headlight
    em_cx, em_cy, em_r = 106.0 * u, 182.5 * u, 5.2 * u
    td.ellipse((em_cx - em_r, em_cy - em_r, em_cx + em_r, em_cy + em_r), fill=(255, 224, 144, 255))
    td.ellipse((em_cx - em_r * 0.62, em_cy - em_r * 0.62, em_cx + em_r * 0.62, em_cy + em_r * 0.62), fill=(255, 246, 206, 255))

    # Mask tram interior to rounded shell and stroke outer coral trim
    tram_mask = _rounded_mask(s, s, (tram_x0, tram_y0, tram_x1, tram_y1), tram_r)
    tram_clipped = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    tram_clipped.paste(tram_layer, (0, 0), tram_mask)
    scene = Image.alpha_composite(scene, tram_clipped)
    sd = ImageDraw.Draw(scene)
    sd.rounded_rectangle(
        (tram_x0, tram_y0, tram_x1, tram_y1),
        radius=tram_r,
        outline=(182, 46, 40, 255),
        width=max(1, int(round(2.4 * u))),
    )

    # Headlight warm bloom (RGB-matched zero-alpha avoids muddy dark rim)
    lamp = Image.new("RGBA", (s, s), (255, 228, 158, 0))
    ld = ImageDraw.Draw(lamp)
    lx, ly = 184.5 * u, 182.5 * u
    ld.ellipse((lx - 10 * u, ly - 10 * u, lx + 10 * u, ly + 10 * u), fill=(255, 228, 158, 190))
    lamp = lamp.filter(ImageFilter.GaussianBlur(radius=3.5 * u))
    scene = Image.alpha_composite(scene, lamp)
    sd = ImageDraw.Draw(scene)
    sd.ellipse((lx - 4.2 * u, ly - 4.2 * u, lx + 4.2 * u, ly + 4.2 * u), fill=(255, 252, 232, 255))

    # 4. Prominent Circular Clock Face in the Upper Dusk Sky
    clk_cx, clk_cy = 128.0 * u, 79.0 * u
    clk_outer_r = 52.5 * u if size >= 64 else 55.0 * u
    bezel_w = 7.5 * u if size >= 64 else 8.2 * u
    gold_ring_r = clk_outer_r - bezel_w - 2.0 * u
    dial_r = gold_ring_r - 3.6 * u

    # Subtle ambient shadow behind bezel
    clk_shadow = Image.new("RGBA", (s, s), (49, 52, 86, 0))
    ImageDraw.Draw(clk_shadow).ellipse(
        (clk_cx - clk_outer_r - 2 * u, clk_cy - clk_outer_r + 2 * u, clk_cx + clk_outer_r + 2 * u, clk_cy + clk_outer_r + 6 * u),
        fill=(49, 52, 86, 70),
    )
    clk_shadow = clk_shadow.filter(ImageFilter.GaussianBlur(radius=4.0 * u))
    scene = Image.alpha_composite(scene, clk_shadow)
    sd = ImageDraw.Draw(scene)

    # Twilight indigo outer bezel, warm gold inner ring, pearl cream face
    sd.ellipse(
        (clk_cx - clk_outer_r, clk_cy - clk_outer_r, clk_cx + clk_outer_r, clk_cy + clk_outer_r),
        fill=(61, 58, 102, 255),
    )
    sd.ellipse(
        (clk_cx - clk_outer_r + bezel_w, clk_cy - clk_outer_r + bezel_w, clk_cx + clk_outer_r - bezel_w, clk_cy + clk_outer_r - bezel_w),
        fill=(255, 252, 245, 255),
    )
    sd.ellipse(
        (clk_cx - gold_ring_r, clk_cy - gold_ring_r, clk_cx + gold_ring_r, clk_cy + gold_ring_r),
        outline=(232, 196, 126, 255),
        width=max(2, int(round(3.4 * u))),
    )

    # Hour markers (12 dots at 64..256px; 4 crisp cardinal dots + subtle intermediate at 48px)
    dot_ring_r = dial_r - 5.2 * u
    for idx in range(12):
        angle = math.radians(idx * 30.0 - 90.0)
        is_cardinal = idx % 3 == 0
        if size <= 48 and not is_cardinal:
            continue
        dr = (3.4 if is_cardinal else 2.4) * u
        dx = clk_cx + math.cos(angle) * dot_ring_r
        dy = clk_cy + math.sin(angle) * dot_ring_r
        sd.ellipse((dx - dr, dy - dr, dx + dr, dy + dr), fill=(64, 60, 106, 255))

    # Crisp dusk-indigo minute hand + coral/enamel-rose hour hand + enamel-rose center hub
    hand_w = (7.4 if size >= 64 else 8.8) * u
    _draw_clock_hands(
        sd,
        cx=clk_cx,
        cy=clk_cy,
        minute_len=dial_r * 0.72,
        hour_len=dial_r * 0.50,
        width=hand_w,
        hub_radius=(7.4 if size >= 64 else 8.2) * u,
        minute_color=(49, 52, 86, 255),
        hour_color=(200, 56, 76, 255),
        hub_color=(173, 48, 75, 255),
        hour_deg_clockwise=122.0,
    )

    # Composite clipped coastal scene onto the framed outer squircle
    inner_mask = _rounded_mask(s, s, (inner_pad, inner_pad, s - inner_pad, s - inner_pad), inner_radius)
    canvas.paste(scene, (0, 0), inner_mask)

    return canvas.resize((size, size), Image.Resampling.LANCZOS)


def render_small_icon(size: int) -> Image.Image:
    """Render the dedicated simplified tray/small icon (16, 24, 32 px).

    Features:
    - Crisp warm-pearl outer rim (high visibility on dark taskbars)
    - Deep twilight-indigo rounded squircle fill (high contrast on light taskbars)
    - Oversized luminous pearl-white clock dial with bold dusk-indigo & coral hands
    - Unmistakable coral-red rounded base pill underneath the dial
    """
    if size not in SMALL_SIZES:
        raise ValueError(f"Unsupported small icon size: {size}")

    scale = 8
    s = size * scale
    img = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)

    # Per-size hand-tuned pixel geometry for maximum clarity at 100%, 125%, 150%, 200%
    if size == 16:
        pad = 0.0 * scale
        rim_w = 1.0 * scale
        outer_r = 3.8 * scale
        inner_r = 3.0 * scale
        dial_cx, dial_cy, dial_r = 8.0 * scale, 6.45 * scale, 4.7 * scale
        minute_len = 3.35 * scale
        hour_len = 2.6 * scale
        hand_w = 1.65 * scale
        hub_r = 1.25 * scale
        base_box = (2.6 * scale, 11.4 * scale, 13.4 * scale, 14.1 * scale)
        base_r = 1.25 * scale
    elif size == 24:
        pad = 0.0 * scale
        rim_w = 1.5 * scale
        outer_r = 5.6 * scale
        inner_r = 4.4 * scale
        dial_cx, dial_cy, dial_r = 12.0 * scale, 9.7 * scale, 7.05 * scale
        minute_len = 5.05 * scale
        hour_len = 3.8 * scale
        hand_w = 2.05 * scale
        hub_r = 1.75 * scale
        base_box = (4.0 * scale, 17.2 * scale, 20.0 * scale, 21.1 * scale)
        base_r = 1.85 * scale
    else:  # 32
        pad = 0.0 * scale
        rim_w = 2.0 * scale
        outer_r = 7.4 * scale
        inner_r = 5.8 * scale
        dial_cx, dial_cy, dial_r = 16.0 * scale, 12.9 * scale, 9.45 * scale
        minute_len = 6.7 * scale
        hour_len = 5.05 * scale
        hand_w = 2.65 * scale
        hub_r = 2.3 * scale
        base_box = (5.4 * scale, 22.9 * scale, 26.6 * scale, 28.1 * scale)
        base_r = 2.5 * scale

    # Outer warm-pearl rim (pixel-snapped for crisp separation on dark taskbars)
    d.rounded_rectangle((pad, pad, s - pad, s - pad), radius=outer_r, fill=(255, 246, 232, 255))

    # Deep twilight-indigo interior (high contrast on light taskbars)
    in_pad = pad + rim_w
    d.rounded_rectangle((in_pad, in_pad, s - in_pad, s - in_pad), radius=inner_r, fill=(56, 52, 98, 255))

    # Oversized pearl clock dial
    d.ellipse(
        (dial_cx - dial_r, dial_cy - dial_r, dial_cx + dial_r, dial_cy + dial_r),
        fill=(255, 251, 242, 255),
    )

    # Bold dusk-indigo minute hand (12 o'clock) + vivid coral/rose hour hand (~4 o'clock) + rose hub
    _draw_clock_hands(
        d,
        cx=dial_cx,
        cy=dial_cy,
        minute_len=minute_len,
        hour_len=hour_len,
        width=hand_w,
        hub_radius=hub_r,
        minute_color=(49, 52, 86, 255),
        hour_color=(200, 52, 72, 255),
        hub_color=(173, 48, 75, 255),
        hour_deg_clockwise=122.0,
    )

    # Vivid coral-red rounded base pill underneath the dial
    d.rounded_rectangle(base_box, radius=base_r, fill=(244, 112, 82, 255))
    # Subtle sunlit top highlight on the coral base at 24/32px
    if size >= 24:
        highlight_h = max(scale * 0.55, (base_box[3] - base_box[1]) * 0.24)
        d.rounded_rectangle(
            (base_box[0] + scale * 0.8, base_box[1] + scale * 0.3, base_box[2] - scale * 0.8, base_box[1] + highlight_h),
            radius=highlight_h * 0.5,
            fill=(255, 168, 128, 180),
        )

    return img.resize((size, size), Image.Resampling.LANCZOS)


def build_ico_bytes(frames: list[Image.Image]) -> bytes:
    """Pack independent RGBA frames as a standard multi-resolution Windows ICO."""
    encoded: list[tuple[int, int, bytes]] = []
    for frame in frames:
        rgba = frame.convert("RGBA")
        buf = io.BytesIO()
        rgba.save(buf, format="PNG", optimize=True)
        encoded.append((rgba.width, rgba.height, buf.getvalue()))

    count = len(encoded)
    header = struct.pack("<HHH", 0, 1, count)
    offset = 6 + count * 16
    entries = bytearray()
    payload = bytearray()
    for width, height, png_bytes in encoded:
        w_byte = 0 if width >= 256 else width
        h_byte = 0 if height >= 256 else height
        entries.extend(struct.pack("<BBBBHHII", w_byte, h_byte, 0, 0, 1, 32, len(png_bytes), offset))
        payload.extend(png_bytes)
        offset += len(png_bytes)
    return header + bytes(entries) + bytes(payload)


def generate_icons(root: Path) -> tuple[Path, Path]:
    frames = [render_small_icon(size) for size in SMALL_SIZES] + [
        render_large_icon(size) for size in LARGE_SIZES
    ]
    png_path = root / "countdown-icon.png"
    ico_path = root / "countdown-icon.ico"

    frames[-1].save(png_path, format="PNG", optimize=True)
    ico_path.write_bytes(build_ico_bytes(frames))
    return png_path, ico_path


def main() -> None:
    root = Path(__file__).resolve().parent
    _, ico_path = generate_icons(root)
    print(ico_path)


if __name__ == "__main__":
    main()
