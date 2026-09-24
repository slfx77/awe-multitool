namespace AweMultitool.Core.Formats.Granny.Textures;

/// <summary>Adaptive symbol lookup independent of the texture's entropy revision.</summary>
internal interface IGr2BinkArithmeticModel
{
    /// <summary>Returns an existing symbol or the complemented negative slot of a new symbol.</summary>
    int Decompress(IGr2BinkRangeDecoder decoder);
    /// <summary>Associates a decoded uniform literal with the previously returned escape slot.</summary>
    void SetDecompressed(int escaped, int value);
}
