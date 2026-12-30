"""Side views of BridgeProfile's output, one under the other on one scale (needs Pillow).

    python tools/BridgeProfile/draw.py OUT.png "Title" "before=a.json" "after=b.json"
"""
import json
import sys

from PIL import Image, ImageDraw, ImageFont

ROAD, ON_BRIDGE, DECK, GROUND, EARTH, BELOW = (200, 30, 30), (25, 60, 140), (120, 150, 190), (130, 95, 45), (214, 196, 160), (20, 20, 20)
W, H, LEFT, TOP, RIGHT = 1500, 430, 70, 70, 30


def font(size, bold=False):
    for name in (('arialbd.ttf', 'DejaVuSans-Bold.ttf') if bold else ('arial.ttf', 'DejaVuSans.ttf')):
        try:
            return ImageFont.truetype(name, size)
        except OSError:
            pass
    return ImageFont.load_default()


def main():
    out, title = sys.argv[1:3]
    sets = [(a.split('=', 1)[0], json.load(open(a.split('=', 1)[1], encoding='utf-8'))) for a in sys.argv[3:]]
    stations = [p for _, d in sets for p in d['Stations']]
    x0, x1 = min(p['S'] for p in stations), max(p['S'] for p in stations)
    under = [b['H'] for _, d in sets for k in d['Decks'] for b in k['Below']]
    rows = max([len(k['Below']) for _, d in sets for k in d['Decks']] or [0])
    heights = [p[k] for p in stations for k in ('H', 'Ground') if p[k] == p[k]] + under
    lo, hi = min(heights) - 1.2 - 0.35 * rows, max(heights) + 1.5
    sx, sy = (W - LEFT - RIGHT) / (x1 - x0), (H - 70) / (hi - lo)
    im = Image.new('RGB', (W, TOP + len(sets) * H + 50), 'white')
    g = ImageDraw.Draw(im)
    g.text((LEFT, 10), title, font=font(24, True), fill='black')
    g.text((LEFT, 40), f'height (m) over distance along the line (m); heights exaggerated {sy / sx:.0f} times; same scale in all', font=font(16), fill=(70, 70, 70))
    for k, (label, d) in enumerate(sets):
        panel(g, label, d, TOP + k * H, (x0, x1, lo, hi, sx, sy))
    x, y = LEFT, TOP + len(sets) * H + 20
    for colour, text in ((ROAD, 'road or track'), (ON_BRIDGE, 'on the bridge'), (DECK, 'deck down to its underside'),
                         (GROUND, 'leaf ground, before the game cuts or fills it to the road'), (BELOW, 'line passing below')):
        g.rectangle([x, y, x + 22, y + 12], fill=colour)
        g.text((x + 28, y - 2), text, font=font(15), fill='black')
        x += 50 + int(g.textlength(text, font=font(15)))
    im.save(out)
    print(out, im.size)


def panel(g, label, d, top, scale):
    x0, x1, lo, hi, sx, sy = scale

    def X(s): return LEFT + (s - x0) * sx
    def Y(h): return top + 40 + (hi - h) * sy

    for h in range(int(lo) + 1, int(hi) + 1):
        if h % 2 == 0:
            g.line([(LEFT, Y(h)), (W - RIGHT, Y(h))], fill=(225, 225, 225))
            g.text((LEFT - 8, Y(h)), str(h), font=font(14), fill=(90, 90, 90), anchor='rm')
    for s in range(int(x0 // 25) * 25 + 25, int(x1) + 1, 25):
        g.line([(X(s), Y(lo)), (X(s), Y(lo) + 5)], fill=(90, 90, 90))
        if s % 50 == 0:
            g.text((X(s), Y(lo) + 7), str(s), font=font(14), fill=(90, 90, 90), anchor='mt')
    line = d['Stations']
    ground = [(X(p['S']), Y(p['Ground'])) for p in line if p['Ground'] == p['Ground']]
    if ground:
        g.polygon([(ground[0][0], Y(lo))] + ground + [(ground[-1][0], Y(lo))], fill=EARTH)
        g.line(ground, fill=GROUND, width=2)
    for deck in d['Decks']:
        on = [p for p in line if deck['From'] <= p['S'] <= deck['To']]
        g.polygon([(X(p['S']), Y(p['H'])) for p in on] + [(X(p['S']), Y(p['H'] - deck['Depth'])) for p in reversed(on)], fill=DECK, outline=ON_BRIDGE)
    for a, b in zip(line, line[1:]):
        if b['S'] - a['S'] < 1.6:
            g.line([(X(a['S']), Y(a['H'])), (X(b['S']), Y(b['H']))], fill=ON_BRIDGE if a['Bridge'] else ROAD, width=4)
    placed = []
    for b in sorted((b for deck in d['Decks'] for b in deck['Below']), key=lambda b: b['S']):
        half = max(b['Width'] * sx / 2, 4)
        g.rectangle([X(b['S']) - half, Y(b['H']) - 3, X(b['S']) + half, Y(b['H']) + 3], fill=BELOW)
        y = Y(b['H']) + 6
        while any(abs(y - v) < 17 and abs(X(b['S']) - u) < 215 for u, v in placed):
            y += 17
        placed.append((X(b['S']), y))
        g.text((X(b['S']), y), f"{b['Class']} {b['H']:.1f}, clear {b['Clear']:.1f} m", font=font(14, True), fill=BELOW, anchor='mt')
    g.text((LEFT + 8, top + 12), label, font=font(20, True), fill='black')


if __name__ == '__main__':
    main()
