"""usage: summarize.py <base.tsv,base2.tsv,...> [<new.tsv,...>]   median per operation; with two sets also the difference"""
import sys, statistics as st, collections
def load(arg):
    d = collections.OrderedDict()
    for f in arg.split(','):
        for line in open(f):
            n, ms, mb, gc = line.rstrip('\n').split('\t'); d.setdefault(n, []).append((float(ms), float(mb), int(gc)))
    return d
a = load(sys.argv[1]); b = load(sys.argv[2]) if len(sys.argv) > 2 else None
med = lambda v, i=0: st.median(x[i] for x in v)
if not b:
    print(f"{'operation':28}{'n':>4}{'median ms':>11}{'max ms':>10}{'MB':>8}{'gen2':>6}")
    for n, v in a.items(): print(f"{n:28}{len(v):4}{med(v):11.1f}{max(x[0] for x in v):10.1f}{med(v,1):8.1f}{sum(x[2] for x in v):6}")
else:
    print(f"{'operation':28}{'n':>8}{'before ms':>11}{'after ms':>10}{'change':>8}{'MB before':>11}{'MB after':>10}")
    for n, v in a.items():
        if n in b:
            x, y = med(v), med(b[n]); print(f"{n:28}{len(v):4}/{len(b[n]):<3}{x:11.1f}{y:10.1f}{(y-x)/x*100 if x else 0:+7.0f}%{med(v,1):11.1f}{med(b[n],1):10.1f}")
