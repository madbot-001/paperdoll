using Paperdoll.Core.Locale;
using Paperdoll.Core.Outfits;

namespace Paperdoll.Core.Tests;

/// <summary>The wardrobe's items with their category, suffix, description and flags, on made-up fork "v".</summary>
public class WardrobeItemsTests
{
    private static async Task<Wardrobe> Built()
    {
        var (session, _) = await WardrobeFork.Opened();
        await using var _ = session;
        return session.Content!.Wardrobe;
    }

    [Fact]
    public async Task The_plain_lists_stay_as_they_were_beside_the_richer_ones()
    {
        var wardrobe = await Built();

        Assert.Equal(wardrobe.Items("head"), wardrobe.Entries("head").Select(i => i.Id));
        Assert.Equal(wardrobe.Entities().Order(StringComparer.Ordinal), wardrobe.ItemsBySlot.Values.SelectMany(i => i).Select(i => i.Id).Distinct().Order(StringComparer.Ordinal));
        Assert.All(wardrobe.ItemsBySlot, slot => Assert.All(slot.Value, item => Assert.Equal(slot.Key, item.Slot)));
        Assert.Contains("ClothingNeckScarf", wardrobe.Items("head"));
        Assert.Contains("ClothingNeckScarf", wardrobe.Items("neck"));
    }

    [Fact]
    public async Task Clothing_folders_and_a_forks_copy_of_them_make_real_clothing_and_other_folders_props()
    {
        var wardrobe = await Built();

        Assert.False(wardrobe.Find("ClothingHeadCapRed")!.IsNovelty);
        Assert.False(wardrobe.Find("ClothingHeadHardHelmet")!.IsNovelty);
        var plush = wardrobe.Find("PlushieHat")!;
        Assert.True(plush.IsNovelty);
        Assert.Equal(WardrobeItem.PropsCategory, plush.Category);
        Assert.True(wardrobe.Find("ClothingPocketPen")!.IsNovelty);
        Assert.Null(wardrobe.Find("ToolWrench"));
    }

    [Fact]
    public async Task The_category_is_the_folder_below_the_slot_folder_or_else_the_file_name()
    {
        var wardrobe = await Built();

        Assert.Equal("Hats", wardrobe.Find("ClothingHeadCapRed")!.Category);
        Assert.Equal("Hardsuits", wardrobe.Find("ClothingHeadHardHelmet")!.Category);
        Assert.Equal("Jumpsuit", wardrobe.Find("ClothingUniformClerk")!.Category);
        // Listed under both slots, with the one category.
        Assert.Equal("Scarfs", wardrobe.Entries("head").Single(i => i.Id == "ClothingNeckScarf").Category);
        Assert.Equal("Scarfs", wardrobe.Entries("neck").Single().Category);
        Assert.Equal(("Coats", "K9", "Eva helmets"), (Name("OuterClothing/coats.yml"), Name("Head/k9.yml"), Name("Head/eva-helmets.yml")));

        static string Name(string path) => Wardrobe.CategoryOf($"Entities/Clothing/{path}").Category;
    }

    [Fact]
    public async Task Categories_of_a_slot_list_those_of_the_items_shown_with_props_last()
    {
        var wardrobe = await Built();

        Assert.Equal(["Coats", "Hardsuits", "Hats", "Scarfs"], wardrobe.Categories("head"));
        Assert.Equal(["Coats", "Hardsuits", "Hats", "Scarfs", "Props"], wardrobe.Categories("head", novelty: true));
        Assert.Equal(["Coats", "Hardsuits", "Hats", "Misc", "Scarfs"], wardrobe.Categories("head", hidden: true));
    }

    [Fact]
    public async Task Hidden_items_are_those_in_the_hide_or_do_not_map_categories_and_do_not_map_is_inherited()
    {
        var wardrobe = await Built();

        Assert.True(wardrobe.Find("ClothingHeadHood")!.Hidden);
        Assert.True(wardrobe.Find("ClothingHeadMarker")!.Hidden);
        Assert.True(wardrobe.Find("ClothingHeadMarkerChild")!.Hidden);
        // The game does not pass HideSpawnMenu down to children.
        Assert.False(wardrobe.Find("ClothingHeadHoodChild")!.Hidden);
        Assert.False(wardrobe.Find("ClothingHeadCapRed")!.Hidden);

        var shown = wardrobe.Visible("head").Select(i => i.Id).ToList();
        Assert.DoesNotContain("ClothingHeadHood", shown);
        Assert.DoesNotContain("ClothingHeadMarker", shown);
        Assert.DoesNotContain("PlushieHat", shown);
        Assert.Contains("ClothingHeadHoodChild", shown);
        Assert.Contains("PlushieHat", wardrobe.Visible("head", novelty: true).Select(i => i.Id));
        Assert.Contains("ClothingHeadHood", wardrobe.Visible("head", hidden: true).Select(i => i.Id));
    }

    [Fact]
    public async Task Names_suffixes_and_descriptions_come_from_the_forks_translations_first()
    {
        var wardrobe = await Built();

        var blue = wardrobe.Find("ClothingHeadCapBlue")!;
        Assert.Equal(("blue cap", "Dyed", "A blue cap,\ndyed by hand."), (blue.Name, blue.Suffix, blue.Description));
        // No translation: the prototype's own.
        var red = wardrobe.Find("ClothingHeadCapRed")!;
        Assert.Equal(("cap", "Red", "A red cap."), (red.Name, red.Suffix, red.Description));
        // A description that points at another message's.
        Assert.Equal("A blue cap,\ndyed by hand.", wardrobe.Find("ClothingHeadCapGreen")!.Description);
        Assert.Equal("cap", wardrobe.Find("ClothingHeadCapGreen")!.Name);
        // A pointer to nothing, and no description in the prototype.
        Assert.Null(wardrobe.Find("ClothingHeadHardHelmet")!.Description);
        Assert.Null(wardrobe.Find("ClothingHeadHatJob")!.Suffix);
    }

    [Fact]
    public void A_fluent_message_keeps_its_attributes_apart_from_its_value()
    {
        var strings = new FluentStrings();
        strings.Add("""
            ent-Cap = cap
                .desc = A cap
                    on two lines.
                .suffix = Red
            ent-Plain =
                .desc = Only a description.
            ent-Link = link
                .desc = { ent-Cap.desc }
            ent-Loop = loop
                .desc = { ent-Loop.desc }
            ent-Self = self
                .desc = { ent-Cap }
            next = Next
            """);

        Assert.Equal("cap", strings["ent-Cap"]);
        Assert.Equal("A cap\non two lines.", strings.Attribute("ent-Cap", "desc"));
        Assert.Equal("Red", strings.Attribute("ent-Cap", "suffix"));
        Assert.Null(strings["ent-Plain"]);
        Assert.Equal("Only a description.", strings.Attribute("ent-Plain", "desc"));
        Assert.Equal("A cap\non two lines.", strings.Attribute("ent-Link", "desc"));
        Assert.Equal("cap", strings.Attribute("ent-Self", "desc"));
        Assert.Null(strings.Attribute("ent-Loop", "desc"));
        Assert.Null(strings.Attribute("ent-Cap", "nothing"));
        Assert.Equal("Next", strings["next"]);
    }

    [Fact]
    public async Task Names_that_are_alike_get_a_suffix_or_the_end_of_the_id_and_others_keep_theirs()
    {
        var wardrobe = await Built();

        var labels = WardrobeNames.Labels(wardrobe.Visible("head"));

        // Suffixes that differ.
        Assert.Equal("cap (Red)", labels["ClothingHeadCapRed"]);
        Assert.Equal("cap (Green)", labels["ClothingHeadCapGreen"]);
        // No suffix: the item whose id the other's starts with keeps the plain name.
        Assert.Equal("security cap", labels["ClothingHeadCapSecurity"]);
        Assert.Equal("security cap (Alt)", labels["ClothingHeadCapSecurityAlt"]);
        // The same suffix on both: the end of the id.
        Assert.Equal("plain hat (One)", labels["ClothingHeadHatOne"]);
        Assert.Equal("plain hat (Two)", labels["ClothingHeadHatTwo"]);
        // A name nobody else has.
        Assert.Equal("blue cap", labels["ClothingHeadCapBlue"]);
        Assert.Equal(labels.Count, labels.Values.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void Labels_that_would_still_be_alike_use_the_whole_id()
    {
        var items = new[]
        {
            new WardrobeItem("AlphaBeta", "head", "Hats", null, null, false, false) { Name = "hat" },
            new WardrobeItem("AlphaGamma", "head", "Hats", null, null, false, false) { Name = "Hat" },
            new WardrobeItem("Alpha", "head", "Hats", "Alpha", null, false, false) { Name = "hat" },
        };

        var labels = WardrobeNames.Labels(items);

        Assert.Equal("hat (Alpha)", labels["Alpha"]);
        Assert.Equal("hat (Beta)", labels["AlphaBeta"]);
        Assert.Equal("Hat (Gamma)", labels["AlphaGamma"]);
        Assert.Equal("Syndicate operative gear full", WardrobeNames.Humanise("SyndicateOperativeGearFull"));
        Assert.Equal("ERT leader gear", WardrobeNames.Humanise("ERTLeaderGear"));
    }
}
