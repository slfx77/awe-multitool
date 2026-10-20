# Shared gallery scroll and table Copy adoption

AWE adopts exact Shared commit `961d172d91d25cc6adff7758d39ae64e3f98d3d6`, a compatibility child of its previous `3f35ea72f41c3da85a5e177b79feee786f32e930` pin. Its only four changed runtime files are `ThumbnailGallery.xaml.cs`, `ThumbnailGallery.ScrollTrace.cs`, `TableState.cs`, and `HeaderRegistration.cs` in Shared WinUI.

The gallery retains independent List/Thumbnail scroll positions and selection while replacing items. Table Copy retains the registered schema cell so it remains available when gallery disposal detaches the borrowed header; removed or reparented cells remain ineligible.

Canonical Shared runtime `5b67d735a0d167321312b9b4300959f40f6ccd91` passed all 77 native gallery checks with five source documents bound to the actual products. This establishes Shared control behavior only. AWE's previous actual Models result remains four passed, one failed, and six unreached; adopting the pin does not close it.

Next acceptance uses AWE's own pinned dependencies: Shared WinUI 19041 and AWE Windows 26100 Release/Full builds, deployed source binding, and the unchanged 11-check Models GUI batch. Historical portable tests and conversion evidence retain their original source identities. No conversion or release readiness is inferred from this adoption.
