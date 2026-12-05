using System.Reflection;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Paperdoll.App.Controls;
using Paperdoll.Core.Tests;
using static Paperdoll.App.Tests.TabTests;

namespace Paperdoll.App.Tests;

/// <summary>The Grid or List choice for markings and species, kept in the settings file of a folder of its own.</summary>
[Collection(nameof(OwnFolder))]
public class ViewChoiceSettingsTests
{
    private static void Click(MainWindow window, string name)
    {
        Find<Button>(window, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    private static AppSettings Saved(string data) =>
        JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(Path.Combine(data, "settings.json")))!;

    [Fact]
    public async Task Markings_and_species_open_as_pictures_until_the_list_is_chosen_and_stay_as_chosen()
    {
        var data = Path.Combine(TestData.Directory, "views-" + Guid.NewGuid().ToString("N"));
        var before = Environment.GetEnvironmentVariable("PAPERDOLL_DATA");
        Environment.SetEnvironmentVariable("PAPERDOLL_DATA", data);
        static void LoadSettings(MainWindow window) =>
            typeof(MainWindow).GetMethod("LoadSettings", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, []);
        try
        {
            await OnWindow(TestForks.A, (window, _) =>
            {
                LoadSettings(window);
                Assert.True(window.SpeciesAsGrid);
                Assert.True(Find<TileGrid>(window, "MarkingTiles").IsVisible);

                Click(window, "MarkingsListButton");
                Click(window, "SpeciesListButton");
                Assert.False(window.SpeciesAsGrid);
                return Task.CompletedTask;
            });
            Assert.True(Saved(data).MarkingsAsList);
            Assert.True(Saved(data).SpeciesAsList);

            await OnWindow(TestForks.A, (window, _) =>
            {
                LoadSettings(window);
                Assert.False(window.SpeciesAsGrid);
                Assert.True(Find<DataGrid>(window, "SpeciesGrid").IsVisible);
                Assert.False(Find<TileGrid>(window, "MarkingTiles").IsVisible);
                Assert.True(Find<DataGrid>(window, "MarkingGrid").IsVisible);
                Assert.Contains("on", Find<Button>(window, "MarkingsListButton").Classes);

                // Each is kept on its own.
                Click(window, "SpeciesGridButton");
                return Task.CompletedTask;
            });
            Assert.True(Saved(data).MarkingsAsList);
            Assert.False(Saved(data).SpeciesAsList);

            await OnWindow(TestForks.A, (window, _) =>
            {
                LoadSettings(window);
                Assert.True(window.SpeciesAsGrid);
                Assert.False(Find<TileGrid>(window, "MarkingTiles").IsVisible);
                return Task.CompletedTask;
            });

            // Settings written before these existed open as pictures.
            File.WriteAllText(Path.Combine(data, "settings.json"), """{"Autosave":true}""");
            await OnWindow(TestForks.A, (window, _) =>
            {
                LoadSettings(window);
                Assert.True(window.SpeciesAsGrid);
                Assert.True(Find<TileGrid>(window, "MarkingTiles").IsVisible);
                return Task.CompletedTask;
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable("PAPERDOLL_DATA", before);
        }
    }
}
