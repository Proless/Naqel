namespace Naqel.Application.Tests;

/// <summary>
/// Waits until something holds, and fails saying what never did. The server's tests use it too.
/// </summary>
internal static class Eventually
{
    public static Task Async(Func<bool> condition, string because) => Async(condition, () => because, TimeSpan.FromSeconds(10));

    public static Task Async(Func<bool> condition, Func<string> because, TimeSpan limit) =>
        UntilAsync(() => Task.FromResult(condition()), because, limit);

    public static Task Async(Func<Task<bool>> condition, string because) => UntilAsync(condition, () => because, TimeSpan.FromSeconds(10));

    private static async Task UntilAsync(Func<Task<bool>> condition, Func<string> because, TimeSpan limit)
    {
        var token = TestContext.Current.CancellationToken;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(limit);
        while (!await condition())
        {
            try
            {
                await Task.Delay(5, timeout.Token);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                Assert.Fail($"Timed out waiting until {because()}");
            }
        }
    }
}
