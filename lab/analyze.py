"""Reduce local DesktopLab CSVs to relative timestamps and stage measurements."""
import csv
from pathlib import Path
from statistics import mean
from math import ceil
import sys

def read(p):
    with p.open(encoding='utf-8-sig',newline='') as f:
        return list(csv.DictReader(f))

def analyze(folder, markers, out):
    events=read(folder/'events.csv')
    assert events[-1]['event']=='closed', 'Incomplete recording'
    zero=int(events[0]['epoch_ms'])
    stages=read(markers)
    cuts=[int(x['start_ms']) for x in stages]
    assert cuts==sorted(set(cuts)) and cuts[0]==0
    def elapsed(row): return int(row['epoch_ms'])-zero
    load=read(folder/'load.csv')
    assert load and all(r.get('native_count') is not None for r in load)
    out.mkdir(exist_ok=True)
    with (out/'relative.csv').open('x',newline='') as f:
        w=csv.writer(f)
        w.writerow(['ms','dwm_3d_percent','helper_count'])
        for r in load:
            v=r['dwm_3d_x100']
            w.writerow([elapsed(r),int(v)/100 if v else '',int(r['native_count'])])
    with (out/'summary.csv').open('x',newline='') as f:
        w=csv.writer(f)
        w.writerow(['phase','valid_gpu','missing_gpu','mean_dwm_pct','max_helpers','ticks','p95_tick_ms','focused_ticks','activations'])
        for phase,start,end in zip(stages,cuts,cuts[1:]+[elapsed(events[-1])+1]):
            a=[r for r in load if start<=elapsed(r)<end]
            b=[r for r in events if start<=elapsed(r)<end]
            d=[int(r['dwm_3d_x100'])/100 for r in a if r['dwm_3d_x100']]
            ticks=sorted(int(r['value']) for r in b if r['event']=='tick')
            w.writerow([phase['phase'],len(d),len(a)-len(d),round(mean(d),3) if d else '',
                        max((int(r['native_count']) for r in a),default=''),len(ticks),
                        ticks[ceil(len(ticks)*.95)-1] if ticks else '',
                        sum(r['focus']=='1' and r['event']=='tick' for r in b),
                        sum(r['event']=='activated' for r in b)])

if __name__=='__main__':
    analyze(*map(Path,sys.argv[1:]))
