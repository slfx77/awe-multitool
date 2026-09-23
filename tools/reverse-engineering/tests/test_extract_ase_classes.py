"""Synthetic registration regressions; no executable corpus or generated output required."""

import importlib.util
from pathlib import Path
import struct
import unittest


_SPEC = importlib.util.spec_from_file_location(
    'extract_ase_classes', Path(__file__).resolve().parents[1] / 'extract-ase-classes.py')
extractor = importlib.util.module_from_spec(_SPEC)
_SPEC.loader.exec_module(extractor)


def push(address):
    """Encode an x86 immediate address argument without depending on a disassembler."""
    return b'\x68' + struct.pack('<I', address)


class AnimationArgumentsTests(unittest.TestCase):
    """Check argument ownership across the observed adjacent virtual-call layout."""

    def test_adjacent_registrations_pair_the_following_tag(self):
        """A previous call's tag in the scan window cannot label the current ASE."""
        names = {0x4ED810: 'bennywalk.ase', 0x4ED808: 'HIWALK',
                 0x4ED7F8: 'bennytalk.ASE', 0x4ED7F0: 'HITALK'}
        # Observed forms: mov eax,[esi] / mov edx,[esi], argument pushes,
        # optional mov ecx,esi, then call [eax/edx+0xD8].
        first = b'\x8b\x06' + push(0x4ED810) + push(0x4ED808)
        first += b'\xc6\x86\x35\x06\x00\x00\x01\xff\x90\xd8\x00\x00\x00'
        second = b'\x8b\x16' + push(0x4ED7F8) + push(0x4ED7F0)
        second += b'\x8b\xce\xff\x92\xd8\x00\x00\x00'
        data = first + second
        calls = list(extractor.CALL_ANIM.finditer(data))

        self.assertEqual(2, len(calls))
        self.assertEqual(('bennywalk.ase', 'HIWALK'),
                         extractor.animation_arguments(data, calls[0].start(), names))
        self.assertEqual(('bennytalk.ASE', 'HITALK'),
                         extractor.animation_arguments(data, calls[1].start(), names))

    def test_missing_or_unresolved_tag_does_not_borrow_an_earlier_string(self):
        """Incomplete evidence keeps the ASE membership and reports an unknown tag."""
        names = {0x1000: 'PREVIOUS', 0x1100: 'current.ase'}
        for suffix in (b'', push(0x1200)):
            with self.subTest(suffix=suffix):
                data = push(0x1000) + push(0x1100) + suffix
                self.assertEqual(('current.ase', None),
                                 extractor.animation_arguments(data, len(data), names))

    def test_no_ase_argument_does_not_create_a_registration(self):
        """A tag alone is insufficient evidence of a registered animation mesh."""
        data = push(0x1000)
        self.assertIsNone(extractor.animation_arguments(data, len(data), {0x1000: 'HISTOP'}))


if __name__ == '__main__':
    unittest.main()
