# 画面の見本（イメージ）。WPF は Linux で動かないので、MiniChart と同じ描き方を Pillow で再現したもの。
# 使い方: python3 tools/make_screen_mock.py src/UserTaskManager/Assets/app-512.png dist/screen-mock.png（Pillow と日本語フォント wqy-zenhei が必要）
import math, random, sys
from PIL import Image, ImageDraw, ImageFont
F = "/usr/share/fonts/truetype/wqy/wqy-zenhei.ttc"
def font(n): return ImageFont.truetype(F, n)
W, H = 980, 470
im = Image.new("RGB", (W, H), (255, 255, 255))
d = ImageDraw.Draw(im, "RGBA")
f13, f11 = font(13), font(11)
# タイトルバー
d.rectangle([0, 0, W, 30], fill=(243, 243, 243))
ico = Image.open(sys.argv[1]).convert("RGBA").resize((16, 16))
im.paste(ico, (8, 7), ico)
d.text((32, 7), "マイ タスクマネージャー", font=f13, fill=(30, 30, 30))
d.text((W - 300, 7), "※イメージ（実際の画面ではありません）", font=f11, fill=(200, 60, 60))
y = 42
def box(x, y, w, h): d.rectangle([x, y, x + w, y + h], outline=(160, 160, 160), fill=(255, 255, 255))
def check(x, y, label, on):
    box(x, y + 2, 13, 13)
    if on: d.line([(x + 3, y + 9), (x + 6, y + 12), (x + 11, y + 4)], fill=(0, 103, 192), width=2)
    d.text((x + 19, y), label, font=f13, fill=(30, 30, 30)); return x + 19 + d.textlength(label, font=f13) + 16
d.text((10, y), "検索", font=f13, fill=(30, 30, 30)); box(44, y - 2, 200, 22)
x = check(260, y, "すべてのユーザーを表示", False)
x = check(x, y, "グラフを表示", True)
x = check(x, y, "最前面に表示", True)
d.text((W - 290, y), "更新間隔", font=f13, fill=(30, 30, 30)); box(W - 230, y - 2, 80, 22); d.text((W - 224, y), "2 秒   v", font=f13, fill=(30, 30, 30))
box(W - 140, y - 3, 128, 24); d.text((W - 115, y), "今すぐ更新", font=f13, fill=(30, 30, 30))

random.seed(3)
N = 60
sys_cpu = [max(2, min(95, 18 + 12 * math.sin(i / 6) + random.uniform(-6, 6) + (35 if 38 < i < 46 else 0))) for i in range(N)]
sel_cpu = [max(0, min(100, (30 if 38 < i < 46 else 3) + random.uniform(-2, 3))) for i in range(N)]
sys_mem = [52 + i * 0.05 + random.uniform(-0.4, 0.4) + (4 if i > 40 else 0) for i in range(N)]
sel_mem = [420 + i * 1.5 + (180 if i > 40 else 0) + random.uniform(-5, 5) for i in range(N)]

def chart(x, y, w, h, area, line, area_rgb, line_max):
    d.rectangle([x, y, x + w, y + h], fill=(255, 255, 255), outline=(229, 231, 235))
    for k in (1, 2, 3): d.line([(x, y + h * k / 4), (x + w, y + h * k / 4)], fill=(229, 231, 235))
    step = w / (N - 1)
    def pts(vals, mx): return [(x + step * i, y + h - 1 - min(1, v / mx) * (h - 2)) for i, v in enumerate(vals)]
    p = pts(area, 100)
    d.polygon([(p[0][0], y + h)] + p + [(p[-1][0], y + h)], fill=area_rgb + (64,))
    d.line(p, fill=area_rgb, width=2, joint="curve")
    mx = line_max or max(line) * 1.25
    d.line(pts(line, mx), fill=(245, 158, 11), width=3, joint="curve")

y = 76; cw = (W - 20 - 12) // 2
d.text((10, y), f"CPU　PC 全体 {sys_cpu[-1]:.1f}%　／　Code.exe {sel_cpu[-1]:.1f}%", font=f13, fill=(30, 30, 30))
d.text((10 + cw + 12, y), f"メモリ　PC 全体 8.7/16.0 GB（{sys_mem[-1]:.0f}%）　／　Code.exe {sel_mem[-1]:.1f} MB", font=f13, fill=(30, 30, 30))
chart(10, y + 20, cw, 80, sys_cpu, sel_cpu, (59, 130, 246), 100)
chart(10 + cw + 12, y + 20, cw, 80, sys_mem, sel_mem, (139, 92, 246), None)
for i, (lbl, col) in enumerate([("PC 全体　", (59, 130, 246)), ("PC 全体（使用率）　", (139, 92, 246))]):
    lx = 10 + i * (cw + 12); ly = y + 104
    d.text((lx, ly), "■", font=f11, fill=col); lx += 14
    d.text((lx, ly), lbl, font=f11, fill=(128, 128, 128)); lx += d.textlength(lbl, font=f11)
    d.text((lx, ly), "━", font=f11, fill=(245, 158, 11)); lx += 14
    d.text((lx, ly), "選択中のプロセス" + ("　（右端が最新、直近 60 回の更新）" if i == 0 else "（自動目盛り）"), font=f11, fill=(128, 128, 128))

# 一覧
y = 202
cols = [("名前", 180), ("PID", 60), ("状態", 130), ("CPU", 70), ("メモリ", 95), ("ワーキングセット", 115), ("開始時刻", 110), ("パス", 200)]
d.rectangle([10, y, W - 10, y + 24], fill=(245, 245, 245)); cx = 14
for c, w in cols: d.text((cx, y + 5), c, font=f13, fill=(30, 30, 30)); cx += w
rows = [("chrome.exe", 10234, "", "1.2 %", "312.4 MB", "280.1 MB", "12/21 09:12:03", r"C:\Program Files\Google\..."),
        ("Code.exe", 8812, "", f"{sel_cpu[-1]:.1f} %", f"{sel_mem[-1]:.1f} MB", "610.2 MB", "12/21 09:15:40", r"C:\Users\...\Code.exe"),
        ("explorer.exe", 5120, "", "0.3 %", "98.7 MB", "160.4 MB", "12/21 08:59:11", r"C:\Windows\explorer.exe"),
        ("Installer.exe", 9920, "管理者として実行中", "0.0 %", "45.1 MB", "52.3 MB", "12/21 10:01:22", r"C:\Users\...\Installer.exe"),
        ("UserTaskManager.exe", 4410, "このアプリ", "0.4 %", "62.0 MB", "88.3 MB", "12/21 10:20:05", r"C:\Tools\UserTaskManager.exe")]
for r_i, r in enumerate(rows):
    ry = y + 24 + r_i * 24
    if r_i == 1: d.rectangle([10, ry, W - 10, ry + 24], fill=(204, 232, 255))
    elif r_i % 2: d.rectangle([10, ry, W - 10, ry + 24], fill=(247, 247, 247))
    col = (128, 128, 128) if r[2] else (30, 30, 30); cx = 14
    for (c, w), v in zip(cols, r):
        d.text((cx, ry + 5), str(v), font=f13, fill=col); cx += w
# 下
y = H - 46
d.text((10, y), "自分のプロセス 38 件　CPU 12.4%　メモリ 3,210 MB　（うち終了できないもの 1 件）", font=f13, fill=(30, 30, 30))
d.text((10, y + 18), "更新 10:21:14", font=f11, fill=(128, 128, 128))
box(W - 260, y - 2, 140, 26); d.text((W - 248, y + 2), "ウィンドウを閉じる", font=f13, fill=(30, 30, 30))
box(W - 110, y - 2, 98, 26); d.text((W - 90, y + 2), "強制終了", font=f13, fill=(30, 30, 30))
im.save(sys.argv[2])
