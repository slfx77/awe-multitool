# Scene dialogue/audio binding (development)

`DialogueAudioResolver` implements the corpus-observed PC layout used by Lights, Camera, Pants!,
identified as `lcp-pc-scene-vo-v1`. It applies to an original `Dialogue/<scene>.sbt` table beside
the install's `VO` directory. Header names come from `DialogueTable`; values remain authored.
A row is eligible only when its `Scene` equals the table stem (case-insensitive) and `Conver.`,
`Thread`, and `Nest` each contain exactly one lowercase ASCII letter. The candidate path is:

```text
VO/<Scene>/<Scene><Conver.><Thread><Nest>.sbv
```

Matching is scoped to that table's containing install and exact relative path. A different scene
or install with the same basename is never a fallback. The file must be a valid original RIFF
WAVE; recovered sounds and unrelated OMT chunks are not candidates for this profile.

The September 9, 2026 corpus probe covered 99 LCP PC tables and 3,148 source rows. It found 1,082
unique matches, 140 missing paths, 13 ambiguous rows, and 1,913 unsupported rows. Many unsupported
rows are empty authoring templates. The ambiguous rows occur in `ml_caveexit.sbt` and
`TA_2gateclose.sbt`: multiple source rows declare the same scene/conversation/thread/nest key.
The resolver reports the conflict rather than choosing a line. Case-colliding original audio
paths are also ambiguous, even if their payloads happen to be identical.

This is observed corpus path association. It does not prove speaker recognition by listening,
lip synchronization, animation bindings, or the runtime's treatment of malformed/template rows.
Numeric identifiers, other extensions or directory layouts, implicit scene inheritance, filename
guesses, and mappings for other games remain explicitly unsupported.

## Identity and commands

The JSON report includes schema version, profile, containing source root, original table-relative
path and SHA-256, source line index, all four binding fields, speaker/text, expected path, status,
reason, and every candidate's original relative path and SHA-256. Line zero is the header; IDs
such as `Dialogue/BM_Front.sbt#line=1` refer to the original decoded source line, not a filtered
list position. Blank or unsupported lines do not shift later identities.

```text
AweMultitool dialogue-audio DATA1/Dialogue/BM_Front.sbt
AweMultitool dialogue-audio DATA1/Dialogue/BM_Front.sbt --row 1
AweMultitool dialogue-audio DATA1/Dialogue/BM_Front.sbt --row 1 -o exported
```

Inspection succeeds while reporting missing/ambiguous/unsupported rows in JSON. Export requires
an explicit source row with one unique match, preserves `VO/<scene>/...` under the output root,
and refuses existing output files. The exported WAVE contains the original bytes. Playback and
export recheck the audio size/hash, so a changed file requires refresh. Cancellation is checked
between discovery/read operations and before the atomic output commit. Exit codes are 0 for a
completed report/export, 1 for read/export failure, 2 for an invalid selected row or missing
`--row` with output, and 130 for cancellation.

The Scripts details pane offers Play/Pause/Stop only for a unique match and displays other
statuses with their reason. Source retirement and row changes stop playback and cancel pending
work. Asynchronous results cannot replace newer selections. Preview cache files belong to each
player instance; the Audio and Scripts players cannot delete one another's files. Detailed
dialogue strings currently use English; full localization remains staged work.

## Fixtures and verification

The bounded fixture is LCP PC `DATA1/Dialogue/BM_Front.sbt`, line 1, with original
`DATA1/VO/BM_Front/BM_Frontaaa.sbv`. SHA-256:

| File | SHA-256 |
|---|---|
| `BM_Front.sbt` | `258dbede1741eedea8ffc20bb0fba3c89d9383418b27588461bc002e745beb21` |
| `BM_Frontaaa.sbv` | `9019ca3385dbf7c7ad6bbc0950274a714aaf242b4eb0e76fc6a538e84ce81f63` |

Synthetic regressions cover scene isolation, conflicting rows and filenames, unsupported layouts,
foreign sources, content replacement/append, cancellation, JSON status, explicit selection and
overwrite refusal. A bounded real-file test pins the table/voice identity. An explicit corpus
test pins all four coverage counts; absence of its external corpus produces an explicit skip.
Completed Windows and Linux build, runtime and GUI verification is recorded in `docs/modernization.md`.
No game bytes or sound banks are added to source or packages.
