using System;
using System.Threading;
using System.Threading.Tasks;

namespace Naqel.Storage;

/// <summary>
/// A file on a server while a transfer writes it, under a name of its own (<see cref="StorageFileNames"/>), and how it takes
/// the name asked for once it's whole, or the next free one, for a storage's session to complete with.
/// </summary>
internal sealed class PartialFile
{
    private readonly string _root;
    private readonly string _wanted;
    private readonly WriteMode _mode;
    private string? _trying;

    /// <summary>
    /// The partial file at <paramref name="partialPath"/> for the file at <paramref name="path"/>.
    /// </summary>
    /// <param name="root">The storage's folder with its server, by which files that take the same name wait for each other
    /// (<see cref="PathLock"/>)</param>
    /// <param name="partialPath">Where the file is until it's whole</param>
    /// <param name="path">Where it goes</param>
    /// <param name="mode">What to do when something is there</param>
    public PartialFile(string root, string partialPath, string path, WriteMode mode)
    {
        _root = root ?? throw new ArgumentNullException(nameof(root));
        PartialPath = partialPath ?? throw new ArgumentNullException(nameof(partialPath));
        Path = _wanted = path ?? throw new ArgumentNullException(nameof(path));
        _mode = mode;
    }

    /// <summary>
    /// Where the file is until it's whole.
    /// </summary>
    public string PartialPath { get; }

    /// <summary>
    /// Where the file goes; with <see cref="WriteMode.KeepBoth"/>, where it went is known once it has its name.
    /// </summary>
    public string Path { get; private set; }

    /// <summary>
    /// Renames the partial file to the path asked for, or with <see cref="WriteMode.KeepBoth"/> to the first of
    /// <c>name (1).ext</c>, <c>name (2).ext</c> and so on that's free. It can be called again after it failed: an earlier
    /// rename whose answer never came counts.
    /// </summary>
    /// <param name="rename">Renames it to a path, in one step, and answers whether it did: it doesn't when something is there
    /// and it isn't to replace that</param>
    /// <param name="exists">Whether something is at a path</param>
    /// <param name="cancellationToken">Stops waiting for another that takes the same name</param>
    /// <exception cref="TransferException">Something is there, with <see cref="WriteMode.Fail"/></exception>
    public async Task TakeNameAsync(Func<string, bool, Task<bool>> rename, Func<string, Task<bool>> exists, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rename);
        ArgumentNullException.ThrowIfNull(exists);
        // No one else renames it, so where it's gone, the rename that was tried did it
        if (_trying is { } tried && !await exists(PartialPath).ConfigureAwait(false) && await exists(tried).ConfigureAwait(false))
        {
            Path = tried;
            return;
        }
        for (var number = 0; ; number++)
        {
            var path = number == 0 ? _wanted : StorageFileNames.WithNumber(_wanted, number);
            using (await PathLock.AcquireAsync(_root, path, cancellationToken).ConfigureAwait(false))
            {
                _trying = path;
                if (await rename(path, _mode == WriteMode.Overwrite).ConfigureAwait(false))
                {
                    Path = path;
                    return;
                }
                _trying = null;
            }
            if (_mode != WriteMode.KeepBoth)
            {
                throw new TransferException($"There's something at '{path}' already", TransferErrorKind.AlreadyExists, side: TransferSide.Target);
            }
        }
    }

    /// <summary>
    /// Fails when the partial file, with <paramref name="actual"/> bytes, is shorter than the <paramref name="expected"/>
    /// written: it lost some, which giving it its length would only hide.
    /// </summary>
    /// <returns>Whether it's longer, and has to be cut</returns>
    /// <exception cref="TransferException">It's too short</exception>
    public bool CheckLength(long actual, long expected) => actual >= expected
        ? actual > expected
        : throw new TransferException($"The file '{PartialPath}' has {actual} bytes of the {expected} written", TransferErrorKind.Integrity, side: TransferSide.Target);
}
