// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Core.Formats.Granny;

/// <summary>Records measured source identities and anatomy for one complete Granny 2 actor rig.</summary>
/// <param name="Hierarchy">Exact authored joint names and their nearest authored-joint parents.</param>
/// <param name="Meshes">Unique source mesh identities and any required exclusive accessory joint.</param>
/// <param name="Head">Authored head joint whose complete descendant region is included.</param>
/// <param name="LeftEye">Measured left eye landmark in the actor's own anatomical frame.</param>
/// <param name="RightEye">Measured right eye landmark in the actor's own anatomical frame.</param>
/// <param name="FirstMouth">Upper lip or left mouth-side control, according to the explicit mouth policy.</param>
/// <param name="SecondMouth">Lower lip or right mouth-side control, according to the explicit mouth policy.</param>
/// <param name="UsesMouthCorners">Whether the mouth controls describe paired sides rather than upper/lower lips.</param>
/// <param name="AdditionalRegion">Explicit neck and proximal shoulder joints outside the head subtree.</param>
/// <param name="RequiredInfluences">Controls that must affect indexed geometry through a positive source weight.</param>
internal sealed record Gr2PortraitProfile(
    IReadOnlyList<(string Name, string? Parent)> Hierarchy,
    IReadOnlyList<(string Mesh, string? Joint)> Meshes,
    string Head, string LeftEye, string RightEye, string FirstMouth, string SecondMouth,
    bool UsesMouthCorners, IReadOnlyList<string> AdditionalRegion, IReadOnlyList<string> RequiredInfluences)
{
    private static readonly Gr2PortraitProfile Biologist = new(
        [
            ("Bone_00", null), ("Bone_01", "Bone_00"), ("Bone_02", "Bone_01"),
            ("Bone_03", "Bone_02"), ("Bone_04", "Bone_03"), ("Bone_05", "Bone_04"), ("Bone_06", "Bone_05"),
            ("Bone_07", "Bone_02"), ("Bone_08", "Bone_07"), ("Bone_09", "Bone_08"), ("Bone_10", "Bone_09"),
            ("Bone_31", "Bone_02"), ("Bone_11", "Bone_02"), ("Bone_12", "Bone_11"),
            ("Bone_20", "Bone_12"), ("Bone_19", "Bone_12"), ("Bone_18", "Bone_12"), ("Bone_17", "Bone_12"),
            ("Bone_13", "Bone_12"), ("Bone_14", "Bone_13"), ("Bone_15", "Bone_13"), ("Bone_16", "Bone_13"),
            ("Bone_21", "Bone_11"), ("Bone_22", "Bone_21"), ("Bone_23", "Bone_22"),
            ("Bone_24", "Bone_23"), ("Bone_25", "Bone_24"), ("Bone_26", "Bone_11"),
            ("Bone_27", "Bone_26"), ("Bone_28", "Bone_27"), ("Bone28", "Bone_28"),
            ("Bone_29", "Bone_28"), ("Bone_30", "Bone_29")
        ],
        [
            ("[MESH] Winthorp", null), ("Hat", "Bone_17"), ("Glasses", "Bone_18"),
            ("R_Eyebrow", "Bone_19"), ("L_Eyebrow", "Bone_20")
        ],
        "Bone_12", "Bone_20", "Bone_19", "Bone_15", "Bone_13", false,
        ["Bone_11", "Bone_21", "Bone_22", "Bone_26", "Bone_27"], []);

    // The September 16, 2005 LCP reporter's original model, exact hierarchy and weighted facial regions
    // were measured in ReporterPortraitInspection01 and confirmed by ReporterNativeFaceCapture01.
    // Box05/04 are mouth-side controls whose pivots lie inside the smile, not literal surface corners.
    private static readonly Gr2PortraitProfile Reporter = new(
        [
            ("Bip01", null), ("Bip01 Pelvis", "Bip01"), ("Bip01 Spine", "Bip01 Pelvis"),
            ("Bip01 Spine1", "Bip01 Spine"), ("Bip01 Neck", "Bip01 Spine1"), ("Bip01 Head", "Bip01 Neck"),
            ("Box09", "Bip01 Head"), ("Box08", "Bip01 Head"),
            ("Box07", "Bip01 Head"), ("Box06", "Bip01 Head"),
            ("Box02", "Bip01 Head"), ("Box03", "Box02"), ("Box04", "Box02"), ("Box05", "Box02"),
            ("Bip01 R Thigh", "Bip01 Spine"), ("Bip01 R Calf", "Bip01 R Thigh"),
            ("Bip01 R Foot", "Bip01 R Calf"), ("Bip01 R Toe0", "Bip01 R Foot"),
            ("Bip01 L Thigh", "Bip01 Spine"), ("Bip01 L Calf", "Bip01 L Thigh"),
            ("Bip01 L Foot", "Bip01 L Calf"), ("Bip01 L Toe0", "Bip01 L Foot"),
            ("Bip01 L Clavicle", "Bip01 Neck"), ("Bip01 L UpperArm", "Bip01 L Clavicle"),
            ("Bip01 L Forearm", "Bip01 L UpperArm"), ("Bip01 L Hand", "Bip01 L Forearm"),
            ("Bip01 L Finger1", "Bip01 L Hand"), ("Bip01 L Finger11", "Bip01 L Finger1"),
            ("Bip01 L Finger12", "Bip01 L Finger11"), ("Bip01 L Finger0", "Bip01 L Hand"),
            ("Bip01 L Finger01", "Bip01 L Finger0"), ("Bip01 L Finger02", "Bip01 L Finger01"),
            ("Bip01 R Clavicle", "Bip01 Neck"), ("Bip01 R UpperArm", "Bip01 R Clavicle"),
            ("Bip01 R Forearm", "Bip01 R UpperArm"), ("Bip01 R Hand", "Bip01 R Forearm"),
            ("Bip01 R Finger0", "Bip01 R Hand"), ("Bip01 R Finger01", "Bip01 R Finger0"),
            ("Bip01 R Finger02", "Bip01 R Finger01"), ("Bip01 R Finger1", "Bip01 R Hand"),
            ("Bip01 R Finger11", "Bip01 R Finger1"), ("Bip01 R Finger12", "Bip01 R Finger11")
        ],
        [("reporter", null)],
        "Bip01 Head", "Box09", "Box08", "Box05", "Box04", true,
        ["Bip01 Neck", "Bip01 L Clavicle", "Bip01 L UpperArm", "Bip01 R Clavicle", "Bip01 R UpperArm"],
        ["Box09", "Box08", "Box05", "Box04"]);

    /// <summary>Selects a candidate measured profile by its bounded shape before exact source identity admission.</summary>
    /// <param name="jointCount">The source skin's complete authored palette extent.</param>
    /// <param name="meshCount">The complete source mesh extent.</param>
    /// <returns>The candidate profile, or null outside both measured source shapes.</returns>
    internal static Gr2PortraitProfile? Find(int jointCount, int meshCount)
    {
        if (jointCount == Biologist.Hierarchy.Count && meshCount == Biologist.Meshes.Count) return Biologist;
        return jointCount == Reporter.Hierarchy.Count && meshCount == Reporter.Meshes.Count ? Reporter : null;
    }
}
