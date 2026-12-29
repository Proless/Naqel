extern alias smb;
using System.Net;
using System.Net.Sockets;
using smb::Naqel.Smb;
using SMBLibrary;
using SMBLibrary.Authentication.GSSAPI;
using SMBLibrary.Authentication.NTLM;
using SMBLibrary.Server;
using FileAttributes = SMBLibrary.FileAttributes;

namespace Naqel.Core.Tests.Storage;

/// <summary>
/// The connection to an SMB server itself, over the network to SMBLibrary's own: what it does where the server hangs up,
/// as one does that stops.
/// </summary>
public sealed class SmbLibraryConnectionTests : IDisposable
{
    private readonly Server _server = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _server.Dispose();

    private static Task<ISmbFile> OpenAsync(ISmbConnection connection) => connection.OpenAsync("film.mkv", SmbOpenMode.Read, Token);

    private Task<ISmbConnection> ConnectAsync() =>
        SmbLibraryConnection.ConnectAsync(new SmbOptions("127.0.0.1", "media", "me", "secret") { Port = _server.Port }, Token);

    // The server has 30 seconds to answer, which isn't waited for
    private static async Task AssertGoneAsync(Task request)
    {
        var error = await Assert.ThrowsAsync<TransferException>(() => request.WaitAsync(TimeSpan.FromSeconds(10), Token));
        Assert.Equal(TransferErrorKind.Network, error.Kind);
        Assert.True(error.IsTransient);
    }

    [Fact]
    public async Task Requests_fail_soon_where_the_server_hangs_up_instead_of_answering()
    {
        using var connection = await ConnectAsync();
        var file = await OpenAsync(connection);
        _server.HoldBack();
        var first = file.ReadAsync(0, 1000, Token);
        var second = file.ReadAsync(1000, 1000, Token);
        await _server.Asked.WaitAsync(Token);

        _server.HangUp();

        await AssertGoneAsync(first);
        await AssertGoneAsync(second);
        Assert.False(connection.IsConnected);
    }

    [Fact]
    public async Task An_answer_that_takes_its_time_is_waited_for()
    {
        using var connection = await ConnectAsync();
        var file = await OpenAsync(connection);
        _server.HoldBack();
        var read = file.ReadAsync(0, 1000, Token);
        await _server.Asked.WaitAsync(Token);
        await Task.Delay(TimeSpan.FromSeconds(2), Token);
        Assert.False(read.IsCompleted);

        _server.Answer();

        Assert.Equal(new byte[1000], await read.WaitAsync(TimeSpan.FromSeconds(10), Token));
    }

    /// <summary>
    /// SMBLibrary's server with a file of nothing but zeros, behind a relay that can hold its answers back, and hang up.
    /// </summary>
    private sealed class Server : INTFileStore, IDisposable
    {
        private readonly PortedServer _server;
        private readonly TcpListener _relay = new(IPAddress.Loopback, 0);
        private readonly ManualResetEventSlim _answers = new(true);
        private Socket? _client;

        public Server()
        {
            _server = new PortedServer(
                new SMBShareCollection { new FileSystemShare("media", this) },
                new GSSProvider(new IndependentNTLMAuthenticationProvider(user => user == "me" ? "secret" : null)));
            var port = FreePort();
            _server.Start(port);
            _relay.Start();
            _ = Task.Run(() => RelayAsync(port));
        }

        public int Port => ((IPEndPoint)_relay.LocalEndpoint).Port;

        public SemaphoreSlim Asked { get; } = new(0);

        public void HoldBack() => _answers.Reset();

        public void Answer() => _answers.Set();

        // Says that nothing more comes, and still takes what the client sends, as a system does for a program that ended
        public void HangUp()
        {
            HoldBack();
            _client!.Shutdown(SocketShutdown.Send);
        }

        public void Dispose()
        {
            _relay.Stop();
            _client?.Dispose();
            _answers.Set();
            _server.Stop();
        }

        private static int FreePort()
        {
            var free = new TcpListener(IPAddress.Loopback, 0);
            free.Start();
            var port = ((IPEndPoint)free.LocalEndpoint).Port;
            free.Stop();
            return port;
        }

        private async Task RelayAsync(int port)
        {
            while (true)
            {
                var client = await _relay.AcceptSocketAsync();
                // The first only looks whether there's a server
                _client = client;
                var server = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                await server.ConnectAsync(new IPEndPoint(IPAddress.Loopback, port));
                Start(client, server, answers: false);
                Start(server, client, answers: true);
            }
        }

        private void Start(Socket from, Socket to, bool answers) => new Thread(() =>
        {
            var buffer = new byte[64 * 1024];
            try
            {
                int read;
                while ((read = from.Receive(buffer)) > 0)
                {
                    if (answers)
                    {
                        _answers.Wait();
                    }
                    to.Send(buffer, read, SocketFlags.None);
                }
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
            {
                // One of them is gone
            }
            to.Dispose();
        })
        { IsBackground = true }.Start();

        public NTStatus CreateFile(out object handle, out FileStatus fileStatus, string path, AccessMask desiredAccess, FileAttributes fileAttributes, ShareAccess shareAccess, CreateDisposition createDisposition, CreateOptions createOptions, SecurityContext securityContext)
        {
            handle = path;
            fileStatus = FileStatus.FILE_OPENED;
            return NTStatus.STATUS_SUCCESS;
        }

        public NTStatus ReadFile(out byte[] data, object handle, long offset, int maxCount)
        {
            Asked.Release();
            data = new byte[maxCount];
            return NTStatus.STATUS_SUCCESS;
        }

        public NTStatus GetFileInformation(out FileInformation result, object handle, FileInformationClass informationClass)
        {
            result = new FileNetworkOpenInformation { EndOfFile = 1_000_000, AllocationSize = 1_000_000, FileAttributes = FileAttributes.Normal };
            return NTStatus.STATUS_SUCCESS;
        }

        public NTStatus CloseFile(object handle) => NTStatus.STATUS_SUCCESS;

        public NTStatus WriteFile(out int numberOfBytesWritten, object handle, long offset, byte[] data) => throw new NotSupportedException();

        public NTStatus FlushFileBuffers(object handle) => throw new NotSupportedException();

        public NTStatus LockFile(object handle, long byteOffset, long length, bool exclusiveLock) => throw new NotSupportedException();

        public NTStatus UnlockFile(object handle, long byteOffset, long length) => throw new NotSupportedException();

        public NTStatus QueryDirectory(out List<QueryDirectoryFileInformation> result, object handle, string fileName, FileInformationClass informationClass) => throw new NotSupportedException();

        public NTStatus SetFileInformation(object handle, FileInformation information) => throw new NotSupportedException();

        public NTStatus GetFileSystemInformation(out FileSystemInformation result, FileSystemInformationClass informationClass) => throw new NotSupportedException();

        public NTStatus SetFileSystemInformation(FileSystemInformation information) => throw new NotSupportedException();

        public NTStatus GetSecurityInformation(out SecurityDescriptor result, object handle, SecurityInformation securityInformation) => throw new NotSupportedException();

        public NTStatus SetSecurityInformation(object handle, SecurityInformation securityInformation, SecurityDescriptor securityDescriptor) => throw new NotSupportedException();

        public NTStatus NotifyChange(out object ioRequest, object handle, NotifyChangeFilter completionFilter, bool watchTree, int outputBufferSize, OnNotifyChangeCompleted onNotifyChangeCompleted, object context) => throw new NotSupportedException();

        public NTStatus Cancel(object ioRequest) => throw new NotSupportedException();

        public NTStatus DeviceIOControl(object handle, uint ctlCode, byte[] input, out byte[] output, int maxOutputLength) => throw new NotSupportedException();

        // Its port can only be chosen from a class made from it
        private sealed class PortedServer(SMBShareCollection shares, GSSProvider security) : SMBServer(shares, security)
        {
            public void Start(int port) => Start(IPAddress.Loopback, SMBTransportType.DirectTCPTransport, port, enableSMB1: false, enableSMB2: true, enableSMB3: true, connectionInactivityTimeout: null);
        }
    }
}
