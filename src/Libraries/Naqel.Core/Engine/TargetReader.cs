using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Naqel.Engine;

/// <summary>
/// Reads back what a session wrote, from one range to the next, and goes on where it was after a transient failure, as often
/// as the retry policy allows.
/// </summary>
internal sealed class TargetReader : IDisposable
{
    // Each read of a storage on the network costs a round trip
    private const int SmallestBuffer = 1024 * 1024;

    private readonly IVerifiableSession _session;
    private readonly PartRunner _runner;
    // Not from a pool: a read that was given up may still write to it
    private readonly byte[] _buffer;
    private Stream? _content;
    private long _position;

    public TargetReader(IVerifiableSession session, PartRunner runner, int bufferSize)
    {
        _session = session;
        _runner = runner;
        _buffer = new byte[Math.Max(bufferSize, SmallestBuffer)];
    }

    /// <summary>
    /// Reads a range and hands it to <paramref name="read"/>, piece by piece.
    /// </summary>
    /// <param name="start">Where to start</param>
    /// <param name="length">How many bytes to read</param>
    /// <param name="until">Where what's read after this ends, as far as that follows without a gap, so it's asked for only once</param>
    /// <param name="read">Gets the bytes</param>
    /// <param name="token">Stops reading</param>
    /// <returns>Whether the target had all of it</returns>
    /// <exception cref="TransferFailedException">The target couldn't be read</exception>
    public async Task<bool> ReadAsync(long start, long length, long until, Action<ReadOnlyMemory<byte>> read, CancellationToken token)
    {
        for (var at = start; at < start + length;)
        {
            var most = (int)Math.Min(_buffer.Length, start + length - at);
            var count = await _runner.RetryAsync(TransferSide.Target, t => ReadOnceAsync(at, most, until, t), token).ConfigureAwait(false);
            if (count == 0)
            {
                return false;
            }
            read(_buffer.AsMemory(0, count));
            at += count;
        }
        return true;
    }

    private async Task<int> ReadOnceAsync(long at, int most, long until, CancellationToken token)
    {
        try
        {
            if (_content == null || _position != at)
            {
                Dispose();
                _content = await _runner.WithResponseTimeoutAsync(TransferSide.Target, t => _session.OpenReadAsync(new ByteRange(at, until - at), t), token).ConfigureAwait(false);
                _position = at;
            }
            var count = 0;
            await _runner.WithResponseTimeoutAsync(TransferSide.Target, async t => count = await _content.ReadAsync(_buffer.AsMemory(0, most), t).ConfigureAwait(false), token).ConfigureAwait(false);
            _position += count;
            return count;
        }
        catch (TransferException ex) when (ex.Side != TransferSide.Target)
        {
            Dispose();
            // A storage reads what it wrote as it reads any source, but the transfer's source has nothing to do with it
            throw new TransferException(ex.Message, ex.Kind, ex.IsTransient, TransferSide.Target, ex.RetryDelay, ex);
        }
        catch (Exception)
        {
            Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        _content?.Dispose();
        _content = null;
    }
}
