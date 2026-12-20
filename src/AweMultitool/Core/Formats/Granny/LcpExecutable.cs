// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Core.Formats.Granny;

/// <summary>The Lights, Camera, Pants! PC build used by both idle and material profiles.</summary>
/// <remarks>Matching the executable alone does not establish either profile's asset requirements.</remarks>
internal static class LcpExecutable
{
    /// <summary>Expected length of the supported sb_lcp.exe in bytes.</summary>
    internal const int Length = 860_160;

    /// <summary>SHA-256 of the supported executable.</summary>
    internal const string Revision = "c2c0d2c87ac55971c60a2741f83cabd7336c3737b512f651377d2a9aaa4d6742";
}
