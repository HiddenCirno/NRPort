#!/usr/bin/env python3
"""Append a WEM-sourced sound event to an existing generated NR cs bank.

Unlike add_sound_to_bank.py (which resolves Sekiro FEV/FSB cues), this tool
takes already-decoded PCM16 WAV variations (for example, samples decoded from
a Nightreign hero bank with vgmstream), wraps them in NR PCM .wem, and adds
one random-sequence container + play/stop actions/events to cs_c6390.bnk.

Usage:
  python add_wem_sound_to_bank.py \
      --in-bank cs_c6390.bnk \
      --out-bank cs_c6390_new.bnk \
      --sound-id 639090001 \
      --wav id1.wav --wav id2.wav --wav id3.wav \
      --report-out sound_bank_added.json
"""
import argparse
import json
import os
import struct
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import build_sound_bank as bsb  # noqa: E402


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--in-bank', required=True)
    ap.add_argument('--out-bank', required=True)
    ap.add_argument('--sound-id', type=int, required=True)
    ap.add_argument('--wav', action='append', required=True)
    ap.add_argument('--report-out', default=None)
    ap.add_argument('--variation-weight', type=int, default=50000)
    ap.add_argument('--event-prefix', default='play_c')
    ap.add_argument('--stop-prefix', default='stop_c')
    args = ap.parse_args()

    sid = args.sound_id
    in_data = open(args.in_bank, 'rb').read()
    chunks, _ = bsb.parse_bank(in_data)
    objs = bsb.parse_hirc(chunks[b'HIRC'])
    bkhd = chunks[b'BKHD']
    ver, bank_id, _, _, _ = struct.unpack_from('<5I', bkhd, 0)
    if ver != 135:
        raise ValueError(f'unexpected bank version {ver}')

    media = []
    didx = chunks[b'DIDX']
    data = bytearray(chunks[b'DATA'])
    for i in range(len(didx) // 12):
        mid, off, size = struct.unpack_from('<3I', didx, i * 12)
        media.append((mid, bytes(data[off:off + size])))
    next_media_id = max(m for m, _ in media) + 1

    sound_tpl = next(b for t, oid, b in objs if t == 2)
    cont_tpl = next(b for t, oid, b in objs if t == 5)
    mixer0_idx = next(i for i, (t, oid, b) in enumerate(objs) if t == 7 and oid == 0x54000000)
    mixer0_body = objs[mixer0_idx][2]
    mixer1_idx = next(i for i, (t, oid, b) in enumerate(objs) if t == 7 and oid == 0x54000001)
    play_tpl = next(b for t, oid, b in objs if t == 3 and struct.unpack_from('<H', b, 4)[0] == 0x0403)
    stop_tpl = next(b for t, oid, b in objs if t == 3 and struct.unpack_from('<H', b, 4)[0] == 0x0103)
    if len(sound_tpl) != 48 or len(play_tpl) != 18 or len(stop_tpl) != 21:
        raise ValueError('unexpected template sizes')
    if len(cont_tpl) < 88 or struct.unpack_from('<I', cont_tpl, 11)[0] != 0x54000000:
        raise ValueError('unexpected container template')
    if struct.unpack_from('<I', mixer0_body, 11)[0] != 0x54000001:
        raise ValueError('unexpected mixer0 parent')
    if mixer0_idx >= mixer1_idx:
        raise ValueError('mixer0 must be before mixer1')

    max_cont = max(oid for t, oid, b in objs if t == 5)
    max_sound = max(oid for t, oid, b in objs if t == 2)
    max_play = max(oid for t, oid, b in objs if t == 3 and struct.unpack_from('<H', b, 4)[0] == 0x0403)
    max_stop = max(oid for t, oid, b in objs if t == 3 and struct.unpack_from('<H', b, 4)[0] == 0x0103)
    existing_event_ids = {oid for t, oid, _ in objs if t == 4}

    event_name = f'{args.event_prefix}{sid:09d}'
    event_id = bsb.fnv1(event_name)
    stop_name = f'{args.stop_prefix}{sid:09d}'
    stop_id = bsb.fnv1(stop_name)
    if event_id in existing_event_ids or stop_id in existing_event_ids:
        raise ValueError(f'event id collision for {event_name}/{stop_name}')
    if event_id in (0x54000000, 0x54000001):
        raise ValueError('event id collides with mixer id')

    cid = max_cont + 1
    new_sound_objs = []
    child_ids = []
    variations = []
    for i, wav_path in enumerate(args.wav):
        pcm, ch, rate, frames = bsb.read_wav_pcm(wav_path)
        wem = bsb.write_pcm_wem(pcm, ch, rate)
        mid = next_media_id
        next_media_id += 1
        media.append((mid, wem))
        sound_id = max_sound + 1 + i
        nb = bytearray(sound_tpl)
        struct.pack_into('<I', nb, 0, sound_id)
        struct.pack_into('<I', nb, 4, 0x00010001)
        nb[8] = 0
        struct.pack_into('<I', nb, 9, mid)
        struct.pack_into('<I', nb, 13, len(wem))
        nb[17] = 0
        struct.pack_into('<I', nb, 25, cid)
        new_sound_objs.append((2, sound_id, bytes(nb)))
        child_ids.append(sound_id)
        variations.append({
            'kind': 'wav', 'source': os.path.basename(wav_path),
            'media': mid, 'channels': ch, 'rate': rate,
            'frames': frames, 'wem_bytes': len(wem),
        })

    head = bytearray(cont_tpl[:88])
    struct.pack_into('<I', head, 0, cid)
    struct.pack_into('<I', head, 11, 0x54000000)
    ct = bytes(head) + struct.pack('<I', len(child_ids)) + \
        b''.join(struct.pack('<I', x) for x in child_ids)
    ct += struct.pack('<H', len(child_ids)) + \
        b''.join(struct.pack('<II', x, args.variation_weight) for x in child_ids)
    new_sound_objs.append((5, cid, ct))

    play_aid = max_play + 1
    stop_aid = max_stop + 1
    pb = bytearray(play_tpl)
    struct.pack_into('<I', pb, 0, play_aid)
    struct.pack_into('<I', pb, 6, cid)
    struct.pack_into('<I', pb, 14, bank_id)
    sb = bytearray(stop_tpl)
    struct.pack_into('<I', sb, 0, stop_aid)
    struct.pack_into('<I', sb, 6, cid)
    new_tail_objs = [
        (3, play_aid, bytes(pb)),
        (4, event_id, struct.pack('<IBI', event_id, 1, play_aid)),
        (3, stop_aid, bytes(sb)),
        (4, stop_id, struct.pack('<IBI', stop_id, 1, stop_aid)),
    ]

    cnt = struct.unpack_from('<I', mixer0_body, 45)[0]
    if len(mixer0_body) != 49 + 4 * cnt:
        raise ValueError('unexpected mixer0 child list layout')
    m0_children = list(struct.unpack_from(f'<{cnt}I', mixer0_body, 49))
    m0 = mixer0_body[:45] + struct.pack('<I', cnt + 1) + \
        b''.join(struct.pack('<I', x) for x in m0_children + [cid])

    final_objs = objs[:mixer0_idx] + new_sound_objs + [(7, 0x54000000, m0)] + \
        objs[mixer0_idx + 1:] + new_tail_objs

    media.sort(key=lambda x: x[0])
    new_didx = bytearray()
    new_data = bytearray()
    for mid, wem in media:
        while len(new_data) % 16:
            new_data.append(0)
        new_didx += struct.pack('<III', mid, len(new_data), len(wem))
        new_data += wem
    while len(new_data) % 16:
        new_data.append(0)

    hirc = bytearray(struct.pack('<I', len(final_objs)))
    for t, oid, body in final_objs:
        hirc += struct.pack('<B', t) + struct.pack('<I', len(body)) + body

    def chunk(cid_, body):
        return cid_ + struct.pack('<I', len(body)) + body

    out = chunk(b'BKHD', bkhd) + chunk(b'DIDX', bytes(new_didx)) + \
        chunk(b'DATA', bytes(new_data)) + chunk(b'HIRC', bytes(hirc))
    open(args.out_bank, 'wb').write(out)

    report = {
        'sound_id': sid,
        'event_name': event_name,
        'event_id': event_id,
        'stop_name': stop_name,
        'stop_id': stop_id,
        'container': cid,
        'sound_objects': child_ids,
        'variations': variations,
        'in_bank': args.in_bank,
        'out_bank': args.out_bank,
    }
    if args.report_out:
        with open(args.report_out, 'w', encoding='utf-8') as f:
            json.dump(report, f, indent=2)
    print(f'added {event_name} event_id={event_id} container={cid} sounds={child_ids} '
          f'variations={len(variations)} bytes={len(out)}')


if __name__ == '__main__':
    main()
