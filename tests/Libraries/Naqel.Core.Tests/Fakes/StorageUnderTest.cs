extern alias sftp;
extern alias smb;

using Naqel.Files;
using Naqel.Http;
using Naqel.Storage;
using Naqel.WebDav;
using sftp::Naqel.Sftp;
using smb::Naqel.Smb;

namespace Naqel.Core.Tests.Fakes;

public enum StorageKind
{
    Folder,
    WebDav,
    Sftp,
    Smb
}

/// <summary>
/// One of the storages files are written to, with what's behind it, for what all of them guarantee: a real folder, or one
/// on a server in memory; or on a real server, for a kind that <c>NAQEL_STORAGE_SERVERS</c> names one of, as
/// <c>build/test-storage-servers.sh</c> does.
/// </summary>
public sealed class StorageUnderTest : IDisposable
{
    // Each with its address and where the folder it serves is here, so the tests see what it has without asking it
    private static readonly IReadOnlyList<(Uri Address, string Folder)> Servers = [.. (Environment.GetEnvironmentVariable("NAQEL_STORAGE_SERVERS") ?? "")
        .Split([';'], StringSplitOptions.RemoveEmptyEntries).Select(server => server.Split('|')).Select(server => (new Uri(server[0]), server[1]))];

    /// <summary>Whether any kind is on a real server, which takes its time.</summary>
    public static bool OnServers => Servers.Count > 0;

    private readonly Func<IEnumerable<string>> _paths;
    private readonly Func<string, byte[]?> _content;
    private readonly Action<string, byte[]> _put;
    private readonly Action<string, string>? _link;
    private readonly Action? _breakConnections;
    private readonly Action? _loseRenameAnswer;
    private readonly List<IDisposable> _owned = [];
    private HttpClient? _client;

    public StorageUnderTest(StorageKind kind)
    {
        var server = Servers.FirstOrDefault(server => server.Address.Scheme == (kind switch { StorageKind.WebDav => "http", StorageKind.Sftp => "sftp", StorageKind.Smb => "smb", _ => "" }));
        if (kind == StorageKind.Folder || server.Address != null)
        {
            var folder = Own(new TempDirectory(server.Folder));
            if (server.Address == null)
            {
                Storage = new FileStorage(folder.Path);
                Elsewhere = new FileStorage(folder.File("elsewhere"));
            }
            else
            {
                Shared(folder.Path);
                Storage = Real(server.Address, Path.GetFileName(folder.Path));
                Elsewhere = Real(server.Address, Path.GetFileName(folder.Path) + "/elsewhere", share: "sealed");
            }
            _paths = () => Directory.GetFiles(folder.Path, "*", SearchOption.AllDirectories).Select(file => file.Substring(folder.Path.Length + 1).Replace(Path.DirectorySeparatorChar, '/'));
            _content = path => File.Exists(folder.File(path)) ? ReadAll(folder.File(path)) : null;
            _put = (path, content) =>
            {
                for (var (within, slash) = ("", path.IndexOf('/')); slash >= 0; slash = path.IndexOf('/', slash + 1))
                {
                    within = folder.File(path.Substring(0, slash));
                    if (!Directory.Exists(within))
                    {
                        Directory.CreateDirectory(within);
                        Shared(within);
                    }
                }
                // Also one that's open, as Windows asks for
                using var file = new FileStream(folder.File(path), FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                file.Write(content, 0, content.Length);
            };
            // Making one takes a privilege on Windows; and Samba and Apache show what a link leads to in its place, and don't say so
            if (!OperatingSystem.IsWindows() && kind is StorageKind.Folder or StorageKind.Sftp)
            {
                _link = (path, target) => File.CreateSymbolicLink(folder.File(path), Path.GetRelativePath(Path.GetDirectoryName(folder.File(path))!, folder.File(target)));
            }
            return;
        }
        switch (kind)
        {
            case StorageKind.WebDav:
                var dav = Own(new FakeWebDavServer());
                var client = Own(dav.CreateClient());
                Storage = new WebDavStorage(FakeWebDavServer.Root, new HttpTransport(client));
                Elsewhere = new WebDavStorage(new Uri(FakeWebDavServer.Root, "elsewhere/"), new HttpTransport(client));
                _paths = dav.Paths;
                _content = dav.ContentOf;
                _put = dav.AddFile;
                _loseRenameAnswer = () => dav.LosesRenameAnswer = true;
                break;
            case StorageKind.Sftp:
                var ssh = new FakeSftpServer();
                Storage = Own(new SftpStorage(new SftpOptions("nas.local", "me") { Folder = "files", Password = "secret" }, ssh.ConnectAsync));
                Elsewhere = Own(new SftpStorage(new SftpOptions("nas.local", "me") { Folder = "files/elsewhere", Password = "secret" }, ssh.ConnectAsync));
                _paths = () => ssh.PathsUnder("files");
                _content = path => ssh.FileAt("files/" + path);
                _put = (path, content) => ssh.AddFile("files/" + path, content);
                _link = (path, target) => ssh.AddLink("files/" + path, "files/" + target);
                _breakConnections = ssh.Disconnect;
                _loseRenameAnswer = () => ssh.LosesRenameAnswer = true;
                break;
            default:
                var share = new FakeSmbServer();
                Storage = Own(new SmbStorage(new SmbOptions("nas.local", "media", "me", "secret"), share.ConnectAsync));
                Elsewhere = Own(new SmbStorage(new SmbOptions("nas.local", "media", "me", "secret") { Folder = "elsewhere" }, share.ConnectAsync));
                _paths = share.Paths;
                _content = share.FileAt;
                _put = share.AddFile;
                _link = share.AddLink;
                _breakConnections = share.Disconnect;
                _loseRenameAnswer = () => share.LosesRenameAnswer = true;
                break;
        }
    }

    public IStorage Storage { get; }

    /// <summary>The folder <c>elsewhere</c> in it as a storage of its own, on the same server; Samba's in another share.</summary>
    public IStorage Elsewhere { get; }

    /// <summary>
    /// Every file that's there with its content, also partial ones, but not those Apache itself has of an upload until that's whole.
    /// </summary>
    public Dictionary<string, byte[]> Files() =>
        _paths().Where(path => !path[(path.LastIndexOf('/') + 1)..].StartsWith(".davfs.tmp", StringComparison.Ordinal)).Select(path => (Path: path, Content: _content(path))).Where(file => file.Content != null).ToDictionary(file => file.Path, file => file.Content!);

    /// <summary>Writes a file as someone else does, whatever is there, with its folders.</summary>
    public void Put(string path, byte[] content) => _put(path, content);

    /// <summary>Makes a link in a folder that's there, as someone else does, which not every storage has or tells of.</summary>
    /// <returns>Whether it did</returns>
    public bool Link(string path, string target)
    {
        _link?.Invoke(path, target);
        return _link != null;
    }

    /// <summary>Breaks every open connection, which nothing can where there are none or on a real server.</summary>
    /// <returns>Whether it did</returns>
    public bool BreakConnections()
    {
        _breakConnections?.Invoke();
        return _breakConnections != null;
    }

    /// <summary>
    /// Has the next rename done without an answer, which nothing can where a rename has its answer at once or on a real server.
    /// </summary>
    /// <returns>Whether it will be</returns>
    public bool LoseRenameAnswer()
    {
        _loseRenameAnswer?.Invoke();
        return _loseRenameAnswer != null;
    }

    public void Dispose() => _owned.AsEnumerable().Reverse().ToList().ForEach(each => each.Dispose());

    // The folder in the one the server serves, which is as well its address' path
    private IStorage Real(Uri address, string folder, string? share = null)
    {
        var path = address.AbsolutePath.Trim('/');
        var user = address.UserInfo.Split(':');
        switch (address.Scheme)
        {
            case "sftp":
                return Own(new SftpStorage(new SftpOptions(address.Host, user[0]) { Folder = $"{address.AbsolutePath}/{folder}", Password = user[1] }));
            case "smb":
                return Own(new SmbStorage(new SmbOptions(address.Host, share ?? path, user[0], user[1]) { Folder = folder }));
            default:
                return new WebDavStorage(new Uri(address, folder + "/"), new HttpTransport(_client ??= Own(new HttpClient { Timeout = Timeout.InfiniteTimeSpan })));
        }
    }

    // Also one that's open to be written, which Windows refuses to who doesn't share it
    private static byte[] ReadAll(string file)
    {
        using var open = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var content = new MemoryStream();
        open.CopyTo(content);
        return content.ToArray();
    }

    // A server's own user has to write into it too
    private static void Shared(string folder)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(folder, (UnixFileMode)0b111_111_111);
        }
    }

    private T Own<T>(T owned) where T : IDisposable
    {
        _owned.Add(owned);
        return owned;
    }
}

/// <summary>
/// Makes files to write anywhere in.
/// </summary>
public static class NewFiles
{
    /// <summary>Makes an empty file, whole, as its storage makes every file, and opens it to be written anywhere in it.</summary>
    public static async Task<IStorageFile> OpenNewAsync(this IStorage storage, string path, CancellationToken cancellationToken)
    {
        await using (var session = await storage.OpenWrite(path, WriteMode.Fail, null).OpenAsync(new TargetOpenRequest(new SourceInfo { Length = 0 }), cancellationToken))
        {
            await session.CompleteAsync(cancellationToken);
        }
        return await ((IStorageRandomAccess)storage).OpenAsync(path, write: true, cancellationToken);
    }
}
