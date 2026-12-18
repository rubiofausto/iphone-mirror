# 生成程序图标 src\app.ico：深色圆角底 + 两个叠在一起的圆角方框（屏幕镜像的意思）
# 用法：python tools\make_icon.py
from pathlib import Path
from PIL import Image, ImageDraw

S = 1024  # 先画大图再缩小，边缘更平滑


def rounded(d, box, r, **kw):
    d.rounded_rectangle(box, radius=r, **kw)


def make():
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))

    # 底板：白色（极浅的竖向渐变）圆角方形，同 iPhone 屏幕镜像“已连接”状态
    bg = Image.new("RGBA", (S, S))
    top, bot = (255, 255, 255), (238, 238, 242)
    for y in range(S):
        t = y / (S - 1)
        c = tuple(round(top[i] + (bot[i] - top[i]) * t) for i in range(3))
        ImageDraw.Draw(bg).line([(0, y), (S, y)], fill=c + (255,))
    mask = Image.new("L", (S, S), 0)
    rounded(ImageDraw.Draw(mask), (40, 40, S - 40, S - 40), 225, fill=255)
    img.paste(bg, (0, 0), mask)
    # 白底在白色桌面上要有边界：画一圈极淡的灰边
    rounded(ImageDraw.Draw(img), (40, 40, S - 40, S - 40), 225, outline=(210, 210, 216, 255), width=6)

    w = 56          # 线宽
    r = 84          # 方框圆角
    white = (0, 122, 255, 255)   # 苹果系统蓝
    back_box = (200, 250, 680, 610)
    front_box = (344, 414, 824, 774)
    gap = 44        # 前框与后框之间留的空隙

    # 后框：描边，被前框挡住的部分（含空隙）擦掉
    back = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    rounded(ImageDraw.Draw(back), back_box, r, outline=white, width=w)
    cut = Image.new("L", (S, S), 255)
    g = gap
    rounded(ImageDraw.Draw(cut), (front_box[0] - g, front_box[1] - g, front_box[2] + g, front_box[3] + g), r + g, fill=0)
    back.putalpha(Image.composite(back.getchannel("A"), Image.new("L", (S, S), 0), cut))
    back_layer = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    back_layer.paste(back, (0, 0), back)
    # 后框稍微淡一点，有前后层次
    a = back_layer.getchannel("A").point(lambda v: v * 0.72)
    back_layer.putalpha(a)
    img = Image.alpha_composite(img, back_layer)

    # 前框：描边
    front = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    rounded(ImageDraw.Draw(front), front_box, r, outline=white, width=w)
    img = Image.alpha_composite(img, front)
    return img


if __name__ == "__main__":
    out = Path(__file__).resolve().parent.parent / "src" / "app.ico"
    icon = make()
    icon.save(out, sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])
    icon.resize((256, 256), Image.LANCZOS).save(out.with_name("app_preview.png"))
    print("OK ->", out)
