"""Recalculate the evidence using Python 3.10+ and no dependencies."""
import csv
from collections import defaultdict, Counter
from pathlib import Path
from statistics import mean
from lab.check import check as check_wpf
from lab.recheck import recheck

HERE = Path(__file__).resolve().parent


def rows(file):
    with (HERE / file).open(newline='', encoding='utf-8') as f:
        return list(csv.DictReader(f))


def check(ok, why):
    if not ok:
        raise ValueError(why)


def motion():
    samples = rows('data/mouse.csv')
    for hz in (1000, 125):
        selected = [r for r in samples if int(r['setting_hz']) == hz and
                    1000 * int(r['raw']) >= .6 * hz * int(r['span_ms'])]
        ms, raw, cpu, gaps = [sum(int(x[k]) for x in selected)
                             for k in ('span_ms', 'raw', 'thread_cpu_ms', 'gaps16')]
        check(ms > 0 and 0 <= cpu <= ms and raw > 0, 'invalid motion sample')
        print(f'{hz} Hz | {len(selected)} intervals | {raw} events / {ms} ms | '
              f'{1000 * raw / ms:.1f} events/s | {cpu} ms CPU | {100 * cpu / ms:.2f}% | {gaps} gaps >16 ms')


def activation():
    by_trial = defaultdict(list)
    for row in rows('data/activation.csv'):
        if 1500 <= int(row['from_action_ms']) < 9000:
            by_trial[row['trial']].append(row)
    check(len(by_trial) == 5, 'missing activation trials')
    for trial, data in by_trial.items():
        action = data[0]['action']
        check(all(int(x['overlays']) == (0 if action == 'read' else 2) for x in data), trial)
        check(action == 'raise' or not any(int(x['raw_whole_run']) for x in data), 'mouse activity')
        load = [int(x['dwm_3d_x100']) / 100 for x in data]
        print(f'{trial} | {action} | n={len(load)} | DWM 3D mean {mean(load):.2f}% max {max(load):.2f}%')


def pause():
    data = rows('data/pause.csv')
    frames = [(int(r['elapsed_ms']), int(r['overlays'])) for r in data if r['overlays']]
    polls = [(int(r['elapsed_ms']), int(r['helper_cpu_ms'])) for r in data if r['helpers']]
    check(frames[0][1] == frames[-1][1] == 2 and frames[1][0] == 0, 'pause boundaries')
    check(all(count == 0 for _, count in frames[1:-1]), 'visible overlay during pause')
    check(all(0 < b[0]-a[0] <= 150 for a, b in zip(frames, frames[1:])), 'missing overlay polls')
    span = frames[-1][0]
    check(len(polls) == 4 and all(r['helpers'] == '1' for r in data if r['helpers']), 'helper count')
    check(0 < polls[0][0] < polls[-1][0] < span, 'helper poll times')
    elapsed = polls[-1][0] - polls[0][0]
    cpu = polls[-1][1] - polls[0][1]
    print(f'Pause | {span} ms between transitions | {len(polls)} single-helper polls | '
          f'{cpu} ms CPU over {elapsed} ms | {100*cpu/elapsed:.2f}%')


def cleanup():
    grouped = defaultdict(list)
    for r in rows('data/cleanup.csv'):
        grouped[r['trial']].append(r)
    count = 0
    for name, data in grouped.items():
        times = [int(r['after_last_overlay_ms']) for r in data]
        check(times[-1] >= 5000 and all(0 < b-a <= 2000 for a, b in zip(times, times[1:])), name)
        late = [r for r in data if int(r['after_last_overlay_ms']) > 2000]
        check(len(late) >= 2 and all(int(r['helpers']) == 0 for r in late), name)
        count += len(late)
    print(f'{len(grouped)} explicit-reset trials | {count} polls beyond 2 s | zero helpers')


def replay():
    groups = defaultdict(list)
    for r in rows('data/replay.csv'):
        groups[r['run'], r['phase'], r['mode'], int(r['hz'])].append(r)
    check(len(groups) == 21, 'missing replay phase')
    for (run, phase, mode, hz), data in groups.items():
        slots = [int(x['slot']) for x in data]
        check(slots == sorted(set(slots)) and 0 <= slots[0] <= slots[-1] < hz*9, 'slot range')
        faults = [x for x in data if x['reordered'] == '1']
        check(len(faults) == 2 and all(x['issued'] == '2' for x in faults), 'fault count')
        check(all(x['ordered'] == '1' for x in data), 'order failure')
        calls = sum(int(x['issued']) for x in data)
        setup = sum(int(x['setup_calls']) for x in data)
        unexpected = calls - (4 if mode == 'guard' else 2*len(data))
        late = sum(int(x['work_us'])*hz > 1000000 for x in data)
        print(f'{run}/{phase} | {mode} {hz} Hz | slots {len(data)} missed {9*hz-len(data)} | '
              f'calls {calls} setup {setup} extra {unexpected} | over budget {late}')
        if (run, phase) == ('C', '6'):
            check(unexpected == 2 and data[0]['issued'] == '2', 'historical first-slot anomaly')
        else:
            check(unexpected == 0, 'unexpected calls')


def sources():
    index = rows('github.csv')
    counts = Counter(r['type'] for r in index)
    check(len({r['number'] for r in index}) == len(index), 'duplicate GitHub item')
    print(f'GitHub | {counts["PR"]} PR candidates | {counts["issue"]} direct issues | '
          f'{sum(int(r["comments_read"] or 0) for r in index)} comments')
    for r in index:
        if r['comments_read'] and r['comments_read'] != r['comments_reported']:
            print(f'GitHub #{r["number"]} | {r["comments_read"]}/{r["comments_reported"]} comments available')


if __name__ == '__main__':
    recheck(HERE / 'data')
    motion()
    activation()
    pause()
    cleanup()
    replay()
    sources()
    wpf = check_wpf(HERE / 'data/wpf')
    check(wpf['ordered'] and wpf['delivered'] == 144 and
          not any(wpf[k] for k in ('activations', 'focused_events', 'foreground_changes', 'missing', 'extra')),
          'WPF regression')
    print('WPF | 144/144 ordered receipts | zero target activations or observed foreground changes')
