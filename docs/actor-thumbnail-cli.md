# Actor thumbnail generation

Run the Windows build from a terminal; it uses Direct3D 12 offscreen and opens no window:

```powershell
& .\AweMultitool.exe generate-actor-thumbnails 'D:\Games\SpongeBob BFBB' --output 'D:\Thumbnails\BFBB'
```

Use `--filter SB_Model --limit 1` for a single-model check. `--size 512` is the default square PNG extent (maximum 2048). Existing PNG files are skipped; `--force` replaces them only after a complete image is prepared and does not bypass the thumbnail cache.

The command shares the application's thumbnail cache and its configured limit, including Off. Current source and companion content, appearance, size and capture settings determine whether saved pixels can be reused. Each completed PNG is reported as `generated` or `cached`; `skipped-existing` means the destination already existed and was left untouched. To check persistent reuse, run the same selection in a fresh process with a different output directory and look for `cached`. Successful output alone does not prove a cache hit.

The command catalogs the specified installation and probes loose Granny 1/2 models. It uses the same source companions, verified initial outfit/idle, authored anatomy and transparent portrait framing as the native thumbnail gallery. No general actor classification is inferred from a filename. Models without a supported portrait binding are reported as unsupported. Other formats and packed-only installations are not currently discovered by this command. The portable build reports that native rendering is unavailable.

`--filter` matches a source-relative path, ignoring case. `--limit` bounds selected Granny file candidates before probing, including animation-only, unsupported and existing items; it is not a target number of successful images. Stable filenames combine the model stem and an installation/source-relative identity hash so equal names in different folders or installations do not collide.

Each run writes a unique `actor-thumbnails-*.jsonl` report with source identity, destination, size, per-item result and separate generated, cached and skipped totals. Ordinary item failures do not stop the batch. Ctrl+C preserves completed PNGs and recorded results. Exit codes: `0` completed selection, `1` partial failure or unsupported candidates alongside successful items, `2` no supported result or unavailable native rendering, `130` cancellation. Resource-retirement failures stop further work. The command retries that cleanup once, including after cancellation, without restarting the batch or rewriting completed outputs. Successful cleanup still reports the original failure and exits with `1`. If cleanup fails again, an in-process caller receives the exact retained owner together with both failures so it can complete cleanup.
