using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Localization;
using Slfx77.Multitool.Core.Localization;
using Slfx77.Multitool.WinUI.Images;

namespace AweMultitool;

/// <summary>Supplies retained canvas metadata to shared native row and thumbnail presentation.</summary>
public sealed class CanvasGalleryItem : ThumbnailItem<CanvasRef>
{
    private IStringCatalog _catalog = AppStrings.Create();

    /// <summary>The initial display catalog; source names and serialized identities remain invariant.</summary>
#pragma warning disable S2292 // Keep public initialization init-only; later changes require SetDisplayCatalog to refresh metadata.
    public IStringCatalog DisplayCatalog { get => _catalog; init => _catalog = value; }
#pragma warning restore S2292

    /// <summary>Reports header dimensions and container bit depth without decoding pixels.</summary>
    public override string Caption
    {
        get
        {
            if (Reference.Info is not { } info) return _catalog.GetString("Canvas.HeaderUnreadable");
            if (Reference.Origin == CanvasOrigin.LooseFile) return $"{info.Width}×{info.Height}";
            return _catalog.Format("Canvas.Caption", info.Width, info.Height, info.Depth);
        }
    }

    /// <summary>Distinguishes recovered container data from loose source files.</summary>
    public override string Badge => Reference.Origin switch
    {
        CanvasOrigin.Recovered => _catalog.GetString("Canvas.Recovered"),
        CanvasOrigin.LooseFile => _catalog.GetString("Canvas.Loose"),
        _ => string.Empty
    };

    /// <summary>Includes every row fact, complete paths and source identity in accessible native tooltips.</summary>
    public override string Metadata
    {
        get
        {
            var origin = _catalog.GetString(Reference.Origin switch
            {
                CanvasOrigin.Recovered => "Canvas.Recovered",
                CanvasOrigin.LooseFile => "Canvas.Loose",
                _ => "Canvas.Live"
            });
            List<string> facts = [DisplayName, Reference.SourcePath, Caption,
                Fact("Fact.Source", origin)];
            if (Reference.RelativeDirectory.Length > 0) facts.Add(Reference.RelativeDirectory);
            if (Reference.Origin != CanvasOrigin.LooseFile)
            {
                if (Reference.ChunkId >= 0) facts.Add(Fact("Fact.Chunkid", Reference.ChunkId.ToString(_catalog.Culture)));
                facts.Add(Fact("Canvas.Offset", $"0x{Reference.Offset:X}"));
            }
            if (Reference.Length > 0)
                facts.Add(Fact("Fact.Storedbytes", Reference.Length.ToString("N0", _catalog.Culture)));
            if (Reference.Info is { } info)
            {
                facts.Add(Fact("Fact.Depth", _catalog.Format("Canvas.Depth", info.Depth)));
                facts.Add(Fact("Fact.Transparency", _catalog.GetString(info.Transparency switch
                {
                    TransparencyKind.ColorKey => "Canvas.ColorKey",
                    TransparencyKind.AlphaChannel => "Canvas.Alpha",
                    _ => "Canvas.NoTransparency"
                })));
                if (info.Omt is { } omt)
                {
                    facts.Add(Fact("Fact.Packunit", _catalog.Format("Canvas.Bytes", omt.PackUnitSize)));
                    facts.Add(Fact("Fact.Rowbytes", omt.RowBytes.ToString("N0", _catalog.Culture)));
                    if (omt.PaletteKind != "none")
                        facts.Add(Fact("Fact.Palette", _catalog.Format("Canvas.Palette", omt.PaletteKind, omt.PaletteEntries)));
                }
            }
            return string.Join(Environment.NewLine, facts);
        }
    }

    /// <summary>Refreshes current display bindings without changing the reference, bitmap or selection.</summary>
    /// <param name="catalog">The current application display catalog.</param>
    public void SetDisplayCatalog(IStringCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        _catalog = catalog;
        RefreshMetadata();
    }

    /// <summary>Formats one metadata label and value using the display catalog.</summary>
    private string Fact(string labelKey, string value) =>
        _catalog.Format("Canvas.Fact", _catalog.GetString(labelKey), value);
}
