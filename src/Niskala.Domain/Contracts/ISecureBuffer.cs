namespace Niskala.Domain.Contracts;

/// <summary>
/// A fixed-size byte buffer whose contents can be zeroed deterministically.
/// </summary>
public interface ISecureBuffer : IDisposable
{
    /// <summary>
    /// The buffered bytes. Empty after <see cref="IDisposable.Dispose"/>.
    /// </summary>
    ReadOnlySpan<byte> Span { get; }

    /// <summary>
    /// Returns a defensive copy of the buffered bytes.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The buffer has been disposed.</exception>
    byte[] Copy();
}
