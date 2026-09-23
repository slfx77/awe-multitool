"""Corpus paths for the reverse-engineering probes.

Resolved from this file's own location so the probes keep working wherever the
repository lives. Override the repository root with AWEMULTITOOL_ROOT, or point
AWEMULTITOOL_DATA1 straight at an extracted DATA1 directory.
"""

import os

_HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.environ.get("AWEMULTITOOL_ROOT") or os.path.dirname(os.path.dirname(_HERE))

SAMPLE_BUILDS = os.path.join(ROOT, "Sample", "Builds")
BUILD_NAME = "Jimmy Neutron Boy Genius (2001-10-2, PC - Final)"
DATA1 = os.environ.get("AWEMULTITOOL_DATA1") or os.path.join(SAMPLE_BUILDS, BUILD_NAME, "DATA1")
NEUTRON_EXE = os.path.join(DATA1, "Neutron.exe")


def require_data1():
    """Return DATA1, or raise with an actionable message when it is absent."""
    if not os.path.isdir(DATA1):
        raise SystemExit(
            "Missing corpus directory: %s\n"
            "Set AWEMULTITOOL_ROOT or AWEMULTITOOL_DATA1 to locate it." % DATA1
        )
    return DATA1
