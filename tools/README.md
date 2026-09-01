# tools

Scripts and pipelines that support the tool but are not part of it. Nothing here is needed at
runtime; everything here exists so a result in `src/` or `docs/` can be re-derived and checked.

| Directory | What lives there |
|---|---|
| [`reverse-engineering/`](reverse-engineering/README.md) | Python scripts that read `Neutron.exe`, `NeutronSW.exe` and `OMT2.dll` directly — asset-table extraction and the executable probes behind `docs/re/` |
| [`ghidra/neutron/`](ghidra/neutron/README.md) | Headless Ghidra import and post-scripts for the same three binaries |
| `vendor/` | Provenance READMEs for third-party payloads. The payloads themselves are never committed |

Everything under `tools/` is tracked except generated output, Ghidra projects, vendored binaries
and caches; see the `tools/` section of `.gitignore` for the exact rules.

Install the pinned Python dependency before running the executable probes:

```powershell
python -m pip install -r tools/requirements.txt
```

The scripts that used to sit at this level — `extract-ase-classes.py`, `extract-gam-classes.py`,
`fix-class-textures.py`, `pe.py`, `strings.py` — now live in `reverse-engineering/`, which is also
where their documentation moved. Run them from the repo root with the corpus present at
`Sample/Builds/…/DATA1`.
