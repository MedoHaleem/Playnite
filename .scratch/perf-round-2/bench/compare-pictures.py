"""usage: compare-pictures.py <a.tsv> <b.tsv>   compares all window pictures of two runs, pixel by pixel"""
import sys, os
from PIL import Image, ImageChops
a, b = map(os.path.abspath, sys.argv[1:3]); bad = 0
assert a != b
def pictures(tsv):
    folder, name = os.path.split(tsv)
    return {f[len(name) + 1:]: os.path.join(folder, f) for f in os.listdir(folder) if f.startswith(name + '.') and f.endswith('.png')}
pa, pb = pictures(a), pictures(b)
if not pa: sys.exit('no pictures for ' + a)
for n in sorted(pa.keys() | pb.keys()):
    if n not in pa or n not in pb: print(f'{n:22} MISSING in', a if n not in pa else b); bad += 1; continue
    x = Image.open(pa[n]).convert('RGB'); y = Image.open(pb[n]).convert('RGB')
    if x.size != y.size: print(f'{n:22} size differs', x.size, y.size); bad += 1; continue
    d = ImageChops.difference(x, y); m = [c.histogram() for c in d.split()]
    worst = max(max(i for i, c in enumerate(h) if c) for h in m)
    count = sum(d.convert('L').point(lambda v: 255 if v else 0).histogram()[255:]) if worst else 0
    print(f'{n:22} differs: {"NO" if worst == 0 else "YES"}  pixels {count}, biggest difference {worst}, area {d.getbbox() or ""}'); bad += worst > 0
sys.exit(bad > 0)
