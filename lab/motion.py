"""Summarize foreground mouse traffic and the independent overlay replay."""
import argparse
from collections import defaultdict
from pathlib import Path
from analyze import read


def intervals(folder):
    rows = read(folder / 'input.csv')
    if not rows or read(folder / 'events.csv')[-1]['event'] != 'closed':
        raise ValueError(f'{folder.name}: incomplete recording')
    groups = defaultdict(list)
    for prev, row in zip(rows, rows[1:]):
        span = int(row['span_ms'])
        elapsed = int(row['epoch_ms']) - int(prev['epoch_ms'])
        if not 90 <= span <= 150 or abs(elapsed - span) > 10:
            continue
        if not all(r['foreground'] == r['registered'] == '1' for r in (prev, row)):
            continue
        if row['overlays'] != prev['overlays'] or row['overlays'] not in ('0', '2'):
            continue
        active = row['overlays'] == '2'
        if active and (row['owners'] != '1' or not row['thread_cpu_ms']):
            continue
        raw = int(row['raw'])
        if raw == 0 or raw * 1000 >= 600 * span:
            groups[active, raw > 0].append(row)
    return groups


def report(folders):
    for folder in folders:
        for (active, dense), rows in sorted(intervals(folder).items()):
            def total(key):
                return sum(int(r[key]) for r in rows)
            ms = total('span_ms')
            cpu = round(100 * total('thread_cpu_ms') / ms, 2) if active else None
            print(folder.name, 'overlay' if active else 'control', 'dense' if dense else 'quiet',
                  len(rows), ms, total('raw'), cpu, total('gap16'), total('gap32'))


def cleanup(folder):
    """Check visible control and process lifetime independently."""
    window = read(folder / 'input.csv')
    load = read(folder / 'load.csv')
    visible = [int(r['epoch_ms']) for r in window if int(r['overlays']) > 0]
    if not visible:
        return 'no-overlay'
    last = visible[-1]
    tail = [r for r in load if int(r['epoch_ms']) > last]
    if not tail or int(tail[-1]['epoch_ms']) - last < 5000:
        return 'short-tail'
    if any(int(r['overlays']) < 0 for r in window):
        return 'invalid-window-sample'
    late = [r for r in tail if int(r['epoch_ms']) > last + 2000]
    if len(late) < 2 or any(int(b['epoch_ms']) - int(a['epoch_ms']) > 2000
                           for a, b in zip(tail, tail[1:])):
        return 'incomplete-sampling'
    live = [r for r in late if int(r['native_count'])]
    if live:
        return f'helper-present {len(live)}/{len(late)}'
    return f'zero-helpers {len(late)}'


def replay(file):
    mode, rate = file.stem.split('-')[-2:]
    hz = int(rate)
    rows = read(file)
    slots = [int(r['slot']) for r in rows]
    if not slots or slots != sorted(set(slots)) or slots[0] < 0 or slots[-1] >= 9 * hz:
        raise ValueError(f'{file.name}: invalid slots')
    faults = sum(int(r['reordered']) for r in rows)
    wrong = sum(r['ordered'] != '1' for r in rows)
    calls = sum(int(r['issued']) for r in rows)
    setup = sum(int(r.get('setup_calls', 0)) for r in rows)
    unexpected = sum(int(r['issued']) for r in rows if mode == 'guard' and r['reordered'] == '0')
    if faults != 2 or (mode == 'guard' and (wrong or calls - unexpected != 4)):
        raise ValueError(f'{file.name}: ordering regression')
    late = sum(int(r['work_us']) * hz > 1000000 for r in rows)
    print(file.parent.name, mode, hz, len(rows), 9 * hz - len(rows), calls, late, faults, wrong, setup, unexpected)
    if unexpected:
        raise ValueError(f'{file.name}: {unexpected} calls outside induced reorders')


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('folders', type=Path, nargs='+')
    args = parser.parse_args()
    for folder in args.folders:
        if (folder / 'input.csv').is_file():
            print('run mode traffic samples span_ms raw overlay_thread_pct gaps16 gaps32')
            report([folder])
            print(folder.name, 'after-last-overlay', cleanup(folder))
        else:
            files = sorted(folder.glob('[0-9]*-*-*.csv'))
            if not files:
                parser.error(f'{folder.name}: no inputs')
            print('run mode hz slots missed calls over_budget forced wrong setup_calls unexpected_calls')
            for file in files:
                replay(file)
