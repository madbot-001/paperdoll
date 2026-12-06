using System.Reflection;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Paperdoll.App.Controls;
using Paperdoll.Core.Editing;
using Paperdoll.Core.Forks;
using Paperdoll.Core.Rendering;
using Paperdoll.Core.Tests;
using SkiaSharp;

namespace Paperdoll.App.Tests;

/// <summary>
/// Making a picture from the main window, also while a species is only previewed in the species
/// picker, on made-up fork "s" whose humans are red and whose lizards are green, each from a
/// sprite folder of its own.
/// </summary>
public class SharePickerTests
{
    private const string Prototypes = """
        - type: species
          id: Human
          name: species-name-human
          roundStart: true
          dollPrototype: RedDoll
        - type: species
          id: Lizard
          name: species-name-lizard
          roundStart: true
          dollPrototype: GreenDoll
        - type: entity
          id: RedDoll
          components:
          - type: Sprite
            layers:
            - map: [ "enum.HumanoidVisualLayers.Chest" ]
          - type: InitialBody
            organs:
              Torso: RedTorso
        - type: entity
          id: GreenDoll
          components:
          - type: Sprite
            layers:
            - map: [ "enum.HumanoidVisualLayers.Chest" ]
          - type: InitialBody
            organs:
              Torso: GreenTorso
        - type: entity
          id: RedTorso
          components:
          - type: Organ
            category: Torso
          - type: VisualOrgan
            layer: enum.HumanoidVisualLayers.Chest
            data:
              sprite: Mobs/human.rsi
              state: body
        - type: entity
          id: GreenTorso
          components:
          - type: Organ
            category: Torso
          - type: VisualOrgan
            layer: enum.HumanoidVisualLayers.Chest
            data:
              sprite: Mobs/lizard.rsi
              state: body
        """;

    private static readonly ForkInfo S = new("s", "Fork S", "o/s", "main", AppearanceModel.New, false, ["s"]);

    private static async Task OnS(Func<MainWindow, EditorSession, Task> test)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var editor = new EditorSession(new MemoryForkStore()
            .Add("s", "Resources/Prototypes/body.yml", Prototypes)
            .Add("s", "Resources/Locale/en-US/species.ftl", "species-name-human = Human\nspecies-name-lizard = Lizard\n")
            .Add("s", TestRooms.Textures + "Mobs/human.rsi/meta.json", TestRooms.Meta("Human made up", ("body", 1)))
            .Add("s", TestRooms.Textures + "Mobs/human.rsi/body.png", TestRooms.Solid(32, 32, TestRooms.Red))
            .Add("s", TestRooms.Textures + "Mobs/lizard.rsi/meta.json", TestRooms.Meta("Lizard made up", ("body", 1)))
            .Add("s", TestRooms.Textures + "Mobs/lizard.rsi/body.png", TestRooms.Solid(32, 32, TestRooms.Green)));
        await editor.LoadForkAsync(S, update: false, ct: ct);
        editor.NewCharacter("Human");
        await HeadlessApp.Session.Dispatch(async () =>
        {
            var window = new MainWindow(editor) { Width = 1100, Height = 720 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            try
            {
                await test(window, editor);
            }
            finally
            {
                window.Close();
            }
            return true;
        }, ct);
    }

    // Opens the species picker and previews the character as a Lizard.
    private static void TryLizard(MainWindow window)
    {
        window.ShowSpeciesPicker();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var tile = (Button)window.FindControl<TileGrid>("SpeciesTiles")!.TileFor("Lizard")!;
        tile.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    // The colour in the middle of a picture of the character.
    private static SKColor Middle(SKBitmap picture) => picture.GetPixel(picture.Width / 2, picture.Height / 2);

    [Fact]
    public Task A_picture_made_while_previewing_a_species_is_of_the_character_itself() => OnS((window, editor) =>
    {
        TryLizard(window);
        Assert.Equal("Lizard", editor.TrialSpecies);
        using (var tried = editor.Render(Direction.South))
            Assert.Equal(TestRooms.Green, Middle(tried));

        var share = DemoRoomTests.OpenShare(window);
        try
        {
            // The picker is left, and the picture, its words and its credits are the Human's.
            Assert.False(window.PickingSpecies);
            Assert.Null(editor.TrialSpecies);
            var request = (ShareRequest)typeof(ShareWindow).GetField("_request", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(share)!;
            Assert.All(request.Sides, side => Assert.Equal(TestRooms.Red, Middle(side)));
            Assert.Equal("Human", request.Text.Subtitle);
            Assert.Contains("Mobs/human.rsi", request.FullCredits);
            Assert.DoesNotContain("lizard", request.FullCredits, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            share.Close();
        }
        return Task.CompletedTask;
    });

    [Fact]
    public Task Copying_the_picture_or_its_credits_says_so_on_the_button_for_a_moment() => OnS(async (window, _) =>
    {
        var share = DemoRoomTests.OpenShare(window);
        try
        {
            foreach (var (name, own) in new[] { ("CopyButton", "Copy picture"), ("CopyCreditsButton", "Copy full credits") })
            {
                var button = share.FindControl<Button>(name)!;
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Task.Delay(50);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal("Copied", button.Content);
                Assert.StartsWith("Copied", share.FindControl<TextBlock>("StatusText")!.Text);
                share.Close();
                Assert.Equal(own, button.Content);
                share = DemoRoomTests.OpenShare(window);
            }
        }
        finally
        {
            share.Close();
        }
    });

    [Fact]
    public Task A_group_picture_opened_while_previewing_a_species_leaves_the_picker() => OnS((window, editor) =>
    {
        TryLizard(window);
        Assert.Equal("Lizard", editor.TrialSpecies);

        typeof(MainWindow).GetMethod("OnGroupPicture", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(window, [null, new RoutedEventArgs()]);
        Dispatcher.UIThread.RunJobs();
        var group = window.OwnedWindows.OfType<GroupPictureWindow>().Single();
        try
        {
            Assert.False(window.PickingSpecies);
            Assert.Null(editor.TrialSpecies);
            Assert.Equal("Human", Assert.Single(group.Cast).Look.Species);
        }
        finally
        {
            group.Close();
        }
        return Task.CompletedTask;
    });
}
