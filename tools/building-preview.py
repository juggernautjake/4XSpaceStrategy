# ============================================================================================
# BUILDING PREVIEW — every surface structure in every species' architecture, on one sheet
#
#   python tools/building-preview.py [out.png]
#
# Mirrors Assets/Scripts/UI/BuildingArtSpecies.cs (remap, fit, plinth, connectors, motifs, merge masks,
# edge ink, roads) texel for texel, and runs the drawing scripts straight out of BuildingArtScript.cs, so
# what this draws is what the game draws. PNG art is read from Assets/Resources/SpaceAssets/Buildings.
# Painted classes are shown as a merged 3x2 block with a notch (so joins, outer and inner corners all
# show); fixed classes as their site. Needs Pillow.
# ============================================================================================
import os, re, sys
from PIL import Image, ImageDraw

ROOT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..'))
SCRIPTS = os.path.join(ROOT, 'Assets', 'Scripts')
PNGDIR = os.path.join(ROOT, 'Assets', 'Resources', 'SpaceAssets', 'Buildings')
OUT = sys.argv[1] if len(sys.argv) > 1 else os.path.join(ROOT, 'building-preview.png')

def K(r, g, b): return (r, g, b, 255)
CLEAR = (0, 0, 0, 0)

class Px:
    def __init__(s, w, h): s.W, s.H = w, h; s.p = [[CLEAR] * w for _ in range(h)]
    def set(s, x, y, c):
        if 0 <= x < s.W and 0 <= y < s.H: s.p[y][x] = c
    def get(s, x, y): return s.p[y][x] if 0 <= x < s.W and 0 <= y < s.H else CLEAR
    def rect(s, x, y, w, h, c):
        for j in range(y, y + h):
            for i in range(x, x + w): s.set(i, j, c)
    def hline(s, x0, x1, y, c):
        for x in range(min(x0, x1), max(x0, x1) + 1): s.set(x, y, c)
    def vline(s, x, y0, y1, c):
        for y in range(min(y0, y1), max(y0, y1) + 1): s.set(x, y, c)
    def frame(s, x, y, w, h, c):
        s.hline(x, x + w - 1, y, c); s.hline(x, x + w - 1, y + h - 1, c); s.vline(x, y, y + h - 1, c); s.vline(x + w - 1, y, y + h - 1, c)
    def line(s, x0, y0, x1, y1, c):
        dx, dy = abs(x1 - x0), -abs(y1 - y0); sx = 1 if x0 < x1 else -1; sy = 1 if y0 < y1 else -1; err = dx + dy
        for _ in range(512):
            s.set(x0, y0, c)
            if x0 == x1 and y0 == y1: break
            e2 = 2 * err
            if e2 >= dy: err += dy; x0 += sx
            if e2 <= dx: err += dx; y0 += sy
    def disc(s, cx, cy, r, c):
        for y in range(cy - r, cy + r + 1):
            for x in range(cx - r, cx + r + 1):
                if (x - cx) ** 2 + (y - cy) ** 2 <= r * r + r: s.set(x, y, c)
    def ring(s, cx, cy, r, c):
        outer, inner = r * r + r, (r - 1) * (r - 1) + (r - 1)
        for y in range(cy - r, cy + r + 1):
            for x in range(cx - r, cx + r + 1):
                d = (x - cx) ** 2 + (y - cy) ** 2
                if inner < d <= outer: s.set(x, y, c)
    def copy(s):
        n = Px(s.W, s.H); n.p = [row[:] for row in s.p]; return n

def dome(c, cx, base, r, col):
    for y in range(base - r, base + 1):
        for x in range(cx - r, cx + r + 1):
            if (x - cx) ** 2 + (y - base) ** 2 <= r * r + r: c.set(x, y, col)

def ell(c, cx, cy, rx, ry, col):
    if rx < 1 or ry < 1: return
    lim = rx * rx * ry * ry + rx * ry * max(rx, ry)
    for y in range(cy - ry, cy + ry + 1):
        for x in range(cx - rx, cx + rx + 1):
            dx, dy = x - cx, y - cy
            if dx * dx * ry * ry + dy * dy * rx * rx <= lim: c.set(x, y, col)

# ---- palettes (BuildingArtSpecies.cs) -------------------------------------------------------------
PalW = [K(246,248,250), K(218,224,232), K(172,182,198), K(118,128,148)]
PalS = [K(176,192,212), K(126,144,170), K(86,100,126), K(58,68,90)]
PalG = [K(214,248,255), K(128,212,244), K(64,148,206), K(38,90,150)]
PalP = [K(196,194,184), K(164,162,154), K(128,126,120), K(96,94,92)]
PalR = [K(232,76,60), K(156,40,40)]
PalB = [K(176,104,76), K(134,76,56), K(96,54,42)]
PalL = [K(255,226,124), K(255,170,64)]
PalInk = K(22,26,36)
AccentKey, AccentKeyDark = K(64,196,170), K(36,128,112)
# code-drawn colours (BuildingArt.cs)
Ground, GroundDark, Dark = K(58,62,68), K(42,45,50), K(22,24,28)
Grey, LightGrey, White = K(124,130,138), K(178,184,192), K(232,236,240)
Concrete, Steel = K(150,148,138), K(92,120,156)
DarkBrown, Brick, Glass, Cream, Red = K(74,52,32), K(140,82,62), K(118,182,204), K(204,194,170), K(196,62,50)

def S(**k): return k
STYLES = [
  S(name='Terrans', w=PalW, s=PalS, g=PalG, p=PalP, r=PalR, b=PalB, l=PalL, ink=PalInk,
    base0=K(176,176,170), base1=K(150,150,146), base2=K(122,122,120), acc0=K(196,194,184), acc1=K(255,226,124),
    road0=K(84,86,92), road1=K(64,66,72), roadMark=K(250,208,64), rounded=False, livery=(89,255,115)),
  S(name='Aquarii', w=[K(236,244,238),K(200,230,222),K(150,196,190),K(92,140,140)],
    s=[K(244,170,186),K(214,118,150),K(160,74,116),K(104,46,86)],
    g=[K(210,255,244),K(120,240,214),K(52,184,180),K(26,110,128)],
    p=[K(214,200,160),K(186,170,130),K(150,136,104),K(110,100,80)],
    r=[K(204,110,200),K(140,62,140)], b=[K(230,140,170),K(180,96,132),K(120,60,96)], l=[K(140,255,226),K(80,220,255)],
    ink=K(12,30,46), base0=K(96,170,168), base1=K(56,128,134), base2=K(34,90,104), acc0=K(240,140,170), acc1=K(236,240,226),
    road0=K(206,192,156), road1=K(170,152,120), roadMark=K(236,240,226), rounded=True, livery=(89,178,255)),
  S(name='Pyrothians', w=[K(150,138,132),K(118,106,102),K(88,78,76),K(60,52,52)],
    s=[K(92,84,96),K(68,60,74),K(48,42,56),K(32,28,40)],
    g=[K(255,236,160),K(255,184,80),K(232,116,44),K(150,60,30)],
    p=[K(110,96,88),K(88,76,70),K(66,56,52),K(46,38,36)],
    r=[K(236,100,44),K(170,52,30)], b=[K(200,90,50),K(150,60,36),K(100,40,28)], l=[K(255,160,60),K(255,96,40)],
    ink=K(18,10,10), base0=K(92,78,74), base1=K(62,52,52), base2=K(40,32,34), acc0=K(255,128,40), acc1=K(220,70,30),
    road0=K(78,66,64), road1=K(54,44,44), roadMark=K(255,128,40), rounded=False, livery=(255,89,76)),
  S(name='Cryithn', w=[K(240,248,255),K(206,228,248),K(156,190,224),K(100,134,180)],
    s=[K(196,186,236),K(150,138,206),K(104,92,160),K(66,58,112)],
    g=[K(244,222,255),K(206,160,252),K(150,100,228),K(84,54,156)],
    p=[K(220,232,244),K(190,206,226),K(150,170,198),K(110,128,160)],
    r=[K(120,140,196),K(76,92,140)], b=[K(140,160,210),K(100,118,170),K(70,84,128)], l=[K(220,170,255),K(160,230,255)],
    ink=K(18,22,48), base0=K(236,246,255), base1=K(200,222,242), base2=K(152,182,216), acc0=K(130,160,206), acc1=K(206,160,252),
    road0=K(206,224,242), road1=K(160,188,220), roadMark=K(120,150,200), rounded=True, livery=(184,140,230)),
  S(name='Sylvans', w=[K(232,214,168),K(200,170,120),K(156,122,80),K(108,80,52)],
    s=[K(140,200,96),K(96,160,70),K(62,118,52),K(40,80,38)],
    g=[K(240,255,190),K(196,236,120),K(130,190,76),K(76,130,50)],
    p=[K(150,130,96),K(122,104,76),K(96,80,58),K(70,58,42)],
    r=[K(120,196,84),K(64,140,56)], b=[K(176,120,80),K(134,90,58),K(96,62,40)], l=[K(255,236,120),K(255,200,90)],
    ink=K(24,30,16), base0=K(112,160,74), base1=K(80,124,58), base2=K(56,92,42), acc0=K(250,220,110), acc1=K(240,150,200),
    road0=K(146,112,74), road1=K(112,84,56), roadMark=K(112,170,74), rounded=True, livery=(255,140,64)),
]

def rgb(c): return (c[0] << 16) | (c[1] << 8) | c[2]
_remaps = {}
def remap_for(sp):
    if sp in _remaps: return _remaps[sp]
    st = STYLES[sp]; m = {}
    for a, b in ((PalW, st['w']), (PalS, st['s']), (PalG, st['g']), (PalP, st['p']), (PalR, st['r']), (PalB, st['b']), (PalL, st['l'])):
        for i in range(min(len(a), len(b))): m[rgb(a[i])] = b[i]
    m[rgb(PalInk)] = st['ink']
    m[rgb(White)] = st['w'][0]; m[rgb(LightGrey)] = st['w'][2]; m[rgb(Grey)] = st['w'][3]; m[rgb(Cream)] = st['w'][1]
    m[rgb(Concrete)] = st['p'][1]; m[rgb(Steel)] = st['s'][2]; m[rgb(Brick)] = st['b'][1]; m[rgb(Red)] = st['r'][0]
    m[rgb(Glass)] = st['g'][1]; m[rgb(K(40,60,96))] = st['g'][3]; m[rgb(Dark)] = st['ink']; m[rgb(DarkBrown)] = st['b'][2]
    m[rgb(Ground)] = CLEAR; m[rgb(GroundDark)] = CLEAR
    _remaps[sp] = m; return m

# ---- the database (shape + draw mode) out of SurfaceBuilding.cs ------------------------------------
src = open(os.path.join(SCRIPTS, 'Data', 'SurfaceBuilding.cs'), encoding='utf-8').read()
enum_body = re.search(r'enum SurfaceBuildingType\s*\{([\s\S]*?)\n\}', src).group(1)
enum_body = re.sub(r'//[^\n]*', '', enum_body)
TYPES = [t.strip() for t in enum_body.replace('\n', ' ').split(',') if t.strip()]
SHAPE, MODE, SPECIES = {}, {}, {}
for m in re.finditer(r'new SurfaceBuildingInfo\(SurfaceBuildingType\.(\w+),\s*SurfaceBuildingCategory\.\w+,[\s\S]*?S\(([\d,\s]*)\),', src):
    nums = [int(x) for x in m.group(2).split(',') if x.strip()]
    SHAPE[m.group(1)] = [(nums[i], nums[i + 1]) for i in range(0, len(nums), 2)]
for m in re.finditer(r'Drawn\(SurfaceBuildingType\.(\w+),\s*BuildDrawMode\.(\w+),', src): MODE[m.group(1)] = m.group(2)
locals_ = {m.group(1): m.group(2) for m in re.finditer(r'var (\w+) = new SurfaceBuildingInfo\(SurfaceBuildingType\.(\w+)', src)}
for m in re.finditer(r'(\w+)\.requiredSpecies = (\d+);', src):
    if m.group(1) in locals_: SPECIES[locals_[m.group(1)]] = int(m.group(2))

def site_size(t):
    sh = SHAPE.get(t)
    if not sh: return 32
    bw = max(x for x, y in sh) + 1; bh = max(y for x, y in sh) + 1
    return 16 * max(1, min(4, max(bw, bh)))

def is_painted(t):
    if t in ('Road', 'StorageFacility'): return True
    return MODE.get(t, 'Free') not in ('Fixed', 'Square', 'Rectangle')

# ---- the drawing scripts, straight out of BuildingArtScript.cs ------------------------------------
art_src = open(os.path.join(SCRIPTS, 'UI', 'BuildingArtScript.cs'), encoding='utf-8').read()
art_text = re.search(r'const string ArtScript = @"([\s\S]*?)";', art_src).group(1)
COLOURS = {}
for m in re.finditer(r'\{\s*"(\w+)",\s*K\((\d+),\s*(\d+),\s*(\d+)\)\s*\}', art_src):
    COLOURS[m.group(1)] = K(int(m.group(2)), int(m.group(3)), int(m.group(4)))
SCRIPTS_BY = {}
head, body = None, []
for raw in art_text.split('\n'):
    line = raw.strip()
    if line.startswith('@'):
        if head: SCRIPTS_BY[head] = '\n'.join(body)
        head, body = line[1:].strip(), []
    elif head is not None: body.append(line)
if head: SCRIPTS_BY[head] = '\n'.join(body)

def colour(name):
    if name in COLOURS: return COLOURS[name]
    if len(name) == 7 and name[0] == '#': v = int(name[1:], 16); return K((v >> 16) & 255, (v >> 8) & 255, v & 255)
    return K(255, 0, 255)

def run_script(c, text):
    for raw in text.split('\n'):
        line = raw.split(';')[0].strip()
        if not line: continue
        tok = line.split()
        start, reps, ddx, ddy = 0, 1, 0, 0
        if tok[0] == 'rep' and len(tok) > 4: reps, ddx, ddy, start = int(tok[1]), int(tok[2]), int(tok[3]), 4
        for i in range(reps): command(c, tok, start, i * ddx, i * ddy)

def command(c, tok, s, ox, oy):
    if len(tok) <= s + 1: return
    op = tok[s]; col = colour(tok[-1])
    A = lambda k: int(tok[s + k]) if s + k < len(tok) - 1 else 0
    if op == 'rect': c.rect(A(1) + ox, A(2) + oy, A(3), A(4), col)
    elif op == 'frame': c.frame(A(1) + ox, A(2) + oy, A(3), A(4), col)
    elif op == 'hl': c.hline(A(1) + ox, A(2) + ox, A(3) + oy, col)
    elif op == 'vl': c.vline(A(1) + ox, A(2) + oy, A(3) + oy, col)
    elif op == 'line': c.line(A(1) + ox, A(2) + oy, A(3) + ox, A(4) + oy, col)
    elif op == 'disc': c.disc(A(1) + ox, A(2) + oy, A(3), col)
    elif op == 'ring': c.ring(A(1) + ox, A(2) + oy, A(3), col)
    elif op == 'ell': ell(c, A(1) + ox, A(2) + oy, A(3), A(4), col)
    elif op == 'dome': dome(c, A(1) + ox, A(2) + oy, A(3), col)
    elif op == 'px': c.set(A(1) + ox, A(2) + oy, col)

# ---- base art, styled sprite ---------------------------------------------------------------------
KIND = {0: 'tile0', 1: 'tile1', 2: 'site', 3: 'slice'}
_base = {}
# A race's art-variant entries ("@Type kind.sylvan") replace the shared drawing for that race
# (C#: BuildingArt.BaseArt(t, kind, sp) via SpeciesEconomy.ArtSuffix). Keep in step with SylvanWays.
ART_SUFFIX = {4: '.sylvan'}
def base_art(t, kind, sp=None):
    suffix = ART_SUFFIX.get(sp)
    if suffix and (t + ' ' + KIND[kind] + suffix) in SCRIPTS_BY:
        k2 = (t, kind, suffix)
        if k2 not in _base:
            n = site_size(t) if kind == 2 else 48 if kind == 3 else 16
            c = Px(n, n); run_script(c, SCRIPTS_BY[t + ' ' + KIND[kind] + suffix])
            _base[k2] = (c, False)
        return _base[k2]
    if (t, kind) in _base: return _base[(t, kind)]
    n = site_size(t) if kind == 2 else 48 if kind == 3 else 16
    c = Px(n, n); png = False
    key = t + ' ' + KIND[kind]
    if key in SCRIPTS_BY: run_script(c, SCRIPTS_BY[key])
    else:
        f = os.path.join(PNGDIR, 'Building_%s_%s.png' % (t, KIND[kind]))
        if os.path.exists(f):
            im = Image.open(f).convert('RGBA')
            if im.size == (n, n):
                for y in range(n):
                    for x in range(n): c.set(x, y, im.getpixel((x, y)))
                png = True
        if not png:   # no fallback port: a magenta block says "missing"
            c.rect(2, 2, n - 4, n - 4, K(255, 0, 255))
    _base[(t, kind)] = (c, png); return c, png

WALLS = set(rgb(v) for v in PalW) | {rgb(White), rgb(LightGrey), rgb(Grey), rgb(Cream)}
def is_wall(p): return rgb(p) in WALLS

def texture(c, wall, sp):
    if sp == 0: return
    st = STYLES[sp]; n, m = c.W, c.H
    for x in range(n):
        capped = False
        for y in range(m):
            if not wall[y * n + x]: continue
            h = H(x * 7 + 3, y * 5 + 11)
            if sp == 1:
                if h % 11 == 0: c.set(x, y, st['g'][1])
            elif sp == 2:
                if h % 23 == 0: c.set(x, y, st['g'][0])
                elif h % 9 == 0: c.set(x, y, st['g'][2])
            elif sp == 3:
                if not capped: c.set(x, y, st['w'][0]); capped = True
                elif h % 17 == 0: c.set(x, y, st['g'][1])
            elif sp == 4:
                if h % 31 == 0: c.set(x, y, st['acc1'])
                elif y * 2 >= m and h % 4 == 0: c.set(x, y, st['s'][1])
                elif h % 13 == 0: c.set(x, y, st['s'][2])

def auto_outline(c, ink):
    mark = []
    for y in range(c.H):
        for x in range(c.W):
            if c.get(x, y)[3] != 0: continue
            if c.get(x - 1, y)[3] > 0 or c.get(x + 1, y)[3] > 0 or c.get(x, y - 1)[3] > 0 or c.get(x, y + 1)[3] > 0: mark.append((x, y))
    for x, y in mark: c.set(x, y, ink)

def fit_axis(d, b0, size, n, stretch):
    if stretch: return b0 + min(size - 1, int((d + 0.5) * size / n))
    s = d - (n - size) // 2
    return -1 if s < 0 or s >= size else b0 + s

def fit(src):
    n, m = src.W, src.H
    xs = [x for y in range(m) for x in range(n) if src.get(x, y)[3] > 0]
    ys = [y for y in range(m) for x in range(n) if src.get(x, y)[3] > 0]
    if not xs: return src
    x0, x1, y0, y1 = min(xs), max(xs), min(ys), max(ys)
    bw, bh = x1 - x0 + 1, y1 - y0 + 1
    sx, sy = bw * 8 >= n * 7, bh * 8 >= m * 7
    dst = Px(n, m)
    for y in range(m):
        ry = fit_axis(y, y0, bh, m, sy)
        if ry < 0: continue
        for x in range(n):
            rx = fit_axis(x, x0, bw, n, sx)
            if rx < 0: continue
            p = src.get(rx, ry)
            if p[3] > 0: dst.set(x, y, p)
    return dst

_styled = {}
def styled_sprite(t, kind, sp, do_fit):
    k = (t, kind, sp, do_fit)
    if k in _styled: return _styled[k]
    base, png = base_art(t, kind, sp); mp = remap_for(sp)
    c = Px(base.W, base.H); wall = [False] * (base.W * base.H)
    for y in range(base.H):
        for x in range(base.W):
            p = base.get(x, y)
            if p[3] == 0: continue
            if p[3] < 255 and p[0] <= 12 and p[1] <= 14 and p[2] <= 20: continue
            q = mp.get(rgb(p))
            if q is not None:
                if q[3] == 0: continue
                c.set(x, y, (q[0], q[1], q[2], p[3]))
            else: c.set(x, y, p)
            wall[y * base.W + x] = is_wall(p)
    if not png: auto_outline(c, STYLES[sp]['ink'])
    texture(c, wall, sp)
    r = fit(c) if do_fit else c
    _styled[k] = r; return r

# ---- plinth ----------------------------------------------------------------------------------------
def H(x, y):
    h = (x * 374761393 + y * 668265263) & 0xffffffff
    h = ((h ^ (h >> 13)) * 1274126177) & 0xffffffff
    h ^= h >> 16
    return h & 0x7fffffff

def plinth_texel(st, sp, x, y):
    h = H(x, y)
    if sp == 1:
        if h % 53 == 0: return st['acc0']
        if h % 59 == 0: return st['acc1']
        if h % 7 == 0: return st['base0']
        if h % 5 == 0: return st['base2']
        return st['base1']
    if sp == 2:
        if (x + 2 * y) % 17 == 0 and h % 3 == 0: return st['acc0'] if h % 2 == 0 else st['acc1']
        if h % 9 == 0: return st['base0']
        if h % 4 == 0: return st['base2']
        return st['base1']
    if sp == 3:
        if h % 37 == 0: return st['acc1']
        if h % 11 == 0: return st['base2']
        if (x - y + 64) % 7 == 0: return st['base1']
        return st['base0']
    if sp == 4:
        if h % 41 == 0: return st['acc0']
        if h % 43 == 0: return st['acc1']
        if h % 7 == 0: return st['base2']
        if h % 3 == 0: return st['base0']
        return st['base1']
    if (x & 7) == 0 or (y & 7) == 0: return st['base2']
    if h % 13 == 0: return st['base0']
    return st['base1']

ML, MR, MD, MU, MUL, MUR, MDL, MDR = 1, 2, 4, 8, 16, 32, 64, 128
def normalise(m):
    if (m & (ML | MU)) != (ML | MU): m &= ~MUL
    if (m & (MR | MU)) != (MR | MU): m &= ~MUR
    if (m & (ML | MD)) != (ML | MD): m &= ~MDL
    if (m & (MR | MD)) != (MR | MD): m &= ~MDR
    return m

def connector(c, st, sp, x0, y0, x1, y1):
    c.rect(x0, y0, x1 - x0 + 1, y1 - y0 + 1, st['base2'])
    glow = st['acc0'] if sp == 2 else st['g'][2] if sp == 1 else st['acc0'] if sp == 3 else K(120,86,52) if sp == 4 else st['s'][2]
    if x1 - x0 >= y1 - y0: c.hline(x0, x1, y0, glow)
    else: c.vline(x0, y0, y1, glow)

def motif(c, st, sp, x, y):
    if sp == 1: c.disc(x + 1, y + 1, 1, st['acc1']); c.set(x, y, st['w'][0]); c.set(x + 2, y + 2, st['acc0'])
    elif sp == 2: c.set(x + 1, y, st['g'][0]); c.vline(x + 1, y + 1, y + 2, st['g'][1]); c.set(x, y + 2, st['g'][2]); c.set(x + 2, y + 2, st['g'][2])
    elif sp == 3: c.vline(x + 1, y, y + 2, st['w'][0]); c.set(x, y + 2, st['w'][2]); c.set(x + 2, y + 2, st['g'][1])
    elif sp == 4: c.set(x, y + 1, st['s'][0]); c.set(x + 1, y, st['s'][0]); c.set(x + 2, y + 1, st['s'][2]); c.set(x + 1, y + 1, st['acc0'])
    else: c.set(x + 1, y + 1, st['s'][2]); c.set(x + 1, y, st['l'][0])

def draw_plinth(c, sp, mask):
    st = STYLES[sp]; n, m = c.W, c.H
    for y in range(m):
        for x in range(n): c.set(x, y, plinth_texel(st, sp, x, y))
    if not mask & MU: c.hline(1, n - 2, 1, st['base0'])
    if not mask & ML: c.vline(1, 1, m - 2, st['base0'])
    if not mask & MD: c.hline(1, n - 2, m - 2, st['base2'])
    if not mask & MR: c.vline(n - 2, 1, m - 2, st['base2'])
    mid = n // 2
    if mask & ML: connector(c, st, sp, 0, mid - 1, mid, mid)
    if mask & MR: connector(c, st, sp, mid - 1, mid - 1, n - 1, mid)
    if mask & MU: connector(c, st, sp, mid - 1, 0, mid, mid)
    if mask & MD: connector(c, st, sp, mid - 1, mid - 1, mid, m - 1)
    if not mask & (ML | MU): motif(c, st, sp, 2, 2)
    if not mask & (MR | MD): motif(c, st, sp, n - 5, m - 5)

def same(a, b): return a[0] == b[0] and a[1] == b[1] and a[2] == b[2]

def extend(s, ex, ey, bx, by, ix, iy, ink):
    e, inner = s.get(ex, ey), s.get(ix, iy)
    if e[3] == 0 or inner[3] == 0: return
    if not same(e, ink) or same(inner, ink): return
    s.set(ex, ey, inner)
    if s.get(bx, by)[3] > 0: s.set(bx, by, inner)

def join_edges(s, mask, ink):
    n, m = s.W, s.H
    for i in range(m):
        if mask & ML: extend(s, 0, i, 1, i, 2, i, ink)
        if mask & MR: extend(s, n - 1, i, n - 2, i, n - 3, i, ink)
    for i in range(n):
        if mask & MU: extend(s, i, 0, i, 1, i, 2, ink)
        if mask & MD: extend(s, i, m - 1, i, m - 2, i, m - 3, ink)

def over(dst, src):
    for y in range(dst.H):
        for x in range(dst.W):
            p = src.get(x, y)
            if p[3] == 0: continue
            if p[3] == 255: dst.set(x, y, p); continue
            q = dst.get(x, y); k = p[3] / 255.0
            dst.set(x, y, (int(q[0] + (p[0] - q[0]) * k), int(q[1] + (p[1] - q[1]) * k), int(q[2] + (p[2] - q[2]) * k), 255))

def finish_edges(c, sp, mask):
    st = STYLES[sp]; n, m = c.W, c.H; ink = st['ink']
    if not mask & MU: c.hline(0, n - 1, 0, ink)
    if not mask & MD: c.hline(0, n - 1, m - 1, ink)
    if not mask & ML: c.vline(0, 0, m - 1, ink)
    if not mask & MR: c.vline(n - 1, 0, m - 1, ink)
    if st['rounded']:
        if not mask & (ML | MU): c.set(0, 0, CLEAR); c.set(1, 1, ink)
        if not mask & (MR | MU): c.set(n - 1, 0, CLEAR); c.set(n - 2, 1, ink)
        if not mask & (ML | MD): c.set(0, m - 1, CLEAR); c.set(1, m - 2, ink)
        if not mask & (MR | MD): c.set(n - 1, m - 1, CLEAR); c.set(n - 2, m - 2, ink)
    if (mask & (ML | MU)) == (ML | MU) and not mask & MUL: c.set(0, 0, ink)
    if (mask & (MR | MU)) == (MR | MU) and not mask & MUR: c.set(n - 1, 0, ink)
    if (mask & (ML | MD)) == (ML | MD) and not mask & MDL: c.set(0, m - 1, ink)
    if (mask & (MR | MD)) == (MR | MD) and not mask & MDR: c.set(n - 1, m - 1, ink)

def compose(t, kind, sp, mask):
    spr = styled_sprite(t, kind, sp, True)
    c = Px(spr.W, spr.H); draw_plinth(c, sp, mask)
    top = spr
    if mask & (ML | MR | MU | MD): top = spr.copy(); join_edges(top, mask, STYLES[sp]['ink'])
    over(c, top); finish_edges(c, sp, mask); return c

def livery(c, sp):
    lc = STYLES[sp]['livery']; dark = tuple(int(v * 0.62) for v in lc)
    for y in range(c.H):
        for x in range(c.W):
            p = c.get(x, y)
            if p[3] == 0: continue
            if same(p, AccentKey): c.set(x, y, (lc[0], lc[1], lc[2], p[3]))
            elif same(p, AccentKeyDark): c.set(x, y, (dark[0], dark[1], dark[2], p[3]))
    return c

def road_at(x, y, mask):
    if not mask & (ML | MR | MU | MD): return (x * 2 - 15) ** 2 + (y * 2 - 15) ** 2 <= 120
    if 5 <= x <= 10 and 5 <= y <= 10: return True
    if mask & ML and x <= 10 and 5 <= y <= 10: return True
    if mask & MR and x >= 5 and 5 <= y <= 10: return True
    if mask & MU and y <= 10 and 5 <= x <= 10: return True
    if mask & MD and y >= 5 and 5 <= x <= 10: return True
    return False

def draw_road(sp, mask):
    st = STYLES[sp]; c = Px(16, 16)
    for y in range(16):
        for x in range(16):
            if not road_at(x, y, mask): continue
            edge = False
            for k in range(4):
                nx = x + (-1 if k == 0 else 1 if k == 1 else 0); ny = y + (-1 if k == 2 else 1 if k == 3 else 0)
                if nx < 0 or ny < 0 or nx > 15 or ny > 15: continue
                if not road_at(nx, ny, mask): edge = True; break
            col = st['ink'] if edge else st['road1'] if (x in (5, 10) or y in (5, 10)) else st['road0']
            if not edge and H(x, y) % 17 == 0: col = st['road1']
            c.set(x, y, col)
    for i in range(16):
        if (i & 3) >= 2: continue
        if (mask & ML and i <= 7) or (mask & MR and i >= 8):
            p = c.get(i, 7)
            if p[3] > 0 and not same(p, st['ink']): c.set(i, 7, st['roadMark'])
        if (mask & MU and i <= 7) or (mask & MD and i >= 8):
            p = c.get(7, i)
            if p[3] > 0 and not same(p, st['ink']): c.set(7, i, st['roadMark'])
    return c

def storage_full(sp):
    s = styled_sprite('StorageFacility', 3, sp, False)
    full = Px(48, 48); draw_plinth(full, sp, 0); over(full, s); return full

def storage_joined(sp, m4):
    full = storage_full(sp)
    l, r, d, u = m4 & 1, m4 & 2, m4 & 4, m4 & 8
    dst = Px(16, 16)
    for qy in range(2):
        for qx in range(2):
            col = (1 if l else 0) if qx == 0 else (1 if r else 2)
            row = (1 if u else 0) if qy == 0 else (1 if d else 2)
            for y in range(8):
                for x in range(8): dst.set(qx * 8 + x, qy * 8 + y, full.get(col * 16 + qx * 8 + x, row * 16 + qy * 8 + y))
    return dst

def variant(cx, cy):
    h = ((cx * 73856093) & 0xffffffff) ^ ((cy * 19349663) & 0xffffffff)
    h ^= h >> 13; h = (h * 0x5bd1e995) & 0xffffffff; h ^= h >> 15
    return h & 1

# ---- the sheet -------------------------------------------------------------------------------------
BLOCK = {(0, 0), (1, 0), (2, 0), (0, 1), (1, 1), (2, 1), (2, 2)}   # map y up: a 3x2 slab plus one, for an inner corner

def painted_block(t, sp):
    """A merged block, as an image (map y up -> image rows down)."""
    xs = [x for x, y in BLOCK]; ys = [y for x, y in BLOCK]
    W, Hh = max(xs) + 1, max(ys) + 1
    img = Image.new('RGBA', (W * 16, Hh * 16), (0, 0, 0, 0))
    for (x, y) in BLOCK:
        has = lambda dx, dy: (x + dx, y + dy) in BLOCK
        mask = (ML if has(-1, 0) else 0) | (MR if has(1, 0) else 0) | (MD if has(0, -1) else 0) | (MU if has(0, 1) else 0)
        if t == 'Road': tile = draw_road(sp, mask)
        elif t == 'StorageFacility': tile = livery(storage_joined(sp, mask), sp)
        else:
            mask |= (MUL if has(-1, 1) else 0) | (MUR if has(1, 1) else 0) | (MDL if has(-1, -1) else 0) | (MDR if has(1, -1) else 0)
            tile = livery(compose(t, variant(x + 7, y + 3), sp, normalise(mask)), sp)
        img.alpha_composite(to_image(tile), (x * 16, (Hh - 1 - y) * 16))
    return img

def to_image(c):
    im = Image.new('RGBA', (c.W, c.H))
    im.putdata([c.p[y][x] for y in range(c.H) for x in range(c.W)])
    return im

def cell_image(t, sp):
    if is_painted(t): return painted_block(t, sp)
    return to_image(livery(compose(t, 2, sp, 0), sp))

def main():
    show = [t for t in TYPES if t != 'StorageDepot']
    SC, CELLW, CELLH, LABEL = 3, 64, 64, 150
    cols = len(STYLES)
    sheet = Image.new('RGBA', (LABEL + cols * (CELLW * SC + 12), 40 + len(show) * (CELLH * SC + 10)), (34, 38, 44, 255))
    d = ImageDraw.Draw(sheet)
    for i, st in enumerate(STYLES): d.text((LABEL + i * (CELLW * SC + 12) + 8, 12), st['name'], fill=(230, 230, 230))
    for r, t in enumerate(show):
        y0 = 40 + r * (CELLH * SC + 10)
        tag = t + ('  [%s only]' % STYLES[SPECIES[t]]['name'] if t in SPECIES else '')
        d.text((8, y0 + 8), tag, fill=(220, 220, 220)); d.text((8, y0 + 24), MODE.get(t, 'Free'), fill=(150, 160, 170))
        for i in range(cols):
            if t in SPECIES and SPECIES[t] != i: continue
            x0 = LABEL + i * (CELLW * SC + 12)
            bg = Image.new('RGBA', (CELLW, CELLH), (96, 120, 78, 255))
            im = cell_image(t, i)
            bg.alpha_composite(im, ((CELLW - im.width) // 2, (CELLH - im.height) // 2))
            sheet.alpha_composite(bg.resize((CELLW * SC, CELLH * SC), Image.NEAREST), (x0, y0))
    sheet.save(OUT)
    print('wrote', OUT, sheet.size, len(show), 'types')

if __name__ == '__main__': main()
