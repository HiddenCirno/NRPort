import struct, re, json, sys, os


class Fev:
    pass


def try_inline_string(d, p, end):
    if p + 4 > end:
        return None
    ln = struct.unpack_from('<i', d, p)[0]
    if ln < 2 or ln > 1024 or p + 4 + ln > end or d[p + 4 + ln - 1] != 0:
        return None
    s = d[p + 4:p + 4 + ln - 1]
    if any(c < 0x20 or c >= 0x7f for c in s):
        return None
    return s.decode('ascii')


def read_banks(d, start, end):
    out = []
    limit = min(end, start + 0x400)

    def try_bank(q):
        if q + 24 > end:
            return None
        mode = struct.unpack_from('<I', d, q)[0]
        if mode < 0x10 or mode > 0x10000 or mode & (mode - 1):
            return None
        if struct.unpack_from('<I', d, q + 4)[0] not in range(1, 65):
            return None
        p = q + 8
        for k in range(32):
            if p + 12 > end:
                break
            p += 8
            for cand in (p, p + 4):
                s = try_inline_string(d, cand, end)
                if s and all(c.isalnum() or c in '_-' for c in s) and len(s) >= 2:
                    ln = struct.unpack_from('<i', d, cand)[0]
                    return s, p if cand == p else p, cand + 4 + ln
            p += 4
        return None

    for q in range(start, limit - 23):
        r = try_bank(q)
        if not r:
            continue
        name, nxt, cand = r
        out.append(name)
        while True:
            r2 = try_bank(cand)
            if not r2:
                break
            name2, _, cand2 = r2
            out.append(name2)
            cand = cand2
        return out
    return out


def is_path(b):
    return all(0x20 <= c < 0x7f for c in b)


def parse_fev(path):
    d = open(path, 'rb').read()
    assert d[:4] == b'RIFF' and d[8:12] == b'FEV ', d[:12]
    strr = strrSize = lgcy = lgcySize = -1

    def walk(p, end):
        nonlocal strr, strrSize, lgcy, lgcySize
        while p + 8 <= end:
            cid = d[p:p + 4]
            s = struct.unpack_from('<i', d, p + 4)[0]
            if s < 0 or p + 8 + s > end:
                return
            if cid == b'LIST':
                walk(p + 12, p + 8 + s)
            elif cid == b'STRR':
                strr = p + 8
                strrSize = s
            elif cid == b'LGCY':
                lgcy = p + 8
                lgcySize = s
            p += 8 + s + (s & 1)

    walk(12, len(d))
    f = Fev()
    f.path = path
    f.data = d
    f.strings = []
    f.sounddefs = []
    f.events = []
    f.banknames = []
    count = struct.unpack_from('<i', d, strr)[0]
    for i in range(count):
        start = strr + 4 + count * 4 + struct.unpack_from('<i', d, strr + 4 + i * 4)[0]
        e = start
        while e < strr + strrSize and d[e] != 0:
            e += 1
        f.strings.append(d[start:e].decode('ascii', 'replace'))
    f.banknames = read_banks(d, lgcy, lgcy + lgcySize)

    end = lgcy + lgcySize
    defs = None
    for q in range(lgcy, end - 31):
        cnt = struct.unpack_from('<i', d, q)[0]
        if cnt < 1 or cnt > 200000:
            continue
        nm = struct.unpack_from('<i', d, q + 4)[0]
        if nm < 0 or nm >= len(f.strings):
            continue
        if not (1 <= struct.unpack_from('<i', d, q + 12)[0] <= 4096):
            continue
        if struct.unpack_from('<i', d, q + 16)[0] != 0:
            continue
        w = struct.unpack_from('<i', d, q + 20)[0]
        if w < 0 or w > 100000:
            continue
        sl = struct.unpack_from('<i', d, q + 24)[0]
        if sl < 2 or sl > 1024 or q + 28 + sl > end or d[q + 28 + sl - 1] != 0:
            continue
        if not is_path(d[q + 28:q + 28 + sl - 1]):
            continue
        p = q + 4
        try:
            defs_try = []
            for k in range(cnt):
                name = struct.unpack_from('<i', d, p)[0]
                prop = struct.unpack_from('<i', d, p + 4)[0]
                n = struct.unpack_from('<i', d, p + 8)[0]
                if name < 0 or name >= len(f.strings) or n < 0 or n > 4096:
                    raise ValueError
                p += 12
                waves = []
                for wi in range(n):
                    typ, wt = struct.unpack_from('<ii', d, p)
                    p += 8
                    if typ != 0:
                        raise ValueError
                    slen = struct.unpack_from('<i', d, p)[0]
                    p += 4
                    if slen < 1 or slen > 1024 or p + slen > end or d[p + slen - 1] != 0:
                        raise ValueError
                    wpath = d[p:p + slen - 1].decode('ascii')
                    p += slen
                    bank, idx, lms = struct.unpack_from('<iii', d, p)
                    p += 12
                    waves.append({'type': typ, 'weight': wt, 'path': wpath, 'bank': bank, 'index': idx, 'lengthMs': lms})
                defs_try.append({'index': k, 'name': f.strings[name], 'prop': prop, 'waveforms': waves})
            defs = defs_try
            break
        except Exception:
            continue
    if defs is None:
        raise Exception('sounddefs not found')
    for de in defs:
        for w in de['waveforms']:
            w['bankname'] = f.banknames[w['bank']] if 0 <= w['bank'] < len(f.banknames) else None
            w['stem'] = os.path.splitext(w['path'].replace('\\', '/').split('/')[-1])[0]
    f.sounddefs = defs

    evname_pat = re.compile(r'^[a-z]\d{9,10}$')
    evnames = {i for i, s in enumerate(f.strings) if evname_pat.match(s)}
    starts = []
    q = lgcy
    while q + 0xC0 <= end:
        if struct.unpack_from('<i', d, q)[0] == 8 and struct.unpack_from('<i', d, q + 4)[0] in evnames:
            starts.append(q)
            q += 0x10
        else:
            q += 1

    def is_layer_header(x, limit, strict=False):
        if x + 20 > limit:
            return None
        flags = struct.unpack_from('<H', d, x)[0]
        prio = struct.unpack_from('<h', d, x + 2)[0]
        n = struct.unpack_from('<H', d, x + 6)[0]
        env = struct.unpack_from('<H', d, x + 8)[0]
        di = struct.unpack_from('<H', d, x + 10)[0]
        vol = struct.unpack_from('<f', d, x + 16)[0]
        if flags >= 0x20 or prio < -1 or prio > 256 or n < 1 or n > 256 or env > 64 or di >= len(f.sounddefs):
            return None
        if struct.unpack_from('<I', d, x + 12)[0] != 0:
            return None
        if strict:
            if vol != 1.0:
                return None
        else:
            if not (0.0 <= vol <= 1.0):
                return None
        return (n, di)

    for k, q0 in enumerate(starts):
        nxt = starts[k + 1] if k + 1 < len(starts) else end
        name = f.strings[struct.unpack_from('<i', d, q0 + 4)[0]]
        lc = struct.unpack_from('<i', d, q0 + 0xA8)[0]
        l = q0 + 0xAC
        ev = {'name': name, 'offset': q0 - lgcy, 'layers': lc, 'layersFound': 0, 'defs': [], 'partial': False, 'instances': []}
        h = is_layer_header(l, nxt)
        if h and 1 <= lc <= 64:
            inst, de = h
            ev['layersFound'] = 1
            ev['defs'].append(de)
            ev['instances'].append(inst)
            if inst > 1:
                ev['partial'] = True
            found = 1
            x = l + 20
            while x + 20 <= nxt and found < lc:
                h2 = is_layer_header(x, nxt, strict=True)
                if h2:
                    n2, de2 = h2
                    found += 1
                    ev['layersFound'] = found
                    if de2 not in ev['defs']:
                        ev['defs'].append(de2)
                    if n2 > 1:
                        ev['partial'] = True
                    x += 19
                x += 1
        f.events.append(ev)
    return f


if __name__ == '__main__':
    for p in sys.argv[1:]:
        f = parse_fev(p)
        print(os.path.basename(p), 'strings', len(f.strings), 'banks', f.banknames, 'defs', len(f.sounddefs), 'events', len(f.events))
        for e in f.events[:12]:
            print(' ', e['name'], 'layers', e['layers'], 'found', e['layersFound'], 'defs', e['defs'], 'partial', e['partial'])
            for di in e['defs']:
                de = f.sounddefs[di]
                print('    def', de['name'], [(w['stem'], w['index'], w['lengthMs']) for w in de['waveforms']])
