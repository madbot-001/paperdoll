using Paperdoll.Core.Editing;

namespace Paperdoll.Core.Tests;

/// <summary>The pictures of the wardrobe's tiles: only the files a tile draws are downloaded, on made-up fork "v".</summary>
public class WardrobeIconsTests
{
    private const string Textures = "Resources/Textures/";

    [Fact]
    public async Task Only_items_whose_picture_files_are_not_here_are_missing_and_asking_reads_nothing()
    {
        var (session, store) = await WardrobeFork.Opened();
        await using var _ = session;

        var missing = session.MissingWardrobeIcons(["ClothingHeadCapBlue", "ClothingHeadHatJob", "PlushieHat", "ClothingNeckScarf", "ClothingHeadCapBlue"]);

        // The hat came with the fork (a job wears it); a repeated id is named once.
        Assert.Equal(["ClothingHeadCapBlue", "PlushieHat", "ClothingNeckScarf"], missing);
        Assert.Empty(store.Fetches);
        Assert.Empty(session.MissingWardrobeIcons([]));
    }

    [Fact]
    public async Task The_icon_files_are_the_metadata_and_the_one_picture_the_tile_draws_in_one_request()
    {
        var ct = TestContext.Current.CancellationToken;
        var (session, store) = await WardrobeFork.Opened();
        await using var _ = session;

        var fetched = await session.FetchWardrobeIconsAsync(["ClothingHeadCapBlue", "PlushieHat"], ct);

        // The cap's icon state, and the plush's two layers; not the equipped or in-hand
        // pictures, an unused state, or any other item's files.
        var request = Assert.Single(store.Fetches);
        Assert.Equal(
            ["Clothing/Head/cap.rsi/icon.png", "Clothing/Head/cap.rsi/meta.json", "Objects/Fun/plush.rsi/base.png", "Objects/Fun/plush.rsi/meta.json", "Objects/Fun/plush.rsi/ribbon.png"],
            request.Select(p => p[Textures.Length..]).Order(StringComparer.Ordinal));
        Assert.Equal(5, fetched);
        Assert.Empty(session.MissingWardrobeIcons(["ClothingHeadCapBlue", "PlushieHat"]));
        Assert.Equal(["ClothingNeckScarf"], session.MissingWardrobeIcons(["ClothingHeadCapBlue", "ClothingNeckScarf"]));
        using var cap = session.WardrobeIcon("ClothingHeadCapBlue");
        using var plush = session.WardrobeIcon("PlushieHat");
        Assert.Equal((32, 32), (cap!.Width, cap.Height));
        Assert.NotNull(plush);
        Assert.Equal(2, session.WardrobeIconLayers("PlushieHat").Count);
        // Not here yet: nothing to draw.
        Assert.Null(session.WardrobeIcon("ClothingNeckScarf"));
        // Asked again, there is nothing to fetch.
        Assert.Equal(0, await session.FetchWardrobeIconsAsync(["ClothingHeadCapBlue"], ct));
        Assert.Single(store.Fetches);
    }

    [Fact]
    public async Task An_item_whose_sprite_has_no_state_uses_its_icon_or_else_its_first_equipped_picture()
    {
        var ct = TestContext.Current.CancellationToken;
        var (session, store) = await WardrobeFork.Opened();
        await using var _ = session;

        // The helmet's folder has no icon state: the equipped one, found from the listing before
        // anything is fetched and the same after.
        var layer = Assert.Single(session.WardrobeIconLayers("ClothingHeadHardHelmet"));
        Assert.Equal("equipped-HELMET", layer.Sprite.State);
        await session.FetchWardrobeIconsAsync(["ClothingHeadHardHelmet"], ct);

        Assert.Equal(["Clothing/Head/hardhelmet.rsi/equipped-HELMET.png", "Clothing/Head/hardhelmet.rsi/meta.json"],
            Assert.Single(store.Fetches).Select(p => p[Textures.Length..]).Order(StringComparer.Ordinal));
        Assert.Equal("equipped-HELMET", Assert.Single(session.WardrobeIconLayers("ClothingHeadHardHelmet")).Sprite.State);
        using var picture = session.WardrobeIcon("ClothingHeadHardHelmet");
        Assert.NotNull(picture);
    }

    [Fact]
    public async Task Wearing_an_item_afterwards_fetches_only_the_rest_of_its_pictures()
    {
        var ct = TestContext.Current.CancellationToken;
        var (session, store) = await WardrobeFork.Opened();
        await using var _ = session;
        await session.FetchWardrobeIconsAsync(["ClothingHeadCapBlue"], ct);

        Assert.Equal(["Clothing/Head/cap.rsi/equipped-HELMET.png", "Clothing/Head/cap.rsi/inhand-left.png"],
            session.MissingSprites("ClothingHeadCapBlue").Select(e => e.Path[Textures.Length..]).Order(StringComparer.Ordinal));
        await session.WearAsync("head", "ClothingHeadCapBlue", session.DressUpCleared, ct);

        Assert.Equal(2, store.Fetches.Count);
        Assert.True(session.Draws("ClothingHeadCapBlue", "head"));
        Assert.Equal(0, await session.FetchWardrobeIconsAsync(["ClothingHeadCapBlue"], ct));
    }

    [Fact]
    public async Task A_download_that_fails_or_is_cancelled_leaves_the_items_missing_to_ask_for_again()
    {
        var ct = TestContext.Current.CancellationToken;
        var (session, store) = await WardrobeFork.Opened();
        await using var _ = session;

        store.FetchFails = new HttpRequestException("No network.");
        await Assert.ThrowsAsync<HttpRequestException>(() => session.FetchWardrobeIconsAsync(["ClothingHeadCapBlue"], ct));
        Assert.Equal(["ClothingHeadCapBlue"], session.MissingWardrobeIcons(["ClothingHeadCapBlue"]));
        store.FetchFails = null;

        // A batch that gives up while it waits for the store's turn downloads nothing.
        var hold = store.FetchHold = new TaskCompletionSource();
        using var cancel = new CancellationTokenSource();
        var first = session.FetchWardrobeIconsAsync(["ClothingHeadCapBlue"], ct);
        var second = session.FetchWardrobeIconsAsync(["PlushieHat"], cancel.Token);
        await Task.Delay(50, ct);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
        hold.SetResult();
        Assert.Equal(2, await first);
        Assert.Equal(["PlushieHat"], session.MissingWardrobeIcons(["ClothingHeadCapBlue", "PlushieHat"]));
        Assert.Single(store.Fetches);

        // Items without a picture in the listing are not asked for, nor are they missing.
        Assert.Empty(session.MissingWardrobeIcons(["ClothingGone"]));
        Assert.Empty(session.WardrobeIconLayers("ClothingGone"));
        Assert.Null(session.WardrobeIcon("ClothingGone"));
    }

    [Fact]
    public async Task Icon_batches_take_the_stores_turn_with_wear_and_store_work_stops_them()
    {
        var ct = TestContext.Current.CancellationToken;
        var (session, store) = await WardrobeFork.Opened();
        await using var _ = session;
        var hold = store.FetchHold = new TaskCompletionSource();

        var icons = session.FetchWardrobeIconsAsync(["ClothingHeadCapBlue"], ct);
        var wear = session.WearAsync("neck", "ClothingNeckScarf", session.DressUpCleared, ct);
        hold.SetResult();
        await Task.WhenAll(icons, wear);

        Assert.False(store.Overlapped);
        Assert.Equal(2, store.Fetches.Count);

        // A fork update during a batch stops it; it brings nothing and does not throw.
        var (other, otherStore) = await WardrobeFork.Opened();
        await using var _o = other;
        var otherHold = otherStore.FetchHold = new TaskCompletionSource();
        var stopped = other.FetchWardrobeIconsAsync(["PlushieHat"], ct);
        var update = other.LoadForkAsync(WardrobeFork.V, update: true, ct: ct);
        await Task.Delay(50, ct);
        otherHold.SetResult();
        await update;

        Assert.Equal(0, await stopped);
        Assert.False(otherStore.Overlapped);
    }
}
