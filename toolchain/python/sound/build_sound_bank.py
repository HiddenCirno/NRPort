#!/usr/bin/env python3
"""Build a Nightreign Wwise v135 character sound bank (cs_c6390.bnk) for Isshin.

Pipeline:
  1. resolve the used TAE sound IDs to source Sekiro FEV events / sound definitions
     (c5400.fev for Isshin, main.fev for the shared sword-clash cue 4310)
  2. decode the source FMOD FSB5 (custom Vorbis) samples with vgmstream-cli
  3. wrap each decoded PCM16 sample in a Wwise PCM .wem (same layout as cs_main.bnk)
  4. clone the proven cs_c1011.bnk bank shape (2 attenuations, random-sequence
     containers, PCM Sound objects, voice/root actor-mixers, play/stop actions + events)
  5. write BKHD + DIDX + DATA + HIRC, with chained children-before-parent HIRC order

Usage:
  python build_sound_bank.py \
      --tae-sounds-file <TaeBuild sounds output> \
      --template-bank <cs_c1011.bnk> \
      --sound-dir "<SEKIRO_ROOT>/sound" \
      --vgmstream <vgmstream-cli.exe> \
      --out-bank <cs_c6390.bnk> \
      --report <report.json>
"""
import argparse
import json
import os
import struct
import subprocess
import sys
import wave

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from parse_fev import parse_fev  # noqa: E402


def fnv1(name: str) -> int:
    h = 2166136261
    for b in name.lower().encode('utf-8'):
        h = (h * 16777619) & 0xFFFFFFFF
        h ^= b
    return h


class FsbInfo:
    def __init__(self, path):
        self.path = path
        d = open(path, 'rb').read()
        assert d[:4] == b'FSB5', path
        ver, num, shdr, names_sz, datasize, mode = struct.unpack_from('<6I', d, 4)
        assert mode == 15, f'{path}: codec mode {mode}'
        hdr = 0x40 if ver == 0 else 0x3C
        nt = hdr + shdr
        self.names = []
        self.meta = []
        pos = hdr
        for i in range(num):
            s = nt + struct.unpack_from('<I', d, nt + i * 4)[0]
            e = s
            while d[e] != 0:
                e += 1
            self.names.append(d[s:e].decode('ascii', 'replace'))
            v = struct.unpack_from('<Q', d, pos)[0]
            pos += 8
            rate_idx = (v >> 1) & 0xF
            ch = [1, 2, 6, 8][(v >> 5) & 3]
            sc = (v >> 34) & 0x3FFFFFFF
            self.meta.append((rate_idx, ch, sc))
            nxt = v & 1
            while nxt:
                c = struct.unpack_from('<I', d, pos)[0]
                pos += 4
                nxt = c & 1
                pos += (c >> 1) & 0xFFFFFF
        self.num = num


def parse_tae_sounds(path):
    """Parse TaeBuild sounds output -> {SoundID: SoundType} (event field `type=`)."""
    ids = {}
    for line in open(path, encoding='utf-8'):
        if not line.startswith('ANIM'):
            continue
        st = sid = None
        for tok in line.split():
            if tok.startswith('type='):
                st = int(tok.split('=', 1)[1])
            elif tok.startswith('soundId='):
                sid = int(tok.split('=', 1)[1])
        if sid is not None:
            st = 1 if st is None else st
            if sid in ids and ids[sid] != st:
                raise ValueError(f'soundId {sid} used with conflicting SoundTypes {ids[sid]} / {st}')
            ids[sid] = st
    return ids


def write_pcm_wem(pcm: bytes, channels: int, sample_rate: int) -> bytes:
    """Wwise PCM .wem matching the shipped cs_main.bnk PCM records:
    RIFF WAVE, fmt (0x18, PCM extensible), JUNK (4 zero bytes), data."""
    masks = {1: 0x4, 2: 0x3, 4: 0x603, 6: 0x60F, 8: 0x63F}
    if channels not in masks:
        raise ValueError(f'unsupported channel count {channels}')
    if len(pcm) % (channels * 2):
        pcm = pcm[:len(pcm) - len(pcm) % (channels * 2)]
    if len(pcm) % 2:
        pcm += b'\x00'
    block = channels * 2
    cfg = channels | (1 << 8) | (masks[channels] << 12)
    fmt_body = struct.pack('<HHIIHHHHI', 0xFFFE, channels, sample_rate,
                           sample_rate * block, block, 16, 6, 16, cfg)
    assert len(fmt_body) == 0x18
    chunks = b'WAVE'
    chunks += b'fmt ' + struct.pack('<I', len(fmt_body)) + fmt_body
    chunks += b'JUNK' + struct.pack('<I', 4) + b'\x00' * 4
    chunks += b'data' + struct.pack('<I', len(pcm)) + pcm
    return b'RIFF' + struct.pack('<I', len(chunks)) + chunks


def read_wav_pcm(path):
    with wave.open(path, 'rb') as w:
        assert w.getsampwidth() == 2, f'{path}: {w.getsampwidth() * 8}-bit WAV'
        ch = w.getnchannels()
        rate = w.getframerate()
        frames = w.getnframes()
        pcm = w.readframes(frames)
    return pcm, ch, rate, frames


def decode_sample(vgmstream, fsb_path, fsb_index, out_wav):
    os.makedirs(os.path.dirname(out_wav), exist_ok=True)
    if os.path.exists(out_wav) and os.path.getsize(out_wav) > 44:
        return out_wav
    cmd = [vgmstream, '-i', '-o', out_wav, '-s', str(fsb_index + 1), fsb_path]
    r = subprocess.run(cmd, capture_output=True, text=True)
    if r.returncode != 0 or not os.path.exists(out_wav):
        raise RuntimeError(f'vgmstream failed for {fsb_path} subsong {fsb_index + 1}: {r.stderr[-400:]} {r.stdout[-400:]}')
    return out_wav


def mix_pcm_layers(layers):
    """layers = [(pcm_bytes, channels, rate), ...]; simple zero-padded linear resample to max rate."""
    import numpy as np
    assert len({x[1] for x in layers}) == 1, 'layer channel mismatch'
    ch = layers[0][1]
    max_rate = max(x[2] for x in layers)
    max_n = 0
    outs = []
    for pcm, _, rate in layers:
        a = np.frombuffer(pcm, dtype='<i2').astype(np.float64)
        if rate != max_rate:
            n_out = int(round(len(a) / ch * max_rate / rate))
            xs = np.arange(len(a) // ch) * (rate / max_rate)
            x0 = np.floor(xs).astype(int)
            x1 = np.minimum(x0 + 1, len(a) // ch - 1)
            frac = (xs - x0)[:, None] if ch > 1 else xs - x0
            if ch > 1:
                a2 = a.reshape(-1, ch)
                a = (a2[x0] * (1 - frac) + a2[x1] * frac).reshape(-1)
            else:
                a = a[x0] * (1 - frac) + a[x1] * frac
        outs.append(a)
        max_n = max(max_n, len(a))
    mix = np.zeros(max_n, dtype=np.float64)
    for a in outs:
        mix[:len(a)] += a
    mix = np.clip(np.round(mix), -32768, 32767).astype('<i2')
    return mix.tobytes(), ch, max_rate


def parse_bank(d):
    pos = 0
    chunks = {}
    order = []
    while pos + 8 <= len(d):
        cid = d[pos:pos + 4]
        sz = struct.unpack_from('<I', d, pos + 4)[0]
        chunks[cid] = d[pos + 8:pos + 8 + sz]
        order.append((cid, sz))
        pos += 8 + sz
    return chunks, order


def parse_hirc(h):
    n = struct.unpack_from('<I', h, 0)[0]
    q = 4
    objs = []
    for _ in range(n):
        t = h[q]
        sz = struct.unpack_from('<I', h, q + 1)[0]
        b = h[q + 5:q + 5 + sz]
        objs.append((t, struct.unpack_from('<I', b, 0)[0], b))
        q += 5 + sz
    return objs


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--tae-sounds-file', required=True)
    ap.add_argument('--template-bank', required=True)
    ap.add_argument('--sound-dir', required=True)
    ap.add_argument('--vgmstream', required=True)
    ap.add_argument('--out-bank', required=True)
    ap.add_argument('--report', required=True)
    ap.add_argument('--work-dir', default=None)
    ap.add_argument('--char-name', default='cs_c6390')
    args = ap.parse_args()

    work_dir = args.work_dir or os.path.join(os.path.dirname(os.path.abspath(args.out_bank)), 'samples')
    os.makedirs(work_dir, exist_ok=True)

    all_sounds = parse_tae_sounds(args.tae_sounds_file)
    skip_ids = {999999994}  # vanilla cs_main.bnk resident generic death cue
    sound_ids = sorted(sid for sid in all_sounds if sid not in skip_ids)
    print(f'TAE sound IDs: {len(all_sounds)} unique, building {len(sound_ids)} (skipping resident {sorted(all_sounds.keys() & skip_ids)})')

    fev_cache = {}

    def fev(name):
        if name not in fev_cache:
            fev_cache[name] = parse_fev(os.path.join(args.sound_dir, name))
        return fev_cache[name]

    c5400_fev = fev('c5400.fev')
    main_fev = fev('main.fev')

    def event_map(f):
        return {e['name']: e for e in f.events if e.get('layersFound', 0) > 0 and e.get('defs')}

    c5400_events = event_map(c5400_fev)
    main_events = event_map(main_fev)
    c5400_fsb = FsbInfo(os.path.join(args.sound_dir, 'c5400.fsb'))
    main_fsb = FsbInfo(os.path.join(args.sound_dir, 'main.fsb'))

    def resolve_sound(sid, sound_type):
        # Returns (fsb_stem, fsb_info, event_name, event_struct, fev_obj)
        # Sekiro TAE SoundType 1 -> c<id> (character cue), SoundType 5 -> s<9-digit id>
        # (shared/system cue). Fall back from c5400 to main (shared cues such as 4310).
        if sound_type == 5:
            evname = f's{sid:09d}'
            for stem, fsb_info, evs, fev_obj in (
                    ('c5400', c5400_fsb, c5400_events, c5400_fev),
                    ('main', main_fsb, main_events, main_fev)):
                if evname in evs:
                    return (stem, fsb_info, evname, evs[evname], fev_obj)
        else:
            for evname in (f'c{sid}', f'c{sid:09d}'):
                if evname in c5400_events:
                    return ('c5400', c5400_fsb, evname, c5400_events[evname], c5400_fev)
            evname = f'c{sid:09d}'
            if evname in main_events:
                return ('main', main_fsb, evname, main_events[evname], main_fev)
        raise KeyError(f'no source FEV event for TAE soundId {sid} (SoundType {sound_type})')

    # Build event -> list of variations.
    # A variation is either:
    #   ('sample', fsb_stem, fsb_index)        one FSB sample
    #   ('mix', [(fsb_stem, fsb_index), ...])  layered sound mixed to one PCM
    event_plans = {}
    decode_cache = {}
    media_by_key = {}
    media_list = []           # (media_id, wem_bytes)
    next_media_id = 639000001

    def get_sample_pcm(fsb_stem, fsb_info, idx, stem_name):
        key = (fsb_stem, idx)
        if key in decode_cache:
            return decode_cache[key]
        if idx < 0 or idx >= fsb_info.num:
            raise ValueError(f'FSB index out of range {fsb_stem}:{idx}')
        actual = fsb_info.names[idx]
        if actual != stem_name:
            raise ValueError(f'FSB name mismatch {fsb_stem}[{idx}]={actual} expected {stem_name}')
        wav = os.path.join(work_dir, f'{fsb_stem}_{idx}.wav')
        decode_sample(args.vgmstream, fsb_info.path, idx, wav)
        pcm, ch, rate, frames = read_wav_pcm(wav)
        decode_cache[key] = (pcm, ch, rate)
        return decode_cache[key]

    def media_for_pcm(key, pcm, ch, rate):
        nonlocal next_media_id
        if key in media_by_key:
            return media_by_key[key]
        wem = write_pcm_wem(pcm, ch, rate)
        mid = next_media_id
        next_media_id += 1
        media_by_key[key] = mid
        media_list.append((mid, wem))
        return mid

    for sid in sound_ids:
        fsb_stem, fsb_info, evname, ev, fev_obj = resolve_sound(sid, all_sounds[sid])
        defs = ev['defs']
        variations = []
        if len(defs) > 1:
            # layered event: mix one waveform from each layer
            layers = []
            used = []
            for di in defs:
                de = fev_obj.sounddefs[di]
                nonblank = [w for w in de['waveforms'] if w['stem'] != 'blank']
                if not nonblank:
                    continue
                if len(nonblank) != 1:
                    raise ValueError(f'{evname}: layered def {de["name"]} has {len(nonblank)} waveforms')
                w = nonblank[0]
                pcm, ch, rate = get_sample_pcm(fsb_stem, fsb_info, w['index'], w['stem'])
                layers.append((pcm, ch, rate))
                used.append((fsb_stem, w['index'], w['stem']))
            if layers:
                pcm, ch, rate = mix_pcm_layers(layers)
                key = ('mix', evname)
                mid = media_for_pcm(key, pcm, ch, rate)
                variations.append({'kind': 'mix', 'media': mid, 'layers': used})
        else:
            de = fev_obj.sounddefs[defs[0]]
            for w in de['waveforms']:
                if w['stem'] == 'blank':
                    continue
                pcm, ch, rate = get_sample_pcm(fsb_stem, fsb_info, w['index'], w['stem'])
                key = (fsb_stem, w['index'])
                mid = media_for_pcm(key, pcm, ch, rate)
                variations.append({'kind': 'sample', 'media': mid, 'stem': w['stem'], 'index': w['index'], 'fsb': fsb_stem})
        if not variations:
            raise ValueError(f'{sid}: no playable waveforms')
        event_plans[sid] = {
            'source': fsb_stem,
            'source_event': evname,
            'defs': [fev_obj.sounddefs[d]['name'] for d in defs],
            'variations': variations,
            'event_name': f'play_c{sid}',
            'event_id': fnv1(f'play_c{sid}'),
            'stop_name': f'stop_c{sid}',
            'stop_id': fnv1(f'stop_c{sid}'),
        }

    # Parse template bank (proven c1011 bank shape)
    td = open(args.template_bank, 'rb').read()
    tchunks, _ = parse_bank(td)
    tobjs = parse_hirc(tchunks[b'HIRC'])
    by_id = {oid: (t, b) for t, oid, b in tobjs}

    old_att = [0x186f0df1, 0x36f2cf0e]
    new_att = [0x55000000, 0x55000001]
    att_map = dict(zip(old_att, new_att))
    old_mixer0, old_mixer1 = 0x1E374323, 0x09188181
    new_mixer0, new_mixer1 = 0x54000000, 0x54000001

    att_bodies = []
    for old, new in zip(old_att, new_att):
        t, b = by_id[old]
        assert t == 14, hex(old)
        nb = bytearray(b)
        struct.pack_into('<I', nb, 0, new)
        att_bodies.append((14, new, bytes(nb)))

    sound_tpl = by_id[0x1871C830][1]
    assert len(sound_tpl) == 48 and struct.unpack_from('<I', sound_tpl, 4)[0] == 0x00040001
    container_tpl = by_id[0x41A18B52][1]
    assert len(container_tpl) == 106 and struct.unpack_from('<I', container_tpl, 88)[0] == 1
    assert struct.unpack_from('<I', container_tpl, 11)[0] == old_mixer0
    mixer0_tpl = by_id[old_mixer0][1]
    assert struct.unpack_from('<I', mixer0_tpl, 11)[0] == old_mixer1
    assert struct.unpack_from('<I', mixer0_tpl, 45)[0] == 49
    mixer1_tpl = by_id[old_mixer1][1]
    assert struct.unpack_from('<I', mixer1_tpl, len(mixer1_tpl) - 8)[0] == 1
    assert struct.unpack_from('<I', mixer1_tpl, len(mixer1_tpl) - 4)[0] == old_mixer0
    play_tpl = by_id[0x41A18768][1]
    stop_tpl = by_id[0x41A18F38][1]
    assert len(play_tpl) == 18 and len(stop_tpl) == 21
    assert struct.unpack_from('<I', play_tpl, 14)[0] == 0x951CA3CD  # old bank id
    assert struct.unpack_from('<H', play_tpl, 4)[0] == 0x0403
    assert struct.unpack_from('<H', stop_tpl, 4)[0] == 0x0103

    bank_id = fnv1(args.char_name)
    hirc_objs = []  # (type, id, body)
    all_ids = set()

    def add_obj(t, oid, body):
        if oid in all_ids:
            raise ValueError(f'duplicate HIRC object id {hex(oid)}')
        all_ids.add(oid)
        hirc_objs.append((t, oid, body))

    for t, oid, body in att_bodies:
        add_obj(t, oid, body)

    # containers / sounds in event order
    container_ids = []
    sound_serial = 0
    for gi, sid in enumerate(sound_ids):
        plan = event_plans[sid]
        cid = 0x52000000 + gi
        container_ids.append(cid)
        child_ids = []
        for v in plan['variations']:
            mid = v['media']
            size = next(sz for m, w in media_list if m == mid for sz in [len(w)])
            sound_id = 0x51000000 + sound_serial
            sound_serial += 1
            nb = bytearray(sound_tpl)
            struct.pack_into('<I', nb, 0, sound_id)
            struct.pack_into('<I', nb, 4, 0x00010001)        # Wwise PCM plugin
            nb[8] = 0
            struct.pack_into('<I', nb, 9, mid)
            struct.pack_into('<I', nb, 13, size)
            nb[17] = 0
            struct.pack_into('<I', nb, 25, cid)              # parent container
            add_obj(2, sound_id, bytes(nb))
            child_ids.append(sound_id)
        # container: fixed 88-byte header from template with id/parent patched
        head = bytearray(container_tpl[:88])
        struct.pack_into('<I', head, 0, cid)
        struct.pack_into('<I', head, 11, new_mixer0)
        ct = bytes(head) + struct.pack('<I', len(child_ids)) + b''.join(struct.pack('<I', x) for x in child_ids)
        ct += struct.pack('<H', len(child_ids)) + b''.join(struct.pack('<II', x, 50000) for x in child_ids)
        add_obj(5, cid, ct)

    # voice mixer (mixer0) with every container as child
    m0 = bytearray(mixer0_tpl[:45])
    struct.pack_into('<I', m0, 0, new_mixer0)
    struct.pack_into('<I', m0, 11, new_mixer1)
    # patch attenuation reference inside prefix
    old_att_bytes = struct.pack('<I', old_att[0])
    pos = bytes(m0).find(old_att_bytes)
    assert pos >= 0
    struct.pack_into('<I', m0, pos, att_map[old_att[0]])
    m0_body = bytes(m0) + struct.pack('<I', len(container_ids)) + b''.join(struct.pack('<I', x) for x in container_ids)
    add_obj(7, new_mixer0, m0_body)

    # root mixer (mixer1) -> mixer0
    m1 = bytearray(mixer1_tpl[:-8])
    struct.pack_into('<I', m1, 0, new_mixer1)
    old_att_bytes = struct.pack('<I', old_att[1])
    pos = bytes(m1).find(old_att_bytes)
    assert pos >= 0
    struct.pack_into('<I', m1, pos, att_map[old_att[1]])
    m1_body = bytes(m1) + struct.pack('<I', 1) + struct.pack('<I', new_mixer0)
    add_obj(7, new_mixer1, m1_body)

    # actions + events: play action, play event, stop action, stop event per group
    for gi, sid in enumerate(sound_ids):
        plan = event_plans[sid]
        cid = 0x52000000 + gi
        play_aid = 0x53000000 + gi
        stop_aid = 0x53800000 + gi
        pb = bytearray(play_tpl)
        struct.pack_into('<I', pb, 0, play_aid)
        struct.pack_into('<I', pb, 6, cid)
        struct.pack_into('<I', pb, 14, bank_id)
        add_obj(3, play_aid, bytes(pb))
        ev_body = struct.pack('<IBI', plan['event_id'], 1, play_aid)
        add_obj(4, plan['event_id'], ev_body)
        sb = bytearray(stop_tpl)
        struct.pack_into('<I', sb, 0, stop_aid)
        struct.pack_into('<I', sb, 6, cid)
        add_obj(3, stop_aid, bytes(sb))
        ev_body = struct.pack('<IBI', plan['stop_id'], 1, stop_aid)
        add_obj(4, plan['stop_id'], ev_body)

    # HIRC serialization
    hirc = bytearray(struct.pack('<I', len(hirc_objs)))
    for t, oid, body in hirc_objs:
        hirc += struct.pack('<B', t) + struct.pack('<I', len(body)) + body

    # DIDX / DATA sorted by media id, DATA 16-byte aligned
    media_list.sort(key=lambda x: x[0])
    didx = bytearray()
    data = bytearray()
    for mid, wem in media_list:
        while len(data) % 16:
            data.append(0)
        didx += struct.pack('<III', mid, len(data), len(wem))
        data += wem
    while len(data) % 16:
        data.append(0)

    bkhd = struct.pack('<IIIII', 135, bank_id, 0x17705D3E, 0x10, 0x772)

    def chunk(cid, body):
        return cid + struct.pack('<I', len(body)) + body

    out = chunk(b'BKHD', bkhd) + chunk(b'DIDX', bytes(didx)) + chunk(b'DATA', bytes(data)) + chunk(b'HIRC', bytes(hirc))
    os.makedirs(os.path.dirname(os.path.abspath(args.out_bank)), exist_ok=True)
    open(args.out_bank, 'wb').write(out)
    pcm_total = sum(len(w) for _, w in media_list)
    print(f'wrote {args.out_bank}: {len(out)} bytes, media={len(media_list)} ({pcm_total} wem bytes), HIRC objects={len(hirc_objs)}')

    report = {
        'bank': args.out_bank,
        'bank_id': bank_id,
        'char_name': args.char_name,
        'skipped_resident_ids': sorted(all_sounds.keys() & skip_ids),
        'events': event_plans,
        'media': [{'id': mid, 'size': len(w)} for mid, w in media_list],
        'hirc_counts': {
            'attenuation': 2,
            'sound': sound_serial,
            'container': len(container_ids),
            'mixer': 2,
            'action': len(sound_ids) * 2,
            'event': len(sound_ids) * 2,
        },
    }
    open(args.report, 'w', encoding='utf-8').write(json.dumps(report, indent=2, ensure_ascii=False))
    print(f'report: {args.report}')


if __name__ == '__main__':
    main()
