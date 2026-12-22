using System.Reflection;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Paperdoll.Core.Editing;
using Paperdoll.Core.Tests;

namespace Paperdoll.App.Tests;

/// <summary>
/// What happens to the character while File > Open's picker is up. Some desktops run the picker as a
/// program of its own, which leaves Paperdoll's window working behind it.
/// </summary>
public class OpenWhileBusyTests
{
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;

    private static object? Call(MainWindow window, string method, params object?[] with) =>
        typeof(MainWindow).GetMethod(method, Hidden)!.Invoke(window, with);

    private static void PressOpen(MainWindow window) => Call(window, "OnOpen", window, new RoutedEventArgs());

    private static string Status(MainWindow window) => window.FindControl<TextBlock>("StatusText")!.Text ?? "";

    // A window with Alice open, and Bob in a file.
    private static async Task OnAliceAndBob(Func<MainWindow, EditorSession, MemoryForkStore, string, Task> test)
    {
        var ct = TestContext.Current.CancellationToken;
        var folder = Directory.CreateTempSubdirectory("paperdoll-test-").FullName;
        try
        {
            var bob = Path.Combine(folder, "bob.yml");
            var store = TestForks.Store();
            await using var editor = new EditorSession(store);
            await editor.LoadForkAsync(TestForks.B, update: false, ct: ct);
            await editor.LoadForkAsync(TestForks.A, update: false, ct: ct);
            editor.NewCharacter("Human");
            editor.Edit(f => f.Name = "Bob");
            await File.WriteAllTextAsync(bob, editor.Export(), ct);
            editor.Edit(f => f.Name = "Alice");
            await HeadlessApp.Session.Dispatch(async () =>
            {
                var window = new MainWindow(editor) { Width = 1100, Height = 720 };
                window.Show();
                Dispatcher.UIThread.RunJobs();
                try
                {
                    await test(window, editor, store, bob);
                }
                finally
                {
                    window.Close();
                }
                return true;
            }, ct);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public Task A_file_picked_while_a_fork_loads_is_not_opened_nor_saved_over() => OnAliceAndBob(async (window, editor, store, bob) =>
    {
        var before = await File.ReadAllTextAsync(bob);
        var hold = store.CommitHold = new TaskCompletionSource();
        Task<bool>? load = null;
        window.PickCharacter = async w =>
        {
            // The fork is switched while the picker is up.
            load = (Task<bool>)Call(window, "LoadForkAsync", TestForks.B, false)!;
            return await w.StorageProvider.TryGetFileFromPathAsync(new Uri(bob));
        };

        PressOpen(window);
        DemoRoomTests.WaitFor(() => Status(window).Contains("bob.yml", StringComparison.Ordinal));
        Assert.Equal("Alice", editor.File!.Name);
        store.CommitHold = null;
        hold.SetResult();
        Assert.True(await load!);

        Assert.Equal("Alice", editor.File!.Name);
        Assert.DoesNotContain("bob.yml", window.Title);
        Assert.Equal(before, await File.ReadAllTextAsync(bob));
    });

    [Fact]
    public Task An_edit_made_while_the_picker_is_up_is_asked_about_before_it_goes() => OnAliceAndBob(async (window, editor, _, bob) =>
    {
        window.PickCharacter = async w =>
        {
            Call(window, "Apply", (Func<EditorSession, IReadOnlyList<Core.Profiles.RuleFix>>)(s => s.Edit(f => f.Name = "Alice Edited")), false);
            return await w.StorageProvider.TryGetFileFromPathAsync(new Uri(bob));
        };

        PressOpen(window);
        DemoRoomTests.WaitFor(() => window.OwnedWindows.OfType<UnsavedWindow>().Any() || Status(window).StartsWith("Opened", StringComparison.Ordinal));

        var ask = Assert.Single(window.OwnedWindows.OfType<UnsavedWindow>());
        ask.Close(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Alice Edited", editor.File!.Name);
    });

    [Fact]
    public Task A_file_picked_with_nothing_going_on_opens() => OnAliceAndBob(async (window, editor, _, bob) =>
    {
        window.PickCharacter = async w => await w.StorageProvider.TryGetFileFromPathAsync(new Uri(bob));

        PressOpen(window);
        DemoRoomTests.WaitFor(() => Status(window).StartsWith("Opened", StringComparison.Ordinal));

        Assert.Equal("Bob", editor.File!.Name);
        Assert.Contains("bob.yml", window.Title);
        await Task.CompletedTask;
    });
}
