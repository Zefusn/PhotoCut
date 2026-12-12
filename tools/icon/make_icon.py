"""PhotoCut 图标生成器：生成多个方案的高分辨率预览，便于挑选。

设计语言：蓝色圆角方块 + 白色照片卡片 + 一道斜切的缝隙（"切照片"）。
所有坐标基于 1024 的设计网格，内部按 SS 倍超采样后缩小，保证边缘干净。
"""
from PIL import Image, ImageDraw, ImageChops, ImageFilter
import os

U = 1024          # 设计网格
SS = 3            # 超采样倍数
W = U * SS

ACCENT_TOP = (74, 155, 255)    # #4A9BFF
ACCENT_BOTTOM = (11, 91, 211)  # #0B5BD3


def diagonal_gradient(size, c1, c2):
    """135° 斜向渐变：先做大图竖直渐变再旋转裁切，比逐像素插值省事且平滑。"""
    big = int(size * 1.6)
    img = Image.new("RGB", (big, big))
    px = img.load()
    for y in range(big):
        t = y / (big - 1)
        r = round(c1[0] + (c2[0] - c1[0]) * t)
        g = round(c1[1] + (c2[1] - c1[1]) * t)
        b = round(c1[2] + (c2[2] - c1[2]) * t)
        for x in range(big):
            px[x, y] = (r, g, b)
    img = img.rotate(-45, resample=Image.BICUBIC, expand=False)
    o = (big - size) // 2
    return img.crop((o, o, o + size, o + size))


def rounded_mask(size, box, radius):
    m = Image.new("L", (size, size), 0)
    d = ImageDraw.Draw(m)
    d.rounded_rectangle(box, radius=radius, fill=255)
    return m


def build(variant: str) -> Image.Image:
    s = W
    # 1) 背景：斜向渐变 + 圆角方块
    bg = diagonal_gradient(s, ACCENT_TOP, ACCENT_BOTTOM).convert("RGBA")
    inset = round(0.012 * s)
    tile = (inset, inset, s - inset, s - inset)
    bg.putalpha(rounded_mask(s, tile, round(0.215 * s)))

    # 2) 白色照片卡片
    cx0, cy0 = round(0.235 * s), round(0.235 * s)
    cx1, cy1 = round(0.765 * s), round(0.765 * s)
    card = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    ImageDraw.Draw(card).rounded_rectangle(
        (cx0, cy0, cx1, cy1), radius=round(0.062 * s), fill=(255, 255, 255, 255)
    )

    if variant in ("D", "E", "F", "G", "H"):
        # 卡面内容：太阳 + 山丘（用背景蓝，保持双色极简）
        art = Image.new("RGBA", (s, s), (0, 0, 0, 0))
        ad = ImageDraw.Draw(art)
        ink = (11, 91, 211, 255)
        hr = round(0.042 * s)
        hx, hy = round(0.365 * s), round(0.360 * s)
        ad.ellipse((hx - hr, hy - hr, hx + hr, hy + hr), fill=ink)
        if variant == "F":
            # 山整体压在斜切线的右下侧，避免被缝隙穿过
            base = round(0.735 * s)
            ad.polygon([
                (round(0.300 * s), base), (round(0.470 * s), round(0.560 * s)),
                (round(0.610 * s), round(0.660 * s)), (round(0.680 * s), round(0.600 * s)),
                (round(0.735 * s), base),
            ], fill=ink)
        elif variant != "G":
            base = round(0.735 * s)
            ad.polygon([
                (round(0.265 * s), base), (round(0.420 * s), round(0.505 * s)),
                (round(0.545 * s), round(0.640 * s)), (round(0.640 * s), round(0.540 * s)),
                (round(0.735 * s), base),
            ], fill=ink)
        card.alpha_composite(art)

    if variant == "D":
        # 斜切缝：整卡穿透，缝隙偏细
        cut = Image.new("L", (s, s), 255)
        ImageDraw.Draw(cut).line(
            [(-0.1 * s, 1.1 * s), (1.1 * s, -0.1 * s)], fill=0, width=round(0.052 * s)
        )
        card.putalpha(ImageChops.multiply(card.getchannel("A"), cut))
    elif variant == "F":
        # 斜切缝：更细，切线正好落在山的左下方
        cut = Image.new("L", (s, s), 255)
        ImageDraw.Draw(cut).line(
            [(-0.1 * s, 1.1 * s), (1.1 * s, -0.1 * s)], fill=0, width=round(0.040 * s)
        )
        card.putalpha(ImageChops.multiply(card.getchannel("A"), cut))
    elif variant == "E":
        # 只切掉右下角一小块，并让切下来的一角轻微移开
        gap = round(0.045 * s)
        mode = "E"
        cut = Image.new("L", (s, s), 255)
        ImageDraw.Draw(cut).line(
            [(0.66 * s, 0.90 * s), (0.94 * s, 0.62 * s)], fill=0, width=gap
        )
        card.putalpha(ImageChops.multiply(card.getchannel("A"), cut))
        # 右下角那一小块整体外移，做出“切下来”的一角
        piece = Image.new("L", (s, s), 0)
        ImageDraw.Draw(piece).polygon(
            [(s, 0), (s, s), (0, s), (0, 0.98 * s), (0.98 * s, 0)], fill=255
        )
        piece = ImageChops.multiply(piece, card.getchannel("A"))
        card.putalpha(ImageChops.subtract(card.getchannel("A"), piece))
        corner = Image.new("RGBA", (s, s), (255, 255, 255, 0))
        corner.paste((255, 255, 255, 255), mask=piece)
        off = round(0.030 * s)
        corner = corner.transform(
            (s, s), Image.AFFINE, (1, 0, -off, 0, 1, off), resample=Image.BICUBIC
        )
        bg.alpha_composite(corner)
    elif variant in ("B", "C"):
        # 左上那一块里挖一个小圆（当作太阳/磨砂点）
        hole = Image.new("L", (s, s), 255)
        hd = ImageDraw.Draw(hole)
        hr = round(0.048 * s)
        hx, hy = round(0.345 * s), round(0.345 * s)
        hd.ellipse((hx - hr, hy - hr, hx + hr, hy + hr), fill=0)
        card.putalpha(ImageChops.multiply(card.getchannel("A"), hole))
        cut = Image.new("L", (s, s), 255)
        ImageDraw.Draw(cut).line(
            [(-0.1 * s, 1.1 * s), (1.1 * s, -0.1 * s)], fill=0, width=round(0.070 * s)
        )
        card.putalpha(ImageChops.multiply(card.getchannel("A"), cut))
    elif variant == "H":
        # 只切掉右上角：沿卡片右上角开一条 45° 缝，主角（太阳/山）都不受影响
        cut = Image.new("L", (s, s), 255)
        ImageDraw.Draw(cut).line(
            [(0.585 * s, 0.155 * s), (0.85 * s, 0.425 * s)], fill=0, width=round(0.052 * s)
        )
        card.putalpha(ImageChops.multiply(card.getchannel("A"), cut))
    else:
        # A / G：只留一道斜切（G 带太阳、缝隙更细）
        cut = Image.new("L", (s, s), 255)
        width = 0.045 if variant == "G" else 0.070
        ImageDraw.Draw(cut).line(
            [(-0.1 * s, 1.1 * s), (1.1 * s, -0.1 * s)], fill=0, width=round(width * s)
        )
        card.putalpha(ImageChops.multiply(card.getchannel("A"), cut))

    bg.alpha_composite(card)
    return bg.convert("RGBA")


def main():
    out_dir = os.path.dirname(os.path.abspath(__file__))
    variants = "BGH"
    sheet = Image.new("RGBA", (3 * 280 + 80, 400), (245, 246, 248, 255))
    d = ImageDraw.Draw(sheet)
    for i, v in enumerate(variants):
        img = build(v).resize((280, 280), Image.LANCZOS)
        x = 20 + i * 300
        sheet.alpha_composite(img, (x, 24))
        sheet.alpha_composite(img.resize((32, 32), Image.LANCZOS), (x, 320))
        sheet.alpha_composite(img.resize((16, 16), Image.LANCZOS), (x + 44, 336))
        d.text((x + 68, 320), f"{v} 32 / 16px", fill=(90, 90, 90))
    sheet.save(os.path.join(out_dir, "preview_variants.png"))

    # === 产正式文件：1024 PNG + 多尺寸 ICO ===
    final = build("H")
    assets = os.path.normpath(os.path.join(out_dir, "..", "..", "PhotoCut", "Assets"))
    master = final.resize((1024, 1024), Image.LANCZOS)
    master.save(os.path.join(assets, "AppIcon.png"))

    sizes = [(16, 16), (20, 20), (24, 24), (32, 32), (40, 40),
             (48, 48), (64, 64), (128, 128), (256, 256)]
    master.save(os.path.join(assets, "AppIcon.ico"), format="ICO", sizes=sizes)
    print("written:", assets)
    print("ico sizes:", sizes)


if __name__ == "__main__":
    main()
