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
/// on a server in memory.
/// </summary>
public sealed class StorageUnderTest : IDisposable
{
    private readonly Func<IEnumerable<string>> _paths;
    private readonly Func<string, byte[]?> _content;
    private readonly Action<string, byte[]> _put;
    private readonly Action _breakConnections;
    private readonly Action _loseRenameAnswer;
    private readonly List<IDisposable> _owned = [];

    public StorageUnderTest(StorageKind kind)
    {
        switch (kind)
        {
            case StorageKind.Folder:
                var temp = Own(new TempDirectory());
                Storage = new FileStorage(temp.Path);
                _paths = () => Directory.GetFiles(temp.Path, "*", SearchOption.AllDirectories).Select(file => file.Substring(temp.Path.Length + 1).Replace(Path.DirectorySeparatorChar, '/'));
                _content = path => File.Exists(temp.File(path)) ? File.ReadAllBytes(temp.File(path)) : null;
                _put = (path, content) =>
                {
                    // Also one that's open, as Windows asks for
                    using var file = new FileStream(temp.File(path), FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                    file.Write(content, 0, content.Length);
                };
                _breakConnections = () => { };
                _loseRenameAnswer = () => { };
                break;
            case StorageKind.WebDav:
                var dav = Own(new FakeWebDavServer());
                Storage = new WebDavStorage(FakeWebDavServer.Root, new HttpTransport(Own(dav.CreateClient())));
                _paths = dav.Paths;
                _content = dav.ContentOf;
                _put = dav.AddFile;
                _breakConnections = () => { };
                _loseRenameAnswer = () => dav.LosesRenameAnswer = true;
                break;
            case StorageKind.Sftp:
                var ssh = new FakeSftpServer();
                Storage = Own(new SftpStorage(new SftpOptions("nas.local", "me") { Folder = "files", Password = "secret" }, ssh.ConnectAsync));
                _paths = () => ssh.PathsUnder("files");
                _content = path => ssh.FileAt("files/" + path);
                _put = (path, content) => ssh.AddFile("files/" + path, content);
                _breakConnections = ssh.Disconnect;
                _loseRenameAnswer = () => ssh.LosesRenameAnswer = true;
                break;
            default:
                var share = new FakeSmbServer();
                Storage = Own(new SmbStorage(new SmbOptions("nas.local", "media", "me", "secret"), share.ConnectAsync));
                _paths = share.Paths;
                _content = share.FileAt;
                _put = share.AddFile;
                _breakConnections = share.Disconnect;
                _loseRenameAnswer = () => share.LosesRenameAnswer = true;
                break;
        }
    }

    public IStorage Storage { get; }

    /// <summary>Every file that's there with its content, also partial ones.</summary>
    public Dictionary<string, byte[]> Files() =>
        _paths().Select(path => (Path: path, Content: _content(path))).Where(file => file.Content != null).ToDictionary(file => file.Path, file => file.Content!);

    /// <summary>Writes a file as someone else does, whatever is there.</summary>
    public void Put(string path, byte[] content) => _put(path, content);

    /// <summary>Breaks every open connection; nothing where there are none.</summary>
    public void BreakConnections() => _breakConnections();

    /// <summary>Has the next rename done without an answer; nothing where a rename has its answer at once.</summary>
    public void LoseRenameAnswer() => _loseRenameAnswer();

    public void Dispose() => _owned.AsEnumerable().Reverse().ToList().ForEach(each => each.Dispose());

    private T Own<T>(T owned) where T : IDisposable
    {
        _owned.Add(owned);
        return owned;
    }
}
