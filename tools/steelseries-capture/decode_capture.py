"""Decode a SteelSeries capture zip's .pcapng files (USBPcap, from Capture-SteelSeries.ps1).

Prints only what the PC sends to the 1038:1122 keyboard (SET_REPORT), decoded per PROTOCOL.md.
No dependencies (no tshark). Usage:  python -I decode_capture.py <folder-or-files...>
"""
import glob
import os
import struct
import sys


def _blocks(data):
    i, le = 0, '<'
    while i + 12 <= len(data):
        bt, bl = struct.unpack_from(le + 'II', data, i)
        if bt == 0x0A0D0D0A:  # section header: byte order
            le = '<' if data[i + 8:i + 12] == b'\x4d\x3c\x2b\x1a' else '>'
            bt, bl = struct.unpack_from(le + 'II', data, i)
        if bl < 12:
            return
        yield bt, data[i + 8:i + bl - 4], le
        i += bl


def packets(path):
    """(timestamp_s, usbpcap_packet_bytes) for each enhanced packet block."""
    for bt, body, le in _blocks(open(path, 'rb').read()):
        if bt == 6:
            _, th, tl, cap, _ = struct.unpack_from(le + 'IIIII', body, 0)
            yield ((th << 32) | tl) / 1e6, body[20:20 + cap]


def find_keyboard(path):
    """(bus, device) whose device descriptor says 1038:1122, else None."""
    for _, p in packets(path):
        hl = struct.unpack_from('<H', p, 0)[0]
        bus, dev = struct.unpack_from('<HH', p, 17)
        rest = p[hl:]
        if len(rest) >= 18 and rest[0] == 0x12 and rest[1] == 0x01 and rest[8:12] == b'\x38\x10\x22\x11':
            return bus, dev
    return None


def s8(b):
    return b - 256 if b > 127 else b


def decode(path, kb):
    print('=====', os.path.basename(path))
    t0 = None
    for ts, p in packets(path):
        hl, _, _, _, info, bus, dev, _, tt, _ = struct.unpack_from('<HQIHBHHBBI', p, 0)
        if (bus, dev) != kb or tt != 2 or info != 0 or hl < 28 or p[27] != 0:
            continue
        rest = p[hl:]
        bm, req, wv = struct.unpack_from('<BBH', rest, 0)
        if bm != 0x21 or req != 0x09:
            continue
        d = rest[8:]
        t0 = ts if t0 is None else t0
        kind = {0x02: 'output', 0x03: 'feature'}.get(wv >> 8, hex(wv))
        print('%7.3f  %02x  %s %d bytes' % (ts - t0, d[0], kind, len(d)))
        if d[0] == 0x0E:
            groups = {}
            for k in range(d[2]):
                e = d[4 + 12 * k:16 + 12 * k]
                groups.setdefault(bytes(e[:11]), []).append(e[11])
            for e, keys in groups.items():
                print('        base %s react %s %dms effect %d mode %d | %d keys: %s' % (
                    e[0:3].hex(), e[3:6].hex(), struct.unpack_from('<H', e, 6)[0], e[8], e[9], len(keys),
                    ' '.join('%02x' % k for k in keys)))
        elif d[0] == 0x0B:
            sc = [struct.unpack_from('<H', d, 0x84 + 2 * i)[0] >> 4 for i in range(3)]
            x, y, rx, ry, wl = struct.unpack_from('<hhHHH', d, 0x8C)
            print('        effect %d start rgb %s | wave x %d y %d rad %d/%d len %d | %d transitions, %d ms, inward %d' % (
                d[2], sc, x, y, rx, ry, wl, d[0x96], struct.unpack_from('<H', d, 0x98)[0], d[0x9A]))
            for k in range(d[0x96]):
                e = d[2 + 8 * k:10 + 8 * k]
                ms = struct.unpack_from('<H', e, 6)[0]
                dl = [s8(e[2]), s8(e[3]), s8(e[4])]
                print('          step %d: delta %s per ms x %d ms = %s' % (k, dl, ms, [round(v * ms / 16) for v in dl]))
        else:
            print('        ' + d[:8].hex(' ') + ' ... last byte %02x (leftover buffer)' % d[-1])


def main(args):
    files = []
    for a in args:
        files += sorted(glob.glob(os.path.join(a, '*.pcapng'))) if os.path.isdir(a) else [a]
    for f in files:
        kb = find_keyboard(f)
        if kb is None:
            print('=====', os.path.basename(f), ': no 1038:1122 descriptor in this file')
            continue
        decode(f, kb)


if __name__ == '__main__':
    main(sys.argv[1:] or ['.'])
