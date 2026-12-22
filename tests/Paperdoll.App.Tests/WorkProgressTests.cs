using Avalonia.Threading;

namespace Paperdoll.App.Tests;

public class WorkProgressTests
{
    // The steps reach the window through its queue. Work that ends before the window waits for it
    // is known to have ended while they are still queued, and they must not replace the outcome.
    [Fact]
    public Task A_step_still_queued_when_the_work_ends_does_not_replace_its_outcome() => HeadlessApp.Session.Dispatch(async () =>
    {
        var status = "";
        try
        {
            await WorkProgress.Run<int>(text => status = text, progress =>
            {
                progress.Report("Asking the server");
                return Task.FromException<int>(new InvalidOperationException("refused"));
            });
        }
        catch (InvalidOperationException e)
        {
            status = e.Message;
        }
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("refused", status);
        return true;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Steps_are_shown_while_the_work_goes_on_and_its_answer_is_given_back() => HeadlessApp.Session.Dispatch(async () =>
    {
        var seen = new List<string>();
        var go = new TaskCompletionSource();
        var work = WorkProgress.Run(seen.Add, async progress =>
        {
            progress.Report("Fetching");
            await go.Task;
            return 7;
        });
        DemoRoomTests.WaitFor(() => seen.Count == 1);
        go.SetResult();

        var answer = await work;
        Assert.Equal(7, answer);
        Assert.Equal(["Fetching"], seen);
        return true;
    }, TestContext.Current.CancellationToken);
}
