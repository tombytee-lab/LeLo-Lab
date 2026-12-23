#!/usr/bin/env python3
"""Generates a crisp multi-resolution Windows .ico file for LeLo with zero external deps."""

import math
import os
import struct
import zlib


def clamp(v: float, lo: float = 0.0, hi: float = 1.0) -> float:
    return lo if v < lo else (hi if v > hi else v)


def smoothstep(edge0: float, edge1: float, x: float) -> float:
    t = clamp((x - edge0) / (edge1 - edge0))
    return t * t * (3.0 - 2.0 * t)


def sd_rounded_box(px: float, py: float, bx: float, by: float, r: float) -> float:
    qx = abs(px) - bx + r
    qy = abs(py) - by + r
    out = math.hypot(max(qx, 0.0), max(qy, 0.0))
    inside = min(max(qx, qy), 0.0)
    return out + inside - r


def sd_segment(px: float, py: float, ax: float, ay: float, bx: float, by: float) -> float:
    pax, pay = px - ax, py - ay
    bax, bay = bx - ax, by - ay
    denom = bax * bax + bay * bay
    h = clamp((pax * bax + pay * bay) / denom) if denom > 0 else 0.0
    return math.hypot(pax - bax * h, pay - bay * h)


def mix_color(c1, c2, t: float):
    t = clamp(t)
    return tuple(c1[i] + (c2[i] - c1[i]) * t for i in range(len(c1)))


def render_png(size: int) -> bytes:
    # Supersample 2x2 for crisp anti-aliased edges even at 16px
    aa = 2
    px_buf = bytearray()

    c_top_left = (59.0, 130.0, 246.0)   # #3B82F6
    c_mid = (79.0, 70.0, 229.0)         # #4F46E5
    c_bot_right = (6.0, 182.0, 212.0)   # #06B6D4
    c_white = (255.0, 255.0, 255.0)

    for y in range(size):
        px_buf.append(0)  # PNG filter type None
        for x in range(size):
            r_acc = g_acc = b_acc = a_acc = 0.0
            for sy in range(aa):
                for sx in range(aa):
                    u = (x + (sx + 0.5) / aa) / size
                    v = (y + (sy + 0.5) / aa) / size

                    # Coordinate space normalized to [-1, 1]
                    nx = u * 2.0 - 1.0
                    ny = v * 2.0 - 1.0

                    bg_dist = sd_rounded_box(nx, ny, 0.90, 0.90, 0.44)
                    bg_alpha = 1.0 - smoothstep(-0.02, 0.02, bg_dist)
                    if bg_alpha <= 0.001:
                        continue

                    diag = clamp((u + v) * 0.5)
                    if diag < 0.55:
                        base_rgb = mix_color(c_top_left, c_mid, diag / 0.55)
                    else:
                        base_rgb = mix_color(c_mid, c_bot_right, (diag - 0.55) / 0.45)

                    # Subtle top glass highlight
                    gloss = clamp((0.55 - v) / 0.55) * 0.22
                    rgb = mix_color(base_rgb, c_white, gloss)

                    # Subtle inner border sheen
                    ring = smoothstep(-0.055, -0.025, bg_dist) * (1.0 - smoothstep(-0.02, 0.005, bg_dist))
                    rgb = mix_color(rgb, c_white, ring * 0.22)

                    # Download arrow glyph (centered, clean rounded strokes)
                    d_shaft = sd_segment(nx, ny, 0.0, -0.52, 0.0, 0.20)
                    d_left = sd_segment(nx, ny, -0.32, -0.08, 0.0, 0.24)
                    d_right = sd_segment(nx, ny, 0.32, -0.08, 0.0, 0.24)
                    d_tray = sd_segment(nx, ny, -0.44, 0.47, 0.44, 0.47)

                    d_glyph = min(d_shaft, d_left, d_right, d_tray)
                    stroke_r = 0.095 if size >= 32 else 0.115
                    glyph_alpha = 1.0 - smoothstep(stroke_r - 0.018, stroke_r + 0.018, d_glyph)

                    final_rgb = mix_color(rgb, c_white, glyph_alpha)
                    r_acc += final_rgb[0] * bg_alpha
                    g_acc += final_rgb[1] * bg_alpha
                    b_acc += final_rgb[2] * bg_alpha
                    a_acc += bg_alpha

            inv = 1.0 / (aa * aa)
            alpha = a_acc * inv
            if alpha > 0.001:
                r = int(clamp(r_acc * inv / alpha, 0, 255))
                g = int(clamp(g_acc * inv / alpha, 0, 255))
                b = int(clamp(b_acc * inv / alpha, 0, 255))
                a = int(clamp(alpha * 255.0, 0, 255))
            else:
                r = g = b = a = 0

            px_buf.extend((r, g, b, a))

    def chunk(tag: bytes, data: bytes) -> bytes:
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF)

    ihdr = struct.pack(">IIBBBBB", size, size, 8, 6, 0, 0, 0)
    compressed = zlib.compress(bytes(px_buf), level=9)
    return b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", ihdr) + chunk(b"IDAT", compressed) + chunk(b"IEND", b"")


def build_ico(output_path: str) -> None:
    sizes = [16, 24, 32, 48, 64, 128, 256]
    images = [(s, render_png(s)) for s in sizes]

    header = struct.pack("<HHH", 0, 1, len(images))
    offset = 6 + 16 * len(images)
    entries = bytearray()
    payload = bytearray()

    for size, png_data in images:
        dim = 0 if size >= 256 else size
        entries.extend(struct.pack("<BBBBHHII", dim, dim, 0, 0, 1, 32, len(png_data), offset))
        payload.extend(png_data)
        offset += len(png_data)

    os.makedirs(os.path.dirname(output_path), exist_ok=True)
    with open(output_path, "wb") as f:
        f.write(header)
        f.write(entries)
        f.write(payload)


if __name__ == "__main__":
    root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    out = os.path.join(root, "assets", "lelo.ico")
    build_ico(out)
    print(f"Generated {out} ({os.path.getsize(out)} bytes)")
