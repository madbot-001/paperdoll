namespace Paperdoll.App;

/// <summary>Work that says how it is getting on, in a window's status text.</summary>
public static class WorkProgress
{
    /// <summary>
    /// Runs the work and shows each step it reports until it ends. Steps reach the window through
    /// its queue, so some can still be waiting when quick work ends; those are dropped, as they
    /// would replace what the window then says of the outcome.
    /// </summary>
    public static async Task<T> Run<T>(Action<string> show, Func<IProgress<string>, Task<T>> work)
    {
        var ended = false;
        var progress = new Progress<string>(text =>
        {
            if (!ended)
                show(text);
        });
        try
        {
            return await work(progress);
        }
        finally
        {
            ended = true;
        }
    }
}
