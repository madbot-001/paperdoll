using Paperdoll.Core.Editing;
using Paperdoll.Core.Outfits;

namespace Paperdoll.Core.Tests;

/// <summary>Pockets, the fork's outfits and saved sets in the wardrobe, on made-up forks "v" and "w".</summary>
public class WardrobeOutfitsTests
{
    [Fact]
    public async Task Pockets_are_not_offered_while_nothing_in_them_draws_on_the_body()
    {
        var (session, _) = await WardrobeFork.Opened("Clerk");
        await using var _ = session;

        // The body has a layer for pocket1, but the pen has no picture to draw there.
        Assert.False(session.Draws("ClothingPocketPen", "pocket1"));
        Assert.Equal(["head", "jumpsuit", "neck", "back"], session.WardrobeSlots());
        Assert.NotEmpty(session.Content!.Wardrobe.Items("pocket1"));

        // A job whose pocket item has one gets the slot.
        session.PreviewJob = "Usher";
        Assert.True(session.Draws("ClothingPocketBadge", "pocket1"));
        Assert.Equal(["head", "jumpsuit", "neck", "back", "pocket1"], session.WardrobeSlots());
    }

    [Fact]
    public async Task Presets_are_starting_gear_with_two_drawn_slots_in_jobs_and_other_outfits()
    {
        var (session, _) = await WardrobeFork.Opened();
        await using var _ = session;

        var presets = session.OutfitPresets();

        // Named by the job: the fork's name for it, else the job's id.
        Assert.Equal(["Clerk of works", "Warder"], presets.Jobs.Select(p => p.Name));
        Assert.Equal(["ClerkGear", "WarderGear"], presets.Jobs.Select(p => p.Id));
        Assert.All(presets.Jobs, p => Assert.True(p.IsJob));
        // Not jobs': named from the id. One with an item the fork lacks keeps its other slots.
        Assert.Equal(["Ghost gear", "Syndicate operative gear full"], presets.Other.Select(p => p.Name));
        Assert.All(presets.Other, p => Assert.False(p.IsJob));
        Assert.Equal(new Dictionary<string, string> { ["head"] = "ClothingHeadHatJob", ["jumpsuit"] = "ClothingUniformClerk" }, presets.Other[0].Slots);
        // The pocket does not count: the pen is no drawn slot, so these have one slot or two with it.
        Assert.Equal(new Dictionary<string, string> { ["jumpsuit"] = "ClothingUniformClerk", ["head"] = "ClothingHeadHatJob" }, presets.Jobs[0].Slots);
        // Neither the one-item gear nor the gear with a pocket item and one more.
        Assert.Null(presets.Find("LoneHatGear"));
        Assert.Null(presets.Find("PocketedGear"));
        Assert.Null(presets.Find("UsherGear"));
        Assert.Same(presets, session.OutfitPresets());
        Assert.Equal(4, presets.Count);
    }

    [Fact]
    public async Task A_preset_puts_every_piece_on_at_once_and_clears_the_slots_it_does_not_have()
    {
        var (session, store) = await WardrobeFork.Opened("Warder");
        await using var _ = session;
        var before = session.Export();
        var preset = session.OutfitPresets().Find("GhostGear")!;
        // The fork loads the pictures of all its starting gear, so nothing is left to download.
        Assert.Empty(store.Fetches);
        Assert.Equal("ClothingBackpackTall", session.JobOutfit()["back"]);

        var result = await session.WearPresetAsync(preset, session.DressUpCleared, TestContext.Current.CancellationToken);

        Assert.Equal(new OutfitResult(WearResult.Worn, 0), result);
        Assert.Empty(store.Fetches);
        session.DressUpShown = true;
        Assert.Equal(new Dictionary<string, string> { ["jumpsuit"] = "ClothingUniformClerk", ["head"] = "ClothingHeadHatJob" }, session.Outfit()!.Where(o => o.Key != "pocket1").ToDictionary());
        Assert.Equal(["back", "head", "jumpsuit", "neck"], session.DressUp.Keys.Order());
        Assert.Null(session.DressUp["back"]);
        Assert.Equal(before, session.Export());
    }

    [Fact]
    public async Task An_outfit_downloads_what_its_items_lack_in_one_request_and_puts_all_on_together()
    {
        var (session, store) = await WardrobeFork.Opened("Warder");
        await using var _ = session;
        var hold = store.FetchHold = new TaskCompletionSource();
        var set = new SavedWardrobeSet("Mixed", null, new Dictionary<string, string?> { ["head"] = "ClothingHeadCapBlue", ["neck"] = "ClothingNeckScarf", ["jumpsuit"] = "ClothingUniformClerk" });

        var wearing = session.WearSavedSetAsync(set, session.DressUpCleared, TestContext.Current.CancellationToken);
        await Task.Delay(50, TestContext.Current.CancellationToken);

        // Nothing goes on until what is missing has come.
        Assert.False(wearing.IsCompleted);
        Assert.False(session.HasDressUp);
        hold.SetResult();
        Assert.Equal(new OutfitResult(WearResult.Worn, 0), await wearing);

        var fetched = Assert.Single(store.Fetches);
        Assert.Equal(
            ["Clothing/Head/cap.rsi/equipped-HELMET.png", "Clothing/Head/cap.rsi/icon.png", "Clothing/Head/cap.rsi/inhand-left.png", "Clothing/Head/cap.rsi/meta.json",
             "Clothing/Neck/scarf.rsi/equipped-HELMET.png", "Clothing/Neck/scarf.rsi/equipped-NECK.png", "Clothing/Neck/scarf.rsi/icon.png", "Clothing/Neck/scarf.rsi/meta.json"],
            fetched.Select(p => p["Resources/Textures/".Length..]).Order(StringComparer.Ordinal));
        Assert.Equal("ClothingHeadCapBlue", session.DressUp["head"]);
        Assert.Equal("ClothingNeckScarf", session.DressUp["neck"]);
        Assert.Null(session.DressUp["back"]);
        Assert.True(session.Draws("ClothingNeckScarf", "neck"));
        // Again, with everything here: no request.
        await session.WearSavedSetAsync(set, session.DressUpCleared, TestContext.Current.CancellationToken);
        Assert.Single(store.Fetches);
    }

    [Fact]
    public async Task An_outfit_that_cannot_download_changes_nothing_and_a_cleared_or_overtaken_one_is_dropped()
    {
        var ct = TestContext.Current.CancellationToken;
        var (session, store) = await WardrobeFork.Opened("Warder");
        await using var _ = session;
        var set = new SavedWardrobeSet("Mixed", null, new Dictionary<string, string?> { ["head"] = "ClothingHeadCapBlue", ["neck"] = "ClothingNeckScarf" });

        store.FetchFails = new HttpRequestException("No network.");
        await Assert.ThrowsAsync<HttpRequestException>(() => session.WearSavedSetAsync(set, session.DressUpCleared, ct));
        Assert.False(session.HasDressUp);
        store.FetchFails = null;

        // Cleared while the pictures come.
        var hold = store.FetchHold = new TaskCompletionSource();
        var cleared = session.WearSavedSetAsync(set, session.DressUpCleared, ct);
        session.ResetDressUp();
        hold.SetResult();
        Assert.Equal(WearResult.Dropped, (await cleared).Result);
        Assert.False(session.HasDressUp);
        Assert.Equal(WearResult.Dropped, (await session.WearSavedSetAsync(set, 0, ct)).Result);

        // A later pick in one slot wins over the outfit's item for it.
        store.FetchHold = hold = new TaskCompletionSource();
        var overtaken = session.WearSavedSetAsync(set, session.DressUpCleared, ct);
        session.WearFromJob("head");
        hold.SetResult();
        Assert.Equal(WearResult.Worn, (await overtaken).Result);
        Assert.False(session.DressUp.ContainsKey("head"));
        Assert.Equal("ClothingNeckScarf", session.DressUp["neck"]);

    }

    [Fact]
    public async Task A_cancelled_outfit_throws_and_puts_nothing_on()
    {
        var (session, store) = await WardrobeFork.Opened("Warder");
        await using var _ = session;
        var set = new SavedWardrobeSet("Mixed", null, new Dictionary<string, string?> { ["head"] = "ClothingHeadCapBlue", ["neck"] = "ClothingNeckScarf" });
        var hold = store.FetchHold = new TaskCompletionSource();
        using var cancel = new CancellationTokenSource();

        var cancelled = session.WearSavedSetAsync(set, session.DressUpCleared, cancel.Token);
        await cancel.CancelAsync();
        hold.SetResult();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);
        Assert.False(session.HasDressUp);
    }

    [Fact]
    public async Task Taking_everything_off_clears_every_slot_offered_and_changes_no_file()
    {
        var (session, _) = await WardrobeFork.Opened("Warder");
        await using var _ = session;
        var before = session.Export();
        session.DressUpShown = true;

        session.TakeAllOff();

        Assert.Empty(session.Outfit()!);
        Assert.Equal(session.WardrobeSlots(), session.DressUp.Keys);
        Assert.NotEmpty(session.JobOutfit());
        Assert.Empty(session.WornOutfit());
        Assert.Equal(before, session.Export());
    }

    [Fact]
    public async Task What_is_worn_is_the_job_outfit_with_dress_up_over_it_whether_or_not_it_shows()
    {
        var ct = TestContext.Current.CancellationToken;
        var (session, _) = await WardrobeFork.Opened("Warder");
        await using var _ = session;
        session.WearNothing("head");
        await session.WearAsync("neck", "ClothingNeckScarf", session.DressUpCleared, ct);
        Assert.False(session.DressUpShown);

        var worn = session.WornOutfit();

        Assert.Equal(new Dictionary<string, string> { ["jumpsuit"] = "ClothingUniformClerk", ["neck"] = "ClothingNeckScarf", ["back"] = "ClothingBackpackTall" }, worn);
        var set = session.CaptureWardrobeSet("Mine");
        Assert.Equal(("Mine", "v"), (set.Name, set.ForkId));
        Assert.Equal(worn.ToDictionary(w => w.Key, w => (string?)w.Value), set.Slots);
        // The job's pocket item, which draws nothing, is not kept.
        session.PreviewJob = "Clerk";
        Assert.DoesNotContain("pocket1", session.WornOutfit().Keys);
    }

    [Fact]
    public async Task A_saved_set_puts_the_same_outfit_back_whatever_job_is_shown_and_leaves_the_character_alone()
    {
        var ct = TestContext.Current.CancellationToken;
        var (session, _) = await WardrobeFork.Opened("Warder");
        await using var _ = session;
        session.WearNothing("head");
        await session.WearAsync("neck", "ClothingNeckScarf", session.DressUpCleared, ct);
        var set = session.CaptureWardrobeSet("Mine");
        var before = session.Export();

        session.ResetDressUp();
        session.PreviewJob = "Clerk";
        var result = await session.WearSavedSetAsync(set, session.DressUpCleared, ct);

        Assert.Equal(new OutfitResult(WearResult.Worn, 0), result);
        session.DressUpShown = true;
        // The job's pocket item draws nothing and is not part of a set.
        Assert.Equal(set.Slots.ToDictionary(s => s.Key, s => s.Value!), session.Outfit()!.Where(o => o.Key != "pocket1").ToDictionary());
        Assert.Equal(before, session.Export());
    }

    [Fact]
    public async Task A_saved_set_with_items_the_fork_lacks_wears_the_rest_leaves_their_slots_on_the_job_and_counts_them()
    {
        var ct = TestContext.Current.CancellationToken;
        var (session, _) = await WardrobeFork.Opened("Warder");
        await using var _ = session;
        var set = new SavedWardrobeSet("Old", "elsewhere", new Dictionary<string, string?>
        {
            ["jumpsuit"] = "ClothingUniformClerk",
            ["head"] = "ClothingHatThatIsGone",
            ["neck"] = null,
            // Slots the body does not draw are left out and not counted.
            ["eyes"] = "ClothingGlassesThatAreGone",
            ["pocket1"] = "ClothingPocketPen",
        });

        var result = await session.WearSavedSetAsync(set, session.DressUpCleared, ct);

        Assert.Equal(new OutfitResult(WearResult.Worn, 1), result);
        session.DressUpShown = true;
        // The slot of the missing hat keeps the job's hat; the neck the set left bare stays bare.
        Assert.Equal(new Dictionary<string, string> { ["jumpsuit"] = "ClothingUniformClerk", ["head"] = "ClothingHeadHatJob" }, session.Outfit());
        Assert.False(session.DressUp.ContainsKey("head"));
        Assert.Null(session.DressUp["neck"]);
    }

    [Fact]
    public async Task A_set_saved_in_one_fork_puts_on_what_another_fork_has()
    {
        var ct = TestContext.Current.CancellationToken;
        var (source, _) = await WardrobeFork.Opened("Warder");
        await using var _s = source;
        var set = source.CaptureWardrobeSet("Warder look");
        Assert.Equal("ClothingHeadHatJob", set.Slots["head"]);

        await using var other = new EditorSession(TestForks.Store()) { DressUpShown = true };
        await other.LoadForkAsync(TestForks.W, update: false, ct: ct);
        other.NewCharacter("Human");
        var result = await other.WearSavedSetAsync(set, other.DressUpCleared, ct);

        // W has the uniform and the backpack, but not the hat: the head keeps W's job's cap.
        Assert.Equal(new OutfitResult(WearResult.Worn, 1), result);
        Assert.Equal(new Dictionary<string, string> { ["jumpsuit"] = "ClothingUniformClerk", ["head"] = "ClothingHeadCap", ["back"] = "ClothingBackpackTall" }, other.Outfit());
        // Its own gear is a job outfit there, in a fork with no job names.
        Assert.Equal(["Clerk"], other.OutfitPresets().Jobs.Select(p => p.Name));
    }
}
