# Shared audio artwork adoption

September 28, 2026; Milestone 3 / TB2–TB3. Tested AWE `a23bf59` pins Shared
`d2596c5d3ef0ec37dd6a689b326befe1ed9b3d73` through its existing submodule.

Audio uses Shared's thumbnail items, bounded worker, native artwork reader and
the window's existing 512 MiB cache. The adapter prepares the unchanged original
WAVE occurrence and retains its source lease until worker retirement. Files
uses the same artwork helper for WAVE, and the Windows-first media thumbnail
operation for other audio. Missing artwork retains the music-note fallback and
metadata; playback/waveform preparation remains independent.

Changed application files: `AudioArtworkProducer.cs`, `AudioEntryRow.cs`,
`AudioTab.Thumbnails.cs`, `AudioTab.xaml.cs`, `AudioTab.Checks.cs`,
`ArchiveThumbnailProducer.cs` and the cache injection in `MainWindow.xaml.cs`.
The original-byte preparation operation and game readers are unchanged.

The final Windows Release build has zero warnings/errors. The actual application
shows embedded MP3/WAV artwork in Files and WAV artwork in Audio; absent and
malformed images retain notes and durations. Accessible metadata includes source,
format, length, loops and cues. Export checks survive List/Thumbnail switching
without selecting or playing a preview. It remains open in Audio as PID 43120.

Receipts: canonical Shared `TestOutput/archive-waveform-20260914/` contains
`AudioArtworkAweGui03/result.json`, seven hashes in `launch.json`, and
`interaction.json`. Earlier `Gui01` preserves the repaired compile failure;
`Gui02` preserves the two ValueTask warnings fixed in the tested source. Shared's
`AudioArtworkNative02` passes 44 native assertions at the exact adopted pin.

These are loose synthetic fixtures with ID3/APIC art, not a broad game corpus or
archive acceptance claim. No deterministic mid-extraction cancellation, live
localization, private-game artwork or new platform/publish validation is claimed.
Other application pins and Bethesda work are unchanged; full migration remains
incomplete. No new decoder dependency, backups or publication was introduced.
