// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Mesh.Sources;
using Slfx77.Multitool.Core.Models.Export;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Supplies deterministic capacity for tiny authored fixtures while retaining production admission and conversion.</summary>
internal static class ModelWorkflowTestMemory
{
    /// <summary>Creates a real gate with sufficient observed capacity for the bounded model fixtures.</summary>
    /// <returns>An independent gate retaining the production estimate, reserve and watchdog.</returns>
    internal static ModelMemoryGate CreateGate() => new(static () => new ModelMemorySample(64L * 1024 * 1024 * 1024));

    /// <summary>Creates a real gate that observes the undersized Linux guest and expires its admission wait without sleeping.</summary>
    /// <returns>An independent gate that refuses before model decoding or publication.</returns>
    internal static ModelMemoryGate CreateDeniedGate() => new(static () => new ModelMemorySample(1900L * 1024 * 1024),
        new ExpiredAdmissionClock());

    /// <summary>Retains AWE's registered readers, output planner and writers for GUI job execution.</summary>
    /// <param name="memoryGate">An explicit gate, or the sufficient fixture observation.</param>
    /// <returns>The real conversion operation with unchanged per-item memory estimates.</returns>
    internal static ModelConvertOperation CreateConversionOperation(ModelMemoryGate? memoryGate = null)
    {
        var writers = ModelWorkflow.CreateWriters();
        return new(new ModelOutputPlanner(ModelWorkflow.CreateReaders(), writers), writers, memoryGate ?? CreateGate());
    }

    /// <summary>Expires only the insufficient-capacity wait without introducing wall-clock delays.</summary>
    private sealed class ExpiredAdmissionClock : TimeProvider
    {
        private long _timestamp;

        /// <summary>Uses ticks so the production elapsed-time calculation retains its normal units.</summary>
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        /// <summary>Advances past the existing admission timeout on the next observation.</summary>
        /// <returns>A monotonically increasing timestamp.</returns>
        public override long GetTimestamp() => Interlocked.Add(ref _timestamp, TimeSpan.TicksPerMinute);
    }
}
