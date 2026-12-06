// The collision groups are ported from Space Station 14 (Content.Shared/Physics/CollisionGroup.cs),
// Copyright (c) 2017-2026 Space Wizards Federation, and the fixture defaults from RobustToolbox
// (Robust.Shared/Physics/Dynamics/Fixture.cs, Robust.Shared/Physics/Collision/Shapes/), Copyright (c)
// 2019 Space Station 14 Contributors; both MIT licence. See THIRD-PARTY-NOTICES.md.

using Paperdoll.Core.Prototypes;
using Paperdoll.Core.Rendering;
using YamlDotNet.RepresentationModel;

namespace Paperdoll.Core.Rooms;

/// <summary>
/// Where a character may stand in a demo room: on any tile but those a wall, window, grille,
/// closed door or solid piece of furniture fills, as the game's collisions keep a person out.
/// Seats, carpets, things on the floor, lamps and wall fittings leave a tile free.
/// </summary>
internal static class Footing
{
    // Content.Shared/Physics/CollisionGroup.cs: the single groups, and the named sets of them a
    // fixture's layer is written in.
    private const int Opaque = 1 << 0, Impassable = 1 << 1, MidImpassable = 1 << 2, HighImpassable = 1 << 3,
        LowImpassable = 1 << 4, BulletImpassable = 1 << 6, InteractImpassable = 1 << 7;

    // What a person bumps into: CollisionGroup.MobMask.
    private const int MobMask = Impassable | HighImpassable | MidImpassable | LowImpassable;

    private static readonly Dictionary<string, int> Groups = new(StringComparer.Ordinal)
    {
        ["Opaque"] = Opaque, ["Impassable"] = Impassable, ["MidImpassable"] = MidImpassable, ["HighImpassable"] = HighImpassable,
        ["LowImpassable"] = LowImpassable, ["BulletImpassable"] = BulletImpassable, ["InteractImpassable"] = InteractImpassable,
        ["MobLayer"] = Opaque | BulletImpassable,
        ["SmallMobLayer"] = Opaque | BulletImpassable,
        ["FlyingMobLayer"] = Opaque | BulletImpassable,
        ["LargeMobLayer"] = Opaque | HighImpassable | MidImpassable | LowImpassable | BulletImpassable,
        ["MachineLayer"] = Opaque | MidImpassable | LowImpassable | BulletImpassable,
        ["TableLayer"] = MidImpassable,
        ["TabletopMachineLayer"] = Opaque | BulletImpassable,
        ["GlassAirlockLayer"] = HighImpassable | MidImpassable | BulletImpassable | InteractImpassable,
        ["AirlockLayer"] = Opaque | HighImpassable | MidImpassable | BulletImpassable | InteractImpassable,
        ["HumanoidBlockLayer"] = HighImpassable | MidImpassable,
        ["SlipLayer"] = MidImpassable | LowImpassable,
        ["WallLayer"] = Opaque | Impassable | HighImpassable | MidImpassable | LowImpassable | BulletImpassable | InteractImpassable,
        ["GlassLayer"] = Impassable | HighImpassable | MidImpassable | LowImpassable | BulletImpassable | InteractImpassable,
        ["HalfWallLayer"] = MidImpassable | LowImpassable,
        ["FlimsyLayer"] = Opaque | HighImpassable | MidImpassable | LowImpassable | InteractImpassable,
        ["SpecialWallLayer"] = Opaque | HighImpassable | MidImpassable | LowImpassable | BulletImpassable,
        ["FullTileLayer"] = Opaque | HighImpassable | MidImpassable | LowImpassable | BulletImpassable | InteractImpassable,
    };

    /// <summary>Whether the entity is a seat a character may sit on (<c>Strap</c>), which turns one sat on it to face its way.</summary>
    public static bool IsSeat(YamlMappingNode entity) => PrototypeYaml.Component(entity, "Strap") != null;

    /// <summary>
    /// Whether the entity keeps a character off its tile: a closed door, or a fixture that is hard,
    /// collides with a person and covers the tile's middle. A seat (<c>Strap</c>) never does.
    /// </summary>
    public static bool Blocks(YamlMappingNode entity)
    {
        if (IsSeat(entity))
            return false;
        // A door, airlock or windoor, closed at round start, fills its doorway however thin its frame.
        if (PrototypeYaml.Component(entity, "Door") != null)
            return !RoundStartLook.DoorOpen(entity);
        // Physics.canCollide defaults to true.
        if (!PrototypeYaml.Bool(PrototypeYaml.Component(entity, "Physics"), "canCollide", true))
            return false;
        if (PrototypeYaml.Mapping(PrototypeYaml.Component(entity, "Fixtures"), "fixtures") is not { } fixtures)
            return false;
        foreach (var fixture in fixtures.Children.Values.OfType<YamlMappingNode>())
        {
            // Fixture.hard defaults to true.
            if (!PrototypeYaml.Bool(fixture, "hard", true))
                continue;
            var layer = PrototypeYaml.Strings(fixture, "layer").Aggregate(0, (mask, name) => mask | Groups.GetValueOrDefault(name));
            if ((layer & MobMask) != 0 && CoversMiddle(PrototypeYaml.Mapping(fixture, "shape")))
                return true;
        }
        return false;
    }

    // Whether a fixture's shape covers its entity's centre, which turning it about leaves in place.
    // An Aabb's bounds default to the whole tile, a circle's radius to half a tile about its middle;
    // a shape not read is taken to cover it.
    private static bool CoversMiddle(YamlMappingNode? shape)
    {
        if (shape == null)
            return true;
        if (PrototypeYaml.Scalar(shape, "bounds") is { } bounds)
        {
            var sides = bounds.Split(',').Select(s => PrototypeYaml.Float(s.Trim())).ToList();
            return sides.Count != 4 || sides.Any(s => s == null) || (sides[0] <= 0 && sides[1] <= 0 && sides[2] >= 0 && sides[3] >= 0);
        }
        if (PrototypeYaml.Scalar(shape, "radius") is { } radiusText)
        {
            var radius = PrototypeYaml.Float(radiusText) ?? 0.5f;
            var (x, y) = PrototypeYaml.Vector(PrototypeYaml.Scalar(shape, "position")) ?? (0, 0);
            return x * x + y * y <= radius * radius;
        }
        if (PrototypeYaml.Sequence(shape, "vertices") is { Children.Count: > 2 } vertices)
        {
            var points = vertices.Children.OfType<YamlScalarNode>().Select(v => PrototypeYaml.Vector(v.Value)).ToList();
            if (points.Any(p => p == null))
                return true;
            return points.Min(p => p!.Value.X) <= 0 && points.Max(p => p!.Value.X) >= 0 && points.Min(p => p!.Value.Y) <= 0 && points.Max(p => p!.Value.Y) >= 0;
        }
        return true;
    }
}
