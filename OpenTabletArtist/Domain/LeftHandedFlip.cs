using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenTabletDriver.Desktop.Profiles;
using OpenTabletDriver.Desktop.Reflection;

namespace OpenTabletArtist.Domain;

/// <summary>
/// Left-handed mode: what changes when a tablet is turned round so its buttons are under the other hand.
/// The active area turns 180°, and (each optional) the express keys are renumbered from the other end and
/// the touch strip's two directions trade places, so "the top button" and "slide away from me" still mean
/// what they did. Pure, so the whole flip is testable without a tablet.
/// </summary>
/// <remarks>
/// Every part is its own inverse: applying the same flip twice gives back the profile it started with.
/// That is what lets one toggle switch the mode both on and off.
/// </remarks>
public static class LeftHandedFlip
{
    /// <summary>What a flip did, so switching the mode off undoes exactly that and no more.</summary>
    /// <param name="Rotation">The active-area rotation the flip left behind. If the profile's rotation is
    /// no longer this (a preset was loaded, the artist chose another rotation), the mode is no longer in
    /// force and the record is stale.</param>
    /// <param name="RotationFlipped">True if turning the mode on rotated the active area 180° (false when
    /// the tablet was already at 180°, so turning the mode on or off leaves rotation alone).</param>
    public sealed record State(int Rotation, bool KeysReversed, bool StripInverted, bool RotationFlipped = true);

    /// <summary>Where a tablet's <see cref="State"/> is kept while the mode is on.</summary>
    public static string StateKey(string? tablet) => $"LeftHanded:{tablet}";

    public static string FormatState(State state) => state.RotationFlipped
        ? string.Create(CultureInfo.InvariantCulture,
            $"{state.Rotation}|{(state.KeysReversed ? 1 : 0)}|{(state.StripInverted ? 1 : 0)}")
        : string.Create(CultureInfo.InvariantCulture,
            $"{state.Rotation}|{(state.KeysReversed ? 1 : 0)}|{(state.StripInverted ? 1 : 0)}|0");

    public static State? ParseState(string? stored)
    {
        var parts = stored?.Split('|');
        if (parts is not { Length: 3 or 4 }
            || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var rotation))
            return null;
        bool rotationFlipped = parts.Length == 3 || parts[3] == "1";
        return new State(rotation, parts[1] == "1", parts[2] == "1", rotationFlipped);
    }

    /// <summary>A rotation in whole degrees, 0–359.</summary>
    public static int Normalize(float rotation) => (((int)Math.Round(rotation)) % 360 + 360) % 360;

    /// <summary>The rotation after turning the tablet round.</summary>
    public static int Flipped(float rotation) => (Normalize(rotation) + 180) % 360;

    /// <summary>
    /// Whether turning Left-handed mode on should rotate the active area 180°. If the tablet is already
    /// set to 180°, keep it at 180° instead of flipping it back to 0° (None).
    /// </summary>
    public static bool ShouldFlipOnEnable(float rotation) => Normalize(rotation) != 180;

    /// <summary>
    /// Flip <paramref name="profile"/> in place. Returns false, changing nothing, when the tablet has no
    /// absolute area to turn (a relative-mode profile has no orientation of its own).
    /// </summary>
    /// <param name="digitizer">The tablet's full surface, used to carry an off-centre active area to the
    /// opposite corner. Without it the area turns about its own centre, which is right for the usual
    /// full-surface area and for any area that is centred.</param>
    /// <param name="rotateArea">True to rotate the active area 180° and mirror its centre. Pass false when
    /// the tablet is already at 180° or when toggling only express keys / touch strip live.</param>
    public static bool Apply(Profile profile, (float Width, float Height)? digitizer, bool reverseKeys, bool invertStrip, bool rotateArea = true)
    {
        var area = profile.AbsoluteModeSettings?.Tablet;
        if (area is null) return false;

        if (rotateArea)
        {
            area.Rotation = Flipped(area.Rotation);
            if (digitizer is { Width: > 0, Height: > 0 } full)
            {
                // X/Y are the area's centre. Turning the tablet puts the same patch of surface at the
                // mirrored position, so an area drawn in the bottom-right stays in the artist's bottom-right.
                area.X = full.Width - area.X;
                area.Y = full.Height - area.Y;
            }
        }

        if (reverseKeys) ReverseKeys(profile.BindingSettings.AuxButtons);
        if (invertStrip) InvertStrips(profile.BindingSettings.WheelBindings);
        return true;
    }

    /// <summary>Renumber the express keys from the other end: B1 takes what the last key had, and so on.</summary>
    public static void ReverseKeys(IList<PluginSettingStore?> keys)
    {
        for (int i = 0, j = keys.Count - 1; i < j; i++, j--)
            (keys[i], keys[j]) = (keys[j], keys[i]);
    }

    /// <summary>Swap each strip's two directions, bindings and thresholds together.</summary>
    public static void InvertStrips(IEnumerable<WheelBindingSettings> strips)
    {
        foreach (var strip in strips)
        {
            (strip.ClockwiseRotation, strip.CounterClockwiseRotation) =
                (strip.CounterClockwiseRotation, strip.ClockwiseRotation);
            (strip.ClockwiseActivationThreshold, strip.CounterClockwiseActivationThreshold) =
                (strip.CounterClockwiseActivationThreshold, strip.ClockwiseActivationThreshold);
        }
    }
}
