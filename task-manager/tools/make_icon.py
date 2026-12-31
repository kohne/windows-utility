import struct, io, sys
# アプリのアイコン（Assets/app.ico）を作るスクリプト。Pillow が必要。
# 使い方: python3 tools/make_icon.py <出力フォルダ>
# 出力: app.ico（16〜256 の 10 サイズ）、app-512.png、icon-preview.png
from PIL import Image, ImageDraw

SS = 8  # 拡大して描いてから縮小（なめらかにする）

def lerp(a, b, t): return tuple(int(a[i] + (b[i]-a[i])*t) for i in range(3))

def draw(size):
    S = size * SS
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    # 背景: 角丸の四角、上から下へ藍色のグラデーション
    m = round(S * 0.04)
    r = round(S * 0.22)
    grad = Image.new("RGBA", (S, S))
    gd = ImageDraw.Draw(grad)
    top, bot = (99, 102, 241), (49, 46, 129)
    for y in range(S):
        gd.line([(0, y), (S, y)], fill=lerp(top, bot, y / S) + (255,))
    mask = Image.new("L", (S, S), 0)
    ImageDraw.Draw(mask).rounded_rectangle([m, m, S-m-1, S-m-1], radius=r, fill=255)
    img.paste(grad, (0, 0), mask)
    d = ImageDraw.Draw(img)

    small = size <= 20
    # 一覧の行（白い角丸の棒）。左に色つきの点
    rows = 3
    x0 = S * 0.19
    x1 = S * 0.81
    y_start = S * (0.22 if not small else 0.20)
    gap = S * (0.18 if not small else 0.20)
    h = S * (0.10 if not small else 0.13)
    dots = [(52, 211, 153), (56, 189, 248), (244, 114, 182)]
    for i in range(rows):
        y = y_start + i * gap
        right = x1 if i < rows - 1 else S * 0.50
        if small:
            d.rounded_rectangle([x0, y, right, y + h], radius=h/2, fill=(255, 255, 255, 255))
        else:
            dot = h
            d.ellipse([x0, y, x0 + dot, y + dot], fill=dots[i] + (255,))
            d.rounded_rectangle([x0 + dot * 1.6, y, right, y + h], radius=h/2, fill=(255, 255, 255, 235))

    # 右下のバッジ: 琥珀色の丸に白い人型（＝「自分の」プロセス）
    br = S * (0.20 if not small else 0.24)
    cx, cy = S * 0.71, S * 0.71
    ring = S * 0.035
    d.ellipse([cx-br-ring, cy-br-ring, cx+br+ring, cy+br+ring], fill=(49, 46, 129, 255))
    d.ellipse([cx-br, cy-br, cx+br, cy+br], fill=(245, 158, 11, 255))
    if not small:
        hr = br * 0.30
        d.ellipse([cx-hr, cy-br*0.62, cx+hr, cy-br*0.62+hr*2], fill=(255, 255, 255, 255))
        sw = br * 0.58
        d.pieslice([cx-sw, cy+br*0.02, cx+sw, cy+br*0.02+sw*2*0.95], 180, 360, fill=(255, 255, 255, 255))
    else:
        hr = br * 0.34
        d.ellipse([cx-hr, cy-hr, cx+hr, cy+hr], fill=(255, 255, 255, 255))
    return img.resize((size, size), Image.LANCZOS)

def dib(im):
    """256 未満は昔ながらの BMP 形式（32bit BGRA + AND マスク）で入れる。古いツールでも読めるように。"""
    w, h = im.size
    px = im.load()
    header = struct.pack("<IiiHHIIiiII", 40, w, h * 2, 1, 32, 0, 0, 0, 0, 0, 0)
    rows = bytearray()
    for y in range(h - 1, -1, -1):
        for x in range(w):
            r, g, b, a = px[x, y]
            rows += bytes((b, g, r, a))
    stride = ((w + 31) // 32) * 4
    mask = bytearray()
    for y in range(h - 1, -1, -1):
        bits = bytearray(stride)
        for x in range(w):
            if px[x, y][3] == 0:
                bits[x // 8] |= 0x80 >> (x % 8)
        mask += bits
    return header + bytes(rows) + bytes(mask)

def write_ico(path, images):
    entries, blobs = [], []
    offset = 6 + 16 * len(images)
    for im in images:
        w = im.width
        if w >= 256:
            buf = io.BytesIO(); im.save(buf, "PNG"); data = buf.getvalue()
        else:
            data = dib(im)
        entries.append(struct.pack("<BBBBHHII", 0 if w >= 256 else w, 0 if w >= 256 else w, 0, 0, 1, 32, len(data), offset))
        blobs.append(data); offset += len(data)
    with open(path, "wb") as f:
        f.write(struct.pack("<HHH", 0, 1, len(images)))
        for e in entries: f.write(e)
        for b in blobs: f.write(b)

out = sys.argv[1]
sizes = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]
imgs = [draw(s) for s in sizes]
write_ico(out + "/app.ico", imgs)
draw(512).save(out + "/app-512.png")

# 見本画像: 明るい背景と暗い背景に各サイズを並べる
pad = 24
W = sum(s for s in sizes) + pad * (len(sizes) + 1)
H = (256 + pad * 2) * 2
prev = Image.new("RGBA", (W, H), (243, 244, 246, 255))
ImageDraw.Draw(prev).rectangle([0, H//2, W, H], fill=(32, 32, 36, 255))
for row in range(2):
    x = pad
    for im in imgs:
        y = row * (H // 2) + (H // 2 - im.height) // 2
        prev.alpha_composite(im, (x, y)); x += im.width + pad
prev.convert("RGB").save(out + "/icon-preview.png")
