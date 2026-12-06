using Paperdoll.Core.Editing;
using Paperdoll.Core.Forks;
using Paperdoll.Core.Outfits;

namespace Paperdoll.Core.Tests;

/// <summary>The wardrobe's items, outfits and pictures on a real download of Delta-V and upstream (PAPERDOLL_STORE).</summary>
public class WardrobeRealForkTests
{
    [Theory]
    [InlineData("deltav")]
    [InlineData("upstream")]
    public async Task The_wardrobe_of_a_real_fork_is_sorted_into_categories_outfits_and_pictures(string fork)
    {
        var store = Environment.GetEnvironmentVariable("PAPERDOLL_STORE");
        Assert.SkipWhen(store == null, "Set PAPERDOLL_STORE to a store with Delta-V and upstream.");
        var ct = TestContext.Current.CancellationToken;
        await using var session = await EditorSession.OpenAsync(store, ct);
        await session.LoadForkAsync(KnownForks.Find(fork)!, update: false, ct: ct);
        session.NewCharacter("Human");
        var wardrobe = session.Content!.Wardrobe;

        // The body has pocket layers, but nothing worn there draws: they are not offered.
        Assert.DoesNotContain("pocket1", session.WardrobeSlots());
        Assert.DoesNotContain("pocket2", session.WardrobeSlots());
        Assert.NotEmpty(wardrobe.Items("pocket1"));

        // Real clothing first, with several categories in the big slots, and props kept apart.
        foreach (var slot in new[] { "head", "outerClothing", "jumpsuit", "neck", "shoes" })
            Assert.True(wardrobe.Categories(slot).Count > 3, $"{slot} has {wardrobe.Categories(slot).Count} categories");
        Assert.All(wardrobe.Visible("head"), item => Assert.False(item.IsNovelty || item.Hidden));
        Assert.True(wardrobe.Entries("belt").Count(i => i.IsNovelty) > wardrobe.Visible("belt").Count());
        Assert.Contains(wardrobe.Entries("head"), i => i.Hidden);
        Assert.Contains(wardrobe.Entries("head"), i => i.Description != null);

        // Outfits from every starting gear that shows as one.
        var presets = session.OutfitPresets();
        Assert.True(presets.Jobs.Count >= 30, $"{presets.Jobs.Count} job outfits");
        Assert.True(presets.Other.Count >= 100, $"{presets.Other.Count} other outfits");
        Assert.Contains(presets.Jobs, p => p.Name == "Captain");
        Assert.All(presets.Jobs.Concat(presets.Other), p => Assert.True(p.Slots.Count >= 2));
        Assert.DoesNotContain(presets.Jobs.Concat(presets.Other), p => p.Slots.ContainsKey("pocket1"));
        var captain = presets.Jobs.First(p => p.Name == "Captain");
        var result = await session.WearPresetAsync(captain, session.DressUpCleared, ct);
        Assert.Equal(new OutfitResult(WearResult.Worn, 0), result);
        session.DressUpShown = true;
        Assert.All(captain.Slots, s => Assert.Equal(s.Value, session.Outfit()![s.Key]));

        // A screenful of tiles in one batch, each then drawn.
        var shown = wardrobe.Visible("head").Select(i => i.Id).Take(40).ToList();
        await session.FetchWardrobeIconsAsync(shown, ct);
        Assert.Empty(session.MissingWardrobeIcons(shown));
        Assert.All(shown, id =>
        {
            using var picture = session.WardrobeIcon(id);
            Assert.NotNull(picture);
        });
    }
}
