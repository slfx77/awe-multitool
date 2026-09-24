namespace AweMultitool.Core.Formats.Granny.Textures;

/// <summary>Entropy interval operations shared by the two Granny texture bitstream revisions.</summary>
internal interface IGr2BinkRangeDecoder
{
    /// <summary>Returns the current cumulative frequency without consuming its interval.</summary>
    int Get(int scale);
    /// <summary>Consumes an admitted nonempty interval within the declared scale.</summary>
    void Remove(int low, int count, int scale);
    /// <summary>Consumes one uniform symbol from zero through scale minus one.</summary>
    int GetValue(int scale);
    /// <summary>Throws when the owning texture preparation has been canceled.</summary>
    void ThrowIfCancellationRequested();
}
