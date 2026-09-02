"""Repository-relative paths shared by the JN2 extraction scripts.

Keep this module free of binary parsing and third-party imports so corpus-only
probes can use it without loading either executable or requiring Capstone.
"""
import os


HERE = os.path.dirname(os.path.abspath(__file__))
REPO_ROOT = os.path.abspath(os.path.join(HERE, "..", "..", ".."))
REVERSE_ENGINEERING_ROOT = os.path.join(REPO_ROOT, "tools", "reverse-engineering")

JN2_DATA = os.path.join(
    REPO_ROOT,
    "Sample",
    "Builds",
    "The Adventures of Jimmy Neutron vs Jimmy Negatron (2002-8-28, PC - Final)",
    "DATA1",
)
JN1_DATA = os.path.join(
    REPO_ROOT,
    "Sample",
    "Builds",
    "Jimmy Neutron Boy Genius (2001-10-1, PC - Final)",
    "DATA1",
)

JN2_EXE = os.path.join(JN2_DATA, "Neutron2.exe")
JN1_EXE = os.path.join(REPO_ROOT, "Sample", "Backups", "Neutron.exe.orig")
