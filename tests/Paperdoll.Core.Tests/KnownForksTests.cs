using Paperdoll.Core.Forks;

namespace Paperdoll.Core.Tests;

public class KnownForksTests
{
    [Fact]
    public void Ids_are_unique()
    {
        var ids = KnownForks.All.Select(f => f.Id.ToLowerInvariant()).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    [Fact]
    public void Server_fork_ids_belong_to_one_fork_each()
    {
        var ids = KnownForks.All.SelectMany(f => f.ServerForkIds).ToList();
        Assert.Equal(ids.Count, ids.Distinct(StringComparer.Ordinal).Count());
    }

    [Theory]
    [InlineData("deltav", "DeltaV-Station/Delta-v")]
    [InlineData("upstream", "space-wizards/space-station-14")]
    public void The_first_targets_are_known(string id, string repository)
    {
        Assert.Equal(repository, KnownForks.Find(id)?.Repository);
    }

    // Each fork's own filter (HumanoidCharacterProfile.EnsureValid with its ic.restricted_names), read 2026-12-22.
    [Theory]
    [InlineData("monolith", "Zoë K. Ångström (R4-D2)", "Zoë K. Ångström (R4-D2)")]
    [InlineData("ratbite", "Zoë K. Ångström (R4-D2)", "Zoë K. Ångström (R4-D2)")]
    [InlineData("frontier", "Zoë K. O'Brien-Lee, 7", "Zoë K OBrien-Lee, ")]
    [InlineData("starlight", "Unit #7, Zoë. Prime", "Unit #7, Zo Prime")]
    [InlineData("sol", "Unit #7, Zoë. Prime", "Unit 7, Zo Prime")]
    [InlineData("omu", "Ann \"Red\" O'Hare, Zoë. 7", "Ann \"Red\" O'Hare, Zo 7")]
    [InlineData("floof", "Zoë Ǽlric. O'Hare, 7", "Zoë Ǽlric O'Hare 7")]
    [InlineData("triad", "Zoë \"Ro\" K. O'Hare, (7)", "Zoë \"Ro\" K. O'Hare, 7")]
    [InlineData("lonestar", "Zoë [R4] {D2} ~|~ #1!", "Zo [R4] {D2} ~|~ #1!")]
    [InlineData("upstream", "Zoë K. O'Brien-Lee, 7", "Zo K O'Brien-Lee 7")]
    public void Names_keep_what_the_forks_own_filter_keeps(string id, string name, string expected)
    {
        Assert.Equal(expected, Profiles.CharacterRules.CheckName(name, KnownForks.Find(id)!.NameRule));
    }

    // MaxDescLength, or ic.flavor_text_length.
    [Theory]
    [InlineData("monolith", 2048)]
    [InlineData("triad", 2048)]
    [InlineData("frontier", 512)]
    public void Descriptions_keep_the_forks_own_length(string id, int length)
    {
        Assert.Equal(length, KnownForks.Find(id)!.MaxFlavorTextLength);
    }

    [Theory]
    [InlineData("euphoria", "euphoria")]
    [InlineData("floof-station-nova", "floof")]
    [InlineData("delta-v", "deltav")]
    [InlineData("wizards-testing", "upstream")]
    [InlineData("GoobLRP", "goob")]
    public void Export_files_map_to_forks_by_fork_id(string forkId, string expected)
    {
        Assert.Equal(expected, KnownForks.FindByServerForkId(forkId)?.Id);
    }
}
