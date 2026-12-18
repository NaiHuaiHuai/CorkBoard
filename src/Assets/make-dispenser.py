import sys
from PIL import Image
W, H = 28, 56
C = dict(
    out=(58, 11, 17), deep=(88, 7, 16), dark=(137, 20, 32), dark2=(159, 25, 39), mid=(190, 21, 37),
    red=(236, 55, 69), light=(249, 93, 99), shine=(240, 138, 143),
    tape=(168, 220, 245), tapeMid=(135, 178, 205), tapeDark=(105, 150, 180), strip=(150, 160, 175), stripDark=(120, 128, 145),
    white=(217, 233, 240), steel=(170, 175, 185), steelDark=(90, 92, 100), axle=(67, 66, 68), axleLight=(120, 120, 125))
def make(frame):
    px = [[None] * W for _ in range(H)]
    def P(x, y, c):
        if 0 <= x < W and 0 <= y < H: px[y][x] = C[c]
    def R(x, y, w, h, c):
        for j in range(y, y + h):
            for i in range(x, x + w): P(i, j, c)
    def E(cx, cy, rx, ry, c):  # 实心椭圆
        for j in range(H):
            for i in range(W):
                if ((i + .5 - cx) / rx) ** 2 + ((j + .5 - cy) / ry) ** 2 <= 1: P(i, j, c)
    # ---- 底座外形：上半窄、两只耳朵，下半宽
    R(1, 1, 7, 18, 'out'); R(20, 1, 7, 18, 'out'); R(1, 4, 26, 15, 'out')
    R(0, 17, 28, 39, 'out')
    R(2, 2, 5, 17, 'red'); R(21, 2, 5, 17, 'red'); R(2, 5, 24, 14, 'red')
    R(1, 18, 26, 37, 'red')
    # 耳朵和侧面的高光、暗面
    R(2, 2, 1, 16, 'light'); R(3, 2, 3, 1, 'shine'); R(22, 2, 3, 1, 'light')
    R(1, 18, 1, 36, 'light'); R(2, 19, 1, 34, 'shine')
    R(25, 3, 1, 15, 'dark2'); R(26, 18, 1, 36, 'dark2'); R(25, 19, 1, 34, 'mid')
    R(1, 53, 26, 2, 'dark2'); R(2, 52, 24, 1, 'mid')
    # 切割齿之间的顶边稍低
    R(8, 1, 12, 3, 'out')
    # ---- 胶带卷周围的凹槽（深红），上面收窄成漏斗
    R(6, 8, 16, 5, 'deep'); R(5, 12, 18, 7, 'deep'); R(4, 19, 20, 29, 'deep')
    R(6, 8, 16, 1, 'out'); R(5, 12, 1, 1, 'out'); R(22, 12, 1, 1, 'out')
    R(7, 9, 14, 3, 'dark'); R(6, 13, 16, 5, 'dark')
    # ---- 切割刀：一排锯齿 + 钢条
    R(7, 2, 14, 5, 'out')
    for x in range(8, 20):
        P(x, 3, 'white' if x % 2 == 0 else 'steelDark')
    R(8, 4, 12, 1, 'white'); R(8, 5, 12, 1, 'steel')
    # ---- 拉出来的一段胶带（半透明灰蓝），从刀口往下接到卷上
    R(10, 6, 8, 15, 'strip'); R(10, 6, 1, 15, 'stripDark'); R(17, 6, 1, 15, 'stripDark')
    R(11, 7, 1, 13, 'white')
    # ---- 胶带卷：俯视是长方形，左右灰色方轴头，中间浅蓝；上下两端暗一些，显出圆柱的弧度
    R(5, 26, 3, 15, 'out'); R(20, 26, 3, 15, 'out')         # 轴头描边
    R(6, 27, 2, 13, 'axle'); R(20, 27, 2, 13, 'axle')
    R(6, 27, 1, 13, 'axleLight'); R(21, 27, 1, 13, 'axleLight')
    R(7, 20, 14, 27, 'out')
    R(8, 21, 12, 25, 'tape')
    R(8, 21, 12, 2, 'tapeDark'); R(8, 44, 12, 2, 'tapeDark')   # 上下两端：圆柱转到背面，暗
    R(8, 23, 12, 2, 'tapeMid'); R(8, 42, 12, 2, 'tapeMid')
    R(8, 21, 1, 25, 'white')          # 左侧亮边
    R(19, 21, 1, 25, 'tapeDark')      # 右侧暗边
    R(12, 23, 1, 21, 'white')         # 竖着的一道反光
    # 反光条：随帧上下移动，像在转
    gy = 25 + frame * 4
    R(10, gy, 8, 1, 'white'); R(11, gy + 1, 6, 1, 'white')
    # ---- 圆角：四个角和两只耳朵的顶角去掉
    for (x, y) in [(0, 17), (27, 17), (0, 55), (27, 55), (1, 1), (7, 1), (20, 1), (26, 1)]:
        px[y][x] = None
    for (x, y) in [(1, 54), (26, 54), (2, 2), (6, 2), (21, 2), (25, 2)]:
        P(x, y, 'out')
    # ---- 底部的凹槽
    R(4, 47, 20, 5, 'out'); R(5, 48, 18, 3, 'deep'); R(5, 48, 18, 1, 'dark')
    R(4, 52, 20, 1, 'light')
    return px
for f in range(3):
    px = make(f)
    img = Image.new('RGBA', (W, H))
    for y in range(H):
        for x in range(W):
            if px[y][x]: img.putpixel((x, y), px[y][x] + (255,))
    img.save(f'{sys.argv[1]}/dispenser{f}.png')
    if f == 0:
        big = Image.new('RGBA', (W * 10, H * 10), (0, 0, 0, 255)); big.paste(img.resize((W * 10, H * 10), Image.NEAREST), (0, 0), img.resize((W * 10, H * 10), Image.NEAREST))
        big.save(f'{sys.argv[1]}/dispenser-preview.png')
print('ok')
