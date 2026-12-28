import csv, sys, statistics, math, json
from pathlib import Path
from collections import Counter

def check(path):
    def read(file):
        with (path/file).open(encoding='utf-8-sig',newline='') as fp:
            return list(csv.DictReader(fp))
    events,calls,load=map(read,['events.csv','calls.csv','load.csv'])
    def ms(x): return int(x['epoch_ms'])
    if not calls or events[-1]['event']!='closed' or [x['phase'] for x in calls if x['phase'] not in ('A','B')]!=['setup','idle','idle']:
        raise ValueError('incomplete trial or safety stop')
    pairs=[x for x in calls if x['phase'] in ('A','B')]
    expected=['A%02d'%i for i in range(24)]+['B%02d'%(i%100) for i in range(120)]
    def get(kind):return [x for x in events if x['event']==kind]
    delivered=get('delivered')
    tokens=[x['value'] for x in delivered]
    missing=sum((Counter(expected)-Counter(tokens)).values())
    extra=sum((Counter(tokens)-Counter(expected)).values())
    ordered=([x['token'] for x in pairs]==expected==tokens==[x['value'] for x in get('value')]
             and [x['value'] for x in get('click')]==list(map(str,range(1,145)))
             and [x['event'] for x in events if x['event'] in ('value','click','delivered')]==['value','click','delivered']*144)
    result=dict(values=len(get('value')),clicks=len(get('click')),delivered=len(tokens),missing=missing,extra=extra,
                ordered=ordered,activations=len(get('activated')),focused_events=sum(int(x['focus']) for x in events),
                foreground_changes=sum(int(x['foreground_changed']) for x in pairs))
    def pct(lst):return sorted(lst)[math.ceil(.95*len(lst))-1] if lst else None
    idle=[ms(x) for x in calls if x['phase']=='idle']
    for name,start,end in [('before',ms(events[0]),ms(calls[0])),('A',ms(pairs[0]),idle[0]),
                           ('between',idle[0],ms(next(x for x in pairs if x['phase']=='B'))),
                           ('B',ms(next(x for x in pairs if x['phase']=='B')),idle[1]),('after',idle[1],ms(events[-1]))]:
        ticks=[int(x['value']) for x in get('tick') if start<=ms(x)<end]
        gpu=[int(x['dwm_3d_x100'])/100 for x in load if start<=ms(x)<end and x['dwm_3d_x100']]
        delays=[ms(d)-ms(p) for p,d in zip(pairs,delivered) if p['phase']==name] if ordered else []
        result[name]=dict(n_gpu=len(gpu),dwm_pct=round(statistics.mean(gpu),2) if gpu else None,
                          tick_p95=pct(ticks),max_tick=max(ticks,default=None),delivery_p95=pct(delays))
    return result

if __name__=='__main__':
    result=check(Path(sys.argv[1]))
    print(json.dumps(result,indent=2))
    if not result['ordered'] or result['activations'] or result['focused_events']:sys.exit(1)
