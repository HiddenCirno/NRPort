#!/usr/bin/env python3
"""Append one or more Sekiro sound events to an existing generated NR cs bank.

Uses the existing Gate11 `cs_c6390.bnk` as the structural template (no dependency
on the original `cs_c1011.bnk`), decodes missing source FSB samples with
vgmstream-cli, wraps them in NR Wwise PCM `.wem`, and inserts new
Sound/Container/Action/Event objects while keeping the HIRC
children-before-parent ordering and mixer0 child list consistent.

Usage:
  python add_sound_to_bank.py \
      --in-bank work/tmp/gate11/cs_c6390.bnk \
      --out-bank work/tmp/gateS4A3/cs_c6390.bnk \
      --report-in work/tmp/gate11/sound_bank_report.json \
      --report-out work/tmp/gateS4A3/sound_bank_report.json \
      --sound-dir "<SEKIRO_ROOT>/sound" \
      --vgmstream <EXTERNAL_VGMSTREAM> \
      --work-dir work/tmp/gateS4A3/samples \
      --sound-id 540008019 \
      [--tae-sounds-file <TaeBuild sounds output>]
"""
import argparse
import json
import os
import struct
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import build_sound_bank as bsb  # noqa: E402
from parse_fev import parse_fev  # noqa: E402


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--in-bank', required=True)
    ap.add_argument('--out-bank', required=True)
    ap.add_argument('--report-in', required=True)
    ap.add_argument('--report-out', required=True)
    ap.add_argument('--sound-dir', required=True)
    ap.add_argument('--vgmstream', required=True)
    ap.add_argument('--work-dir', required=True)
    ap.add_argument('--sound-id', action='append', required=True)
    ap.add_argument('--tae-sounds-file', default=None)
    args = ap.parse_args()

    add_ids = [int(x) for x in args.sound_id]
    report = json.load(open(args.report_in, encoding='utf-8'))
    existing_ids = set(int(x) for x in report['events'].keys())
    for sid in add_ids:
        if sid in existing_ids:
            raise ValueError(f'sound id {sid} already exists in bank report')

    sound_types = {}
    if args.tae_sounds_file:
        sound_types = bsb.parse_tae_sounds(args.tae_sounds_file)

    os.makedirs(args.work_dir, exist_ok=True)
    c5400_fev = parse_fev(os.path.join(args.sound_dir, 'c5400.fev'))
    main_fev = parse_fev(os.path.join(args.sound_dir, 'main.fev'))

    def event_map(f):
        return {e['name']: e for e in f.events if e.get('layersFound', 0) > 0 and e.get('defs')}

    c5400_events = event_map(c5400_fev)
    main_events = event_map(main_fev)
    c5400_fsb = bsb.FsbInfo(os.path.join(args.sound_dir, 'c5400.fsb'))
    main_fsb = bsb.FsbInfo(os.path.join(args.sound_dir, 'main.fsb'))

    def resolve_sound(sid, sound_type):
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

    # Existing bank
    in_data = open(args.in_bank, 'rb').read()
    chunks, _ = bsb.parse_bank(in_data)
    objs = bsb.parse_hirc(chunks[b'HIRC'])
    bkhd = chunks[b'BKHD']
    ver, bank_id, _, _, _ = struct.unpack_from('<5I', bkhd, 0)
    if ver != 135:
        raise ValueError(f'unexpected bank version {ver}')

    media = []  # (mid, wem)
    didx = chunks[b'DIDX']
    data = bytearray(chunks[b'DATA'])
    for i in range(len(didx) // 12):
        mid, off, size = struct.unpack_from('<3I', didx, i * 12)
        media.append((mid, bytes(data[off:off + size])))
    next_media_id = max(m for m, _ in media) + 1

    # Templates from existing bank
    sound_tpl = next(b for t, oid, b in objs if t == 2)
    cont_tpl = next(b for t, oid, b in objs if t == 5)
    mixer0_idx = next(i for i, (t, oid, b) in enumerate(objs) if t == 7 and oid == 0x54000000)
    mixer0_body = objs[mixer0_idx][2]
    mixer1_idx = next(i for i, (t, oid, b) in enumerate(objs) if t == 7 and oid == 0x54000001)
    play_tpl = next(b for t, oid, b in objs if t == 3 and struct.unpack_from('<H', b, 4)[0] == 0x0403)
    stop_tpl = next(b for t, oid, b in objs if t == 3 and struct.unpack_from('<H', b, 4)[0] == 0x0103)
    assert len(sound_tpl) == 48 and len(play_tpl) == 18 and len(stop_tpl) == 21
    assert len(cont_tpl) >= 88 and struct.unpack_from('<I', cont_tpl, 11)[0] == 0x54000000
    assert struct.unpack_from('<I', mixer0_body, 11)[0] == 0x54000001
    assert mixer0_idx < mixer1_idx
    max_cont = max(oid for t, oid, b in objs if t == 5)
    max_sound = max(oid for t, oid, b in objs if t == 2)
    max_play = max(oid for t, oid, b in objs if t == 3 and struct.unpack_from('<H', b, 4)[0] == 0x0403)
    max_stop = max(oid for t, oid, b in objs if t == 3 and struct.unpack_from('<H', b, 4)[0] == 0x0103)

    new_sound_objs = []   # inserted before mixer0
    new_tail_objs = []    # appended after existing actions/events
    new_containers = []
    decode_cache = {}

    def get_sample_pcm(fsb_stem, fsb_info, idx, stem_name):
        key = (fsb_stem, idx)
        if key in decode_cache:
            return decode_cache[key]
        if idx < 0 or idx >= fsb_info.num:
            raise ValueError(f'FSB index out of range {fsb_stem}:{idx}')
        actual = fsb_info.names[idx]
        if actual != stem_name:
            raise ValueError(f'FSB name mismatch {fsb_stem}[{idx}]={actual} expected {stem_name}')
        wav = os.path.join(args.work_dir, f'{fsb_stem}_{idx}.wav')
        bsb.decode_sample(args.vgmstream, fsb_info.path, idx, wav)
        pcm, ch, rate, frames = bsb.read_wav_pcm(wav)
        decode_cache[key] = (pcm, ch, rate)
        return decode_cache[key]

    container_serial = 0
    sound_serial = 0
    parsed_ids = {int(x) for x in report['events'].keys()}
    for sid in add_ids:
        sound_type = sound_types.get(sid, 1)
        fsb_stem, fsb_info, evname, ev, fev_obj = resolve_sound(sid, sound_type)
        defs = ev['defs']
        variations = []
        if len(defs) > 1:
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
                pcm, ch, rate = bsb.mix_pcm_layers(layers)
                wem = bsb.write_pcm_wem(pcm, ch, rate)
                mid = next_media_id
                next_media_id += 1
                media.append((mid, wem))
                variations.append({'kind': 'mix', 'media': mid, 'layers': used})
        else:
            de = fev_obj.sounddefs[defs[0]]
            for w in de['waveforms']:
                if w['stem'] == 'blank':
                    continue
                pcm, ch, rate = get_sample_pcm(fsb_stem, fsb_info, w['index'], w['stem'])
                wem = bsb.write_pcm_wem(pcm, ch, rate)
                mid = next_media_id
                next_media_id += 1
                media.append((mid, wem))
                variations.append({
                    'kind': 'sample', 'media': mid, 'stem': w['stem'],
                    'index': w['index'], 'fsb': fsb_stem,
                })
        if not variations:
            raise ValueError(f'{sid}: no playable waveforms')

        event_name = f'play_c{sid}'
        event_id = bsb.fnv1(event_name)
        stop_name = f'stop_c{sid}'
        stop_id = bsb.fnv1(stop_name)
        if event_id in parsed_ids or stop_id in parsed_ids:
            raise ValueError(f'{sid}: event id collision')
        parsed_ids.add(event_id)
        parsed_ids.add(stop_id)

        cid = max_cont + 1 + container_serial
        container_serial += 1
        new_containers.append(cid)
        child_ids = []
        for v in variations:
            mid = v['media']
            size = next(len(w) for m, w in media if m == mid)
            sound_id = max_sound + 1 + sound_serial
            sound_serial += 1
            nb = bytearray(sound_tpl)
            struct.pack_into('<I', nb, 0, sound_id)
            struct.pack_into('<I', nb, 4, 0x00010001)
            nb[8] = 0
            struct.pack_into('<I', nb, 9, mid)
            struct.pack_into('<I', nb, 13, size)
            nb[17] = 0
            struct.pack_into('<I', nb, 25, cid)
            new_sound_objs.append((2, sound_id, bytes(nb)))
            child_ids.append(sound_id)

        head = bytearray(cont_tpl[:88])
        struct.pack_into('<I', head, 0, cid)
        struct.pack_into('<I', head, 11, 0x54000000)
        ct = bytes(head) + struct.pack('<I', len(child_ids)) + b''.join(struct.pack('<I', x) for x in child_ids)
        ct += struct.pack('<H', len(child_ids)) + b''.join(struct.pack('<II', x, 50000) for x in child_ids)
        new_sound_objs.append((5, cid, ct))

        play_aid = max_play + 1 + (len([x for x in new_tail_objs if x[0] == 3 and struct.unpack_from('<H', x[2], 4)[0] == 0x0403]))
        stop_aid = max_stop + 1 + (len([x for x in new_tail_objs if x[0] == 3 and struct.unpack_from('<H', x[2], 4)[0] == 0x0103]))
        pb = bytearray(play_tpl)
        struct.pack_into('<I', pb, 0, play_aid)
        struct.pack_into('<I', pb, 6, cid)
        struct.pack_into('<I', pb, 14, bank_id)
        new_tail_objs.append((3, play_aid, bytes(pb)))
        new_tail_objs.append((4, event_id, struct.pack('<IBI', event_id, 1, play_aid)))
        sb = bytearray(stop_tpl)
        struct.pack_into('<I', sb, 0, stop_aid)
        struct.pack_into('<I', sb, 6, cid)
        new_tail_objs.append((3, stop_aid, bytes(sb)))
        new_tail_objs.append((4, stop_id, struct.pack('<IBI', stop_id, 1, stop_aid)))

        report['events'][str(sid)] = {
            'source': fsb_stem,
            'source_event': evname,
            'defs': [fev_obj.sounddefs[d]['name'] for d in defs],
            'variations': variations,
            'event_name': event_name,
            'event_id': event_id,
            'stop_name': stop_name,
            'stop_id': stop_id,
        }
        print(f'added sound {sid}: {event_name} variations={len(variations)} container={cid:#x}')

    # Update mixer0 child list
    cnt = struct.unpack_from('<I', mixer0_body, 45)[0]
    assert len(mixer0_body) == 49 + 4 * cnt
    m0_children = list(struct.unpack_from(f'<{cnt}I', mixer0_body, 49))
    m0 = mixer0_body[:45] + struct.pack('<I', cnt + len(new_containers)) + \
        b''.join(struct.pack('<I', x) for x in m0_children + new_containers)

    # Insert new sound/container objects right before mixer0 (children-before-parent)
    final_objs = objs[:mixer0_idx] + new_sound_objs + [(7, 0x54000000, m0)] + \
        objs[mixer0_idx + 1:] + new_tail_objs

    # Rebuild DIDX/DATA with new media sorted by id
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

    def chunk(cid, body):
        return cid + struct.pack('<I', len(body)) + body

    out = chunk(b'BKHD', bkhd) + chunk(b'DIDX', bytes(new_didx)) + \
        chunk(b'DATA', bytes(new_data)) + chunk(b'HIRC', bytes(hirc))
    os.makedirs(os.path.dirname(os.path.abspath(args.out_bank)), exist_ok=True)
    open(args.out_bank, 'wb').write(out)
    print(f'wrote {args.out_bank}: {len(out)} bytes, media={len(media)}, HIRC objects={len(final_objs)}')

    # Update report
    report['media'] = [{'id': mid, 'size': len(w)} for mid, w in media]
    hc = report.setdefault('hirc_counts', {})
    hc['sound'] = hc.get('sound', 0) + sound_serial
    hc['container'] = hc.get('container', 0) + len(new_containers)
    hc['action'] = hc.get('action', 0) + len([x for x in new_tail_objs if x[0] == 3])
    hc['event'] = hc.get('event', 0) + len([x for x in new_tail_objs if x[0] == 4])
    os.makedirs(os.path.dirname(os.path.abspath(args.report_out)), exist_ok=True)
    open(args.report_out, 'w', encoding='utf-8').write(json.dumps(report, indent=2, ensure_ascii=False))
    print(f'report: {args.report_out}')


if __name__ == '__main__':
    main()
