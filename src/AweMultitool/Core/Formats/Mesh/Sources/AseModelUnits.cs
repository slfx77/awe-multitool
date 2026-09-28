// SPDX-License-Identifier: 0BSD
using System.Globalization;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Retains the existing ASE unit-option API, shared by AWE's direct ASE and OMT readers.</summary>
public static class AseModelUnits
{
    /// <summary>The application reader option; shared writers do not interpret it.</summary>
    public const string OptionName = "source-meters-per-unit";

    /// <summary>Retains unknown units for inspection and preview, and requires an explicit assumption for conversion.</summary>
    /// <param name="context">The borrowed read purpose and immutable application options.</param>
    /// <returns>Unknown inspection or preview units, or the caller's positive finite factor marked Assumed.</returns>
    /// <exception cref="NotSupportedException">Conversion has no verified or explicitly supplied source scale.</exception>
    /// <exception cref="ArgumentException">The supplied invariant numeric factor is invalid.</exception>
    public static SceneUnits Resolve(ModelReadContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!context.AppOptions.TryGetValue(OptionName, out var value))
        {
            if (context.Purpose is ModelReadPurpose.Inspection or ModelReadPurpose.Preview) return SceneUnits.Unknown;
            throw new NotSupportedException("AWE model physical units are unresolved. Supply --source-meters-per-unit explicitly; --scale is an additional output multiplier.");
        }
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var factor) ||
            !double.IsFinite(factor) || factor <= 0)
            throw new ArgumentException("The source meters-per-unit factor must be finite and positive.", nameof(context));
        return new SceneUnits(factor, SceneValueProvenance.Assumed,
            "Explicit application reader option source-meters-per-unit; game physical scale has not been established.");
    }
}
