using System.Net;
using System.Net.Http.Headers;
using Naqel.Contracts;

namespace Naqel.Client;

/// <summary>
/// What's read of a location on the server, from wherever it's asked for: a request from there on, as long as it's still the
/// same content.
/// </summary>
internal sealed class ServerContent : Stream
{
    private readonly ServerApi _api;
    private readonly string _path;
    private readonly long? _length;
    private readonly EntityTagHeaderValue? _version;
    private HttpResponseMessage? _response;
    private Stream? _content;
    // Where the content read now is, and where it's to be read next
    private long _at;
    private long _position;

    private ServerContent(ServerApi api, string path, HttpResponseMessage response, Stream content)
    {
        (_api, _path, _response, _content) = (api, path, response, content);
        _length = response.Content.Headers.ContentLength;
        _version = response.Headers.ETag;
    }

    public static async Task<LocationContent> OpenAsync(ServerApi api, string path, CancellationToken cancellationToken)
    {
        var response = await api.OpenAsync(path, from: null, version: null, cancellationToken).ConfigureAwait(false);
        try
        {
            var headers = response.Content.Headers;
            var name = headers.ContentDisposition is { } disposition ? disposition.FileNameStar ?? disposition.FileName?.Trim('"') : null;
            var content = new ServerContent(api, path, response, await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false));
            return new LocationContent(name ?? "", headers.ContentType?.MediaType ?? "application/octet-stream", content)
            {
                Length = headers.ContentLength,
                Version = response.Headers.ETag?.Tag.Trim('"'),
                Modified = headers.LastModified
            };
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    public override bool CanRead => true;

    public override bool CanSeek => _length != null && _version != null;

    public override bool CanWrite => false;

    public override long Length => CanSeek ? _length!.Value : throw new NotSupportedException();

    public override long Position
    {
        get => _position;
        set => Seek(value, SeekOrigin.Begin);
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        if (!CanSeek)
        {
            throw new NotSupportedException();
        }
        var position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => _position + offset,
            _ => Length + offset
        };
        ArgumentOutOfRangeException.ThrowIfNegative(position, nameof(offset));
        return _position = position;
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (buffer.Length == 0 || CanSeek && _position >= _length)
        {
            return 0;
        }
        try
        {
            if (_content == null || _at != _position)
            {
                await OpenAsync(cancellationToken).ConfigureAwait(false);
            }
            var read = await _content!.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0 && _length > _position)
            {
                throw new IOException($"The server's response ended after {_position} bytes of {_length}");
            }
            _at = _position += read;
            return read;
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException)
        {
            // Read again, it goes on from here, where it can
            CloseResponse();
            throw new NaqelException(NaqelErrorCode.Failed, $"The connection to the Naqel Server was interrupted: {ex.Message}", ex);
        }
    }

    private async Task OpenAsync(CancellationToken cancellationToken)
    {
        CloseResponse();
        if (!CanSeek)
        {
            throw new IOException("This content can't be read from anywhere but its start");
        }
        _response = await _api.OpenAsync(_path, _position, _version, cancellationToken).ConfigureAwait(false);
        if (_response.StatusCode != HttpStatusCode.PartialContent)
        {
            CloseResponse();
            throw new NaqelException(NaqelErrorCode.InvalidState, "The content on the server changed while it was read");
        }
        _content = await _response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        _at = _position;
    }

    private void CloseResponse()
    {
        _response?.Dispose();
        (_response, _content) = (null, null);
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

    public override void Flush()
    {
    }

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            CloseResponse();
        }
        base.Dispose(disposing);
    }
}
