using Naqel.Plugins;

namespace Naqel.Manager;

/// <summary>
/// The prompts of plugins and engines, open until the user responds in a UI or through the API: the desktop app shows a
/// dialog as soon as <see cref="Opened"/> is raised, the server lists <see cref="Pending"/> until the user comes.
/// </summary>
/// <remarks>
/// A transfer with an open prompt awaits the response until the user gives it. Prompts live in memory: after a restart, a transfer
/// prompts again when it gets to that point again.
/// </remarks>
public sealed class Prompts
{
    private readonly Lock _lock = new();
    private readonly List<OpenPrompt> _open = [];
    private readonly TimeProvider _time;
    private readonly Action<string>? _transferChanged;

    internal Prompts(TimeProvider time, Action<string>? transferChanged)
    {
        _time = time;
        _transferChanged = transferChanged;
        General = new UserPrompt(this, transferId: null, service: null);
    }

    /// <summary>
    /// Raised outside any lock when a prompt opens.
    /// </summary>
    public event Action<PendingPrompt>? Opened;

    /// <summary>
    /// Raised outside any lock when a prompt closes: the user responded or declined, or nothing waits for it anymore.
    /// </summary>
    public event Action<PendingPrompt>? Closed;

    /// <summary>
    /// Prompts the user about nothing in particular, such as while signing in to an account.
    /// </summary>
    public IUserPrompt General { get; }

    /// <summary>
    /// The open prompts, in the order they opened.
    /// </summary>
    public IReadOnlyList<PendingPrompt> Pending
    {
        get
        {
            lock (_lock)
            {
                return [.. _open.Select(open => open.Pending)];
            }
        }
    }

    /// <summary>
    /// Prompts the user about the transfer <paramref name="transferId"/>, which awaits the response until the user gives it.
    /// </summary>
    public IUserPrompt For(string transferId)
    {
        ArgumentNullException.ThrowIfNull(transferId);
        return new UserPrompt(this, transferId, service: null);
    }

    /// <summary>
    /// Prompts the user while signing in to <paramref name="service"/>.
    /// </summary>
    public IUserPrompt About(string service)
    {
        ArgumentNullException.ThrowIfNull(service);
        return new UserPrompt(this, transferId: null, service);
    }

    /// <summary>
    /// Responds to an open prompt.
    /// </summary>
    /// <returns>Whether the prompt was still open</returns>
    public bool Respond(string id, PromptResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        return Close(id, open => open.Response.TrySetResult(response));
    }

    internal int CountFor(string transferId)
    {
        lock (_lock)
        {
            return _open.Count(open => open.Pending.Request.TransferId == transferId);
        }
    }

    /// <summary>
    /// Closes the prompts about a transfer, such as when it's removed.
    /// </summary>
    internal void CancelFor(string transferId)
    {
        foreach (var prompt in Pending.Where(pending => pending.Request.TransferId == transferId))
        {
            Close(prompt.Id, open => open.Response.TrySetCanceled());
        }
    }

    private async Task<PromptResponse> PromptAsync(PromptRequest request, string? service, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Key, nameof(request));
        if (!request.Responses.Any())
        {
            throw new ArgumentException($"The prompt {request.Key} has no button to respond with", nameof(request));
        }
        var open = new OpenPrompt(new PendingPrompt(Guid.NewGuid().ToString("N"), request, _time.GetUtcNow()) { Service = service });
        lock (_lock)
        {
            _open.Add(open);
        }
        Opened?.Invoke(open.Pending);
        if (request.TransferId != null)
        {
            _transferChanged?.Invoke(request.TransferId);
        }

        using (cancellationToken.Register(() => Close(open.Pending.Id, closed => closed.Response.TrySetCanceled(cancellationToken))))
        {
            return await open.Response.Task.ConfigureAwait(false);
        }
    }

    private bool Close(string id, Action<OpenPrompt> complete)
    {
        OpenPrompt? open;
        lock (_lock)
        {
            open = _open.Find(entry => entry.Pending.Id == id);
            if (open == null)
            {
                return false;
            }
            _open.Remove(open);
        }
        complete(open);
        Closed?.Invoke(open.Pending);
        if (open.Pending.Request.TransferId is { } transferId)
        {
            _transferChanged?.Invoke(transferId);
        }
        return true;
    }

    private sealed class OpenPrompt(PendingPrompt pending)
    {
        public PendingPrompt Pending { get; } = pending;

        public TaskCompletionSource<PromptResponse> Response { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    // Prompts on behalf of one transfer, or of none
    private sealed class UserPrompt(Prompts prompts, string? transferId, string? service) : IUserPrompt
    {
        public Task<PromptResponse> PromptAsync(PromptRequest request, CancellationToken cancellationToken) =>
            prompts.PromptAsync(transferId == null ? request : request with { TransferId = transferId }, service, cancellationToken);
    }
}
