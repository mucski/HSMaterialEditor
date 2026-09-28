import math, sys
from PIL import Image
out = sys.argv[1]
# Matcap: soft studio-lit sphere, bright top-left key, dim rim - 256x256.
S = 256
img = Image.new('RGB', (S, S))
px = img.load()
for y in range(S):
    for x in range(S):
        nx = (x + 0.5) / S * 2 - 1
        ny = 1 - (y + 0.5) / S * 2
        r2 = nx * nx + ny * ny
        if r2 > 1:
            px[x, y] = (40, 40, 45); continue
        nz = math.sqrt(1 - r2)
        lx, ly, lz = -0.45, 0.55, 0.70
        d = max(0.0, nx * lx + ny * ly + nz * lz)
        spec = max(0.0, d) ** 40
        v = 0.30 + 0.60 * d + 0.45 * spec
        px[x, y] = tuple(min(255, int(v * c)) for c in (235, 232, 240))
img.save(out + '/MatcapDefault.png')
# Toon ramp: 256x4, dark band then a short soft step to light.
R = Image.new('RGB', (256, 4))
rp = R.load()
for x in range(256):
    t = x / 255.0
    v = 0.0 if t < 0.45 else (1.0 if t > 0.55 else (t - 0.45) / 0.10)
    for y in range(4):
        rp[x, y] = (int(255 * v),) * 3
R.save(out + '/ToonRampDefault.png')
print('ok')
