using Paperdoll.Core.Rendering;

namespace Paperdoll.Core.Lighting;

/// <summary>A lighting mood applied over a demo room's lit light field.</summary>
public enum RoomMood
{
    /// <summary>The room's own lamps as they shine at round start.</summary>
    Normal = 0,

    /// <summary>Dimmed lamps with a low cool ambient floor.</summary>
    Dim = 1,

    /// <summary>Station red alert lighting: dimmed red-tinted lamps with a red ambient glow.</summary>
    RedAlert = 2,

    /// <summary>Emergency blue lighting: low lamps tinted cool blue with a blue ambient glow.</summary>
    EmergencyBlue = 3,

    /// <summary>Emergency green lighting: low lamps tinted green with a green ambient glow.</summary>
    EmergencyGreen = 4,
}

/// <summary>
/// How a <see cref="RoomMood"/> shapes a room's linear light field: a colour tint and energy
/// multiplier on the lamps' light, plus an ambient tint added over the room.
/// </summary>
public readonly record struct RoomMoodStyle(Rgba LightTint, float Energy, Rgba AmbientTint, float AmbientEnergy)
{
    /// <summary>The lighting parameters for <paramref name="mood"/>; unknown values behave as <see cref="RoomMood.Normal"/>.</summary>
    public static RoomMoodStyle For(RoomMood mood) => mood switch
    {
        RoomMood.Dim => new(Rgba.Parse("#E6E2F5"), 0.42f, Rgba.Parse("#4C5470"), 0.08f),
        RoomMood.RedAlert => new(Rgba.Parse("#FF5E57"), 0.78f, Rgba.Parse("#D92626"), 0.095f),
        RoomMood.EmergencyBlue => new(Rgba.Parse("#5999FF"), 0.80f, Rgba.Parse("#2666D9"), 0.095f),
        RoomMood.EmergencyGreen => new(Rgba.Parse("#59E678"), 0.76f, Rgba.Parse("#26BF48"), 0.090f),
        _ => new(Rgba.White, 1f, new Rgba(0, 0, 0, 1), 0f),
    };
}
