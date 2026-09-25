// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Tests.Core.Operations;

/// <summary>Exposes one owned fixture input whose first asynchronous retirement may fail before closing.</summary>
internal sealed class ModelPackageJobInputStream : MemoryStream
{
    private readonly bool _failFirstRetirement;

    /// <summary>Opens immutable fixture bytes and captures the requested single retirement failure.</summary>
    /// <param name="bytes">The borrowed immutable ASE fixture bytes.</param>
    /// <param name="failFirstRetirement">Whether the operation must return this stream for a cleanup retry.</param>
    internal ModelPackageJobInputStream(byte[] bytes, bool failFirstRetirement) : base(bytes, writable: false) =>
        _failFirstRetirement = failFirstRetirement;

    /// <summary>The number of asynchronous retirement attempts observed by this exact input.</summary>
    internal int RetirementAttempts { get; private set; }

    /// <summary>Fails the requested initial retirement, then closes successfully when the job adapter retries.</summary>
    /// <returns>A failed first attempt when requested, or completion after the stream closes.</returns>
    public override ValueTask DisposeAsync()
    {
        RetirementAttempts++;
        if (_failFirstRetirement && RetirementAttempts == 1)
            return ValueTask.FromException(new IOException("Synthetic first input retirement failure."));
        return base.DisposeAsync();
    }
}
