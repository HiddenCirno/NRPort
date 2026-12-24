#!/usr/bin/env python3
"""Independent read-back validation for the generated Nightreign Wwise v135 bank."""
import struct
import sys

TYPE_NAMES = {2: 'Sound', 3: 'Action', 4: 'Event', 5: 'RandomSequence', 7: 'ActorMixer', 14: 'Attenuation'}


def fnv1(name):
    h = 2166136261
    for b in name.lower().encode('utf-8'):
        h = (h * 16777619) & 0xFFFFFFFF
        h ^= b
    return h


def expect(cond, msg):
    if not cond:
        raise AssertionError(msg)


def parse_chunks(d):
    pos = 0
    chunks = []
    while pos + 8 <= len(d):
        cid = d[pos:pos + 4]
        sz = struct.unpack_from('<I', d, pos + 4)[0]
        expect(pos + 8 + sz <= len(d), f'chunk {cid} overruns bank')
        chunks.append((cid, d[pos + 8:pos + 8 + sz]))
        pos += 8 + sz
    expect(pos == len(d), 'trailing bytes after chunks')
    return chunks


def validate(path, expected_sound_ids=None):
    d = open(path, 'rb').read()
    chunks = parse_chunks(d)
    ids = [c[0] for c in chunks]
    print('chunks:', [(c[0].decode('latin1'), len(c[1])) for c in chunks])
    expect(ids == [b'BKHD', b'DIDX', b'DATA', b'HIRC'], f'chunk order {ids}')
    ch = dict(chunks)
    ver, bank_id, a, b, c = struct.unpack_from('<5I', ch[b'BKHD'], 0)
    expect(ver == 135 and a == 0x17705D3E and b == 0x10 and c == 0x772, f'bkhd fields {ver} {a:#x} {b} {c}')

    # DIDX / DATA
    didx = ch[b'DIDX']
    expect(len(didx) % 12 == 0, 'DIDX size')
    media = {}
    offs = []
    for i in range(len(didx) // 12):
        mid, off, size = struct.unpack_from('<3I', didx, i * 12)
        expect(mid not in media, f'duplicate media {mid}')
        expect(off % 16 == 0, f'media {mid} offset {off} unaligned')
        expect(off + size <= len(ch[b'DATA']), f'media {mid} out of DATA')
        expect(size >= 64, f'media {mid} too small')
        w = ch[b'DATA'][off:off + size]
        expect(w[:4] == b'RIFF' and w[8:12] == b'WAVE', f'media {mid} not RIFF WAVE')
        expect(struct.unpack_from('<I', w, 4)[0] == len(w) - 8, f'media {mid} RIFF size')
        # fmt chunk
        expect(w[12:16] == b'fmt ' and struct.unpack_from('<I', w, 16)[0] == 0x18, f'media {mid} fmt')
        fmt, chans, rate, avg, align, bits, cb, valid, cfg = struct.unpack_from('<HHIIHHHHI', w, 20)
        expect(fmt == 0xFFFE and bits == 16 and valid == 16 and cb == 6, f'media {mid} fmt values')
        expect(avg == rate * chans * 2 and align == chans * 2, f'media {mid} rate/align')
        # JUNK then data
        expect(w[44:48] == b'JUNK' and struct.unpack_from('<I', w, 48)[0] == 4, f'media {mid} JUNK')
        expect(w[56:60] == b'data', f'media {mid} data tag')
        dlen = struct.unpack_from('<I', w, 60)[0]
        expect(64 + dlen + (dlen & 1) == len(w), f'media {mid} data size {dlen} vs {len(w)}')
        media[mid] = (off, size, chans, rate, dlen)
        offs.append(off)
    expect(offs == sorted(offs), 'DATA offsets not monotonic')
    mids = list(media.keys())
    expect(mids == sorted(mids), 'DIDX media ids not sorted ascending')
    print(f'DIDX/DATA ok: media={len(media)}, data={len(ch[b"DATA"])}')

    # HIRC
    h = ch[b'HIRC']
    n = struct.unpack_from('<I', h, 0)[0]
    q = 4
    objs = []
    for i in range(n):
        t = h[q]
        sz = struct.unpack_from('<I', h, q + 1)[0]
        b = h[q + 5:q + 5 + sz]
        expect(len(b) == sz, f'HIRC obj {i} overrun')
        objs.append((t, struct.unpack_from('<I', b, 0)[0], b, i))
        q += 5 + sz
    expect(q == len(h), f'HIRC trailing bytes {len(h) - q}')
    counts = {}
    id_pos = {}
    for t, oid, b, idx in objs:
        expect(oid not in id_pos, f'duplicate HIRC id {oid:#x}')
        id_pos[oid] = idx
        counts[t] = counts.get(t, 0) + 1
    print('HIRC objects:', {TYPE_NAMES.get(k, k): v for k, v in sorted(counts.items())})

    sounds = {}
    containers = {}
    mixers = {}
    atts = set()
    actions = {}
    events = {}
    for t, oid, b, idx in objs:
        if t == 2:
            plug = struct.unpack_from('<I', b, 4)[0]
            stype = b[8]
            src = struct.unpack_from('<I', b, 9)[0]
            mem = struct.unpack_from('<I', b, 13)[0]
            parent = struct.unpack_from('<I', b, 25)[0]
            expect(plug == 0x00010001, f'sound {oid:#x} plugin {plug:#x}')
            expect(stype == 0, f'sound {oid:#x} stream type {stype}')
            expect(src in media, f'sound {oid:#x} source {src} not in DIDX')
            expect(mem == media[src][1], f'sound {oid:#x} memsize {mem} != media {media[src][1]}')
            sounds[oid] = (src, parent, idx)
        elif t == 5:
            cid = oid
            parent = struct.unpack_from('<I', b, 11)[0]
            cnt = struct.unpack_from('<I', b, 88)[0]
            p = 92
            children = list(struct.unpack_from(f'<{cnt}I', b, p))
            p += 4 * cnt
            wcnt = struct.unpack_from('<H', b, p)[0]
            p += 2
            expect(wcnt == cnt, f'container {cid:#x} weight count {wcnt} != {cnt}')
            weights = []
            for _ in range(cnt):
                cid2, w = struct.unpack_from('<II', b, p)
                weights.append((cid2, w))
                p += 8
            expect(p == len(b), f'container {cid:#x} trailing bytes {len(b)-p}')
            expect([x[0] for x in weights] == children, f'container {cid:#x} playlist mismatch')
            containers[cid] = (parent, children, idx)
        elif t == 7:
            mixers[oid] = (b, idx)
        elif t == 14:
            atts.add(oid)
        elif t == 3:
            atype = struct.unpack_from('<H', b, 4)[0]
            target = struct.unpack_from('<I', b, 6)[0]
            actions[oid] = (atype, target, b, idx)
        elif t == 4:
            cnt = b[4]
            aids = list(struct.unpack_from(f'<{cnt}I', b, 5))
            expect(5 + 4 * cnt == len(b), f'event {oid:#x} length')
            events[oid] = (aids, idx)

    print(f'parsed: sounds={len(sounds)} containers={len(containers)} mixers={len(mixers)} att={len(atts)} actions={len(actions)} events={len(events)}')

    # root mixer references
    expect(len(mixers) == 2, 'expected 2 mixers')
    root_id = [oid for oid in mixers if struct.unpack_from('<I', mixers[oid][0], 0)[0] == oid and
               len(mixers[oid][0]) > 8 and struct.unpack_from('<I', mixers[oid][0], len(mixers[oid][0]) - 8)[0] == 1]
    expect(len(root_id) == 1, f'root mixer find {root_id}')
    root_id = root_id[0]
    root_b = mixers[root_id][0]
    child_mixer = struct.unpack_from('<I', root_b, len(root_b) - 4)[0]
    expect(child_mixer in mixers, 'root mixer child mixer missing')
    # attenuation refs resolve
    for oid, (b, idx) in mixers.items():
        found = [a for a in atts if struct.pack('<I', a) in b]
        expect(found, f'mixer {oid:#x} has no attenuation reference')
    # structure order checks: each sound before its container; containers before mixer0 < mixer1 < actions/events
    max_cont = max(v[2] for v in containers.values())
    expect(max_cont < mixers[child_mixer][1] < mixers[root_id][1], 'containers/mixers order')
    last_mixer = max(v[1] for v in mixers.values())
    min_act = min(v[3] for v in actions.values())
    expect(last_mixer < min_act, 'mixers not before actions')
    # parent ordering: every child before parent
    for sid, (src, parent, idx) in sounds.items():
        expect(parent in containers, f'sound {sid:#x} parent {parent:#x} missing')
        expect(id_pos[parent] > idx, f'sound {sid:#x} not before container parent')
    for cid, (parent, children, idx) in containers.items():
        expect(parent in mixers, f'container {cid:#x} parent {parent:#x} missing')
        expect(id_pos[parent] > idx, f'container {cid:#x} parent not after child')
        for s in children:
            expect(s in sounds, f'container {cid:#x} child sound {s:#x} missing')
            expect(sounds[s][1] == cid, f'container {cid:#x} sound {s:#x} parent mismatch')
    # mixer hierarchy: child mixer0 lists containers; root lists mixer0
    m0_head = mixers[child_mixer][0]
    cnt = struct.unpack_from('<I', m0_head, 45)[0]
    expect(len(m0_head) == 49 + 4 * cnt, f'mixer0 len {len(m0_head)} count {cnt}')
    m0_children = list(struct.unpack_from(f'<{cnt}I', m0_head, 49))
    expect(sorted(m0_children) == sorted(containers.keys()), 'mixer0 children != containers')
    for cid, (parent, children, idx) in containers.items():
        expect(parent == child_mixer, f'container {cid:#x} parent {parent:#x} != {child_mixer:#x}')
    expect(struct.unpack_from('<I', root_b, len(root_b) - 4)[0] == child_mixer, 'root child mismatch')

    # every action target resolves; every event -> action -> target; media reachable
    reachable_media = set()
    play_count = stop_count = 0
    for aid, (atype, target, b, idx) in actions.items():
        expect(target in containers, f'action {aid:#x} target {target:#x} not container')
        expect(id_pos[aid] < len(objs), 'action pos')
    for eid, (aids, idx) in events.items():
        expect(len(aids) >= 1, f'event {eid:#x} no action')
        for aid in aids:
            expect(aid in actions, f'event {eid:#x} action {aid:#x} missing')
            atype, target = actions[aid][0], actions[aid][1]
            if atype == 0x0403:
                play_count += 1
            elif atype == 0x0103:
                stop_count += 1
            for s in containers[target][1]:
                reachable_media.add(sounds[s][0])
    expect(play_count == len(containers) and stop_count == len(containers),
           f'play/stop counts {play_count}/{stop_count} vs {len(containers)}')
    expect(reachable_media == set(media.keys()) - (set(media.keys()) - reachable_media), 'unreachable check')
    print(f'graph ok: play={play_count} stop={stop_count} reachable_media={len(reachable_media)}/{len(media)}')
    expect(reachable_media == set(media.keys()), f'unreferenced media: {len(set(media.keys()) - reachable_media)}')

    if expected_sound_ids is not None:
        missing = []
        for sid in expected_sound_ids:
            pe = fnv1(f'play_c{sid}')
            se = fnv1(f'stop_c{sid}')
            if pe not in events:
                missing.append(f'play_c{sid}')
            if se not in events:
                missing.append(f'stop_c{sid}')
        expect(not missing, f'missing events: {missing[:10]}')
        expect(len(events) == len(expected_sound_ids) * 2,
               f'events {len(events)} != {len(expected_sound_ids)*2}')
        print(f'expected event ids ok: {len(expected_sound_ids)} sound ids -> {len(events)} play/stop events')

    print('VALIDATION OK:', path)
    return media, events, containers, sounds, actions


if __name__ == '__main__':
    path = sys.argv[1]
    expected = None
    if len(sys.argv) > 2:
        ids = set()
        for line in open(sys.argv[2], encoding='utf-8'):
            if not line.startswith('ANIM'):
                continue
            for tok in line.split():
                if tok.startswith('soundId='):
                    ids.add(int(tok.split('=', 1)[1]))
        ids -= {999999994}  # vanilla cs_main.bnk resident generic death cue
        expected = sorted(ids)
    validate(path, expected)
