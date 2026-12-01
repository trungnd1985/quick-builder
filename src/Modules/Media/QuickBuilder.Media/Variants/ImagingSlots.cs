using Microsoft.Extensions.Options;

namespace QuickBuilder.Media.Variants;

/// <summary>
/// The bound on how many images one instance decodes and encodes at the same time, shared by
/// variants and crops (013 FR-029, research MV-12; 070 FR-016, research IP-08).
/// </summary>
/// <remarks>
/// Sized by <c>Media:Variants:MaxConcurrent</c>. A slot is held until the encoder has really
/// stopped, even when its caller stops waiting at a timeout: that is what keeps CPU and memory
/// bounded. A singleton, so every request on the instance shares it.
/// </remarks>
internal sealed class ImagingSlots : IDisposable
{
    private readonly SemaphoreSlim _slots;

    public ImagingSlots(IOptions<MediaOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var count = options.Value.Variants.MaxConcurrent;
        _slots = new SemaphoreSlim(count, count);
    }

    /// <summary>Waits for a slot. Throws <see cref="OperationCanceledException"/> when the token is cancelled first.</summary>
    public Task WaitAsync(CancellationToken cancellationToken) => _slots.WaitAsync(cancellationToken);

    /// <summary>Gives back a slot taken with <see cref="WaitAsync"/>.</summary>
    public void Release() => _slots.Release();

    /// <summary>
    /// Gives back a slot once <paramref name="work"/> has finished: at once when it already has,
    /// otherwise when it does, observing any exception it ends with.
    /// </summary>
    public void ReleaseAfter(Task work)
    {
        ArgumentNullException.ThrowIfNull(work);

        if (work.IsCompleted)
        {
            _ = work.Exception;
            _slots.Release();
            return;
        }

        _ = work.ContinueWith(
            t => { _ = t.Exception; _slots.Release(); },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    public void Dispose() => _slots.Dispose();
}
