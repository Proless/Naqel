using System;
using System.Threading;
using System.Threading.Tasks;

namespace Naqel;

/// <summary>
/// A target that can copy content from some sources by itself, without it passing through the app, such as a folder on a
/// WebDAV server from another folder there. Its sessions are <see cref="ICopyingSession"/>s for those.
/// </summary>
public interface ICopyingTarget : ITransferTarget
{
    /// <summary>
    /// Whether it can be tried with <paramref name="source"/>. It answers at once, from what it knows without asking its server.
    /// </summary>
    bool CanCopy(ITransferSource source);
}

/// <summary>
/// A session whose target copies content by itself.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>The engine tries it first, with the whole content, or what's left of it, and transfers what wasn't copied as it
/// does any other, so whoever started the transfer needn't know which it was.</item>
/// <item>It isn't used where what's written is to be compared with what passed (<c>TransferOptions.ReadBack</c>), as
/// nothing passes.</item>
/// <item>The engine sets no time limit while it copies, as a server may say nothing until it's done, so the session has to
/// notice when its server went away.</item>
/// <item>It's asked again after a failure only when it's an <see cref="IDurableSession"/> too, from what that says is on the
/// disk on. Any other session is discarded then, as its server may still go on with the copy.</item>
/// </list>
/// </remarks>
public interface ICopyingSession
{
    /// <summary>
    /// Copies a range of what <paramref name="source"/> reads to the same place in the content written.
    /// </summary>
    /// <param name="source">The source, for which <see cref="ICopyingTarget.CanCopy"/> said yes</param>
    /// <param name="range">The bytes to copy, whose length is given</param>
    /// <param name="copied">Is told how many of them were copied so far, where the target knows</param>
    /// <param name="cancellationToken">Stops copying</param>
    /// <returns><c>false</c> when the target can't after all, and it's to be written instead</returns>
    Task<bool> CopyAsync(ITransferSource source, ByteRange range, IProgress<long> copied, CancellationToken cancellationToken);
}
