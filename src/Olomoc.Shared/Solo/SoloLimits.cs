using Olomoc.Online;

namespace Olomoc.Solo;

/// <summary>A generic ability whose use per planning phase is limited (rulebook p.21).</summary>
public enum GenericAbility { Advance, Attack, Charge }

/// <summary>
/// The limits of the generic abilities (rulebook p.21), the same for the System's cogs as for everyone's,
/// the solo booklet saying nothing against them: per planning phase and per cog, 2 advances, 2 attacks
/// and 2 charges, a charge counting as an advance and an attack too (no 2 advances + a charge, nor
/// 2 attacks + a charge); a Rest is not limited. Until the end of the cycle, a ministry revealed changes
/// them: « Rendement » +1 advance, « Couvre-feu » −1 attack, « Trame noire » no charge for the cogs that
/// are not hostile (the System's are not).
/// </summary>
public static class SoloLimits
{
    public const int AdvancesPerPhase = 2, AttacksPerPhase = 2, ChargesPerPhase = 2;

    /// <summary>The key of a cog's uses of a generic ability in a phase (<see cref="SoloGame.Generic"/>).</summary>
    public static string Key(int phase, string cogId, GenericAbility ability) => $"{phase}:{cogId}:{ability}";

    public static int Used(SoloSituation s, string cogId, GenericAbility ability) =>
        s.Solo.Generic.GetValueOrDefault(Key(s.Phase, cogId, ability));

    /// <summary>How many times per phase, this cycle (the ministries revealed so far change it).</summary>
    public static int Limit(SoloSituation s, GenericAbility ability) => ability switch
    {
        GenericAbility.Advance => AdvancesPerPhase + (Revealed(s, "rendement") ? 1 : 0),
        GenericAbility.Attack => Math.Max(0, AttacksPerPhase - (Revealed(s, "couvre-feu") ? 1 : 0)),
        _ => Revealed(s, "trame-noire") ? 0 : ChargesPerPhase,
    };

    /// <summary>The cog can still use the ability in this phase (a charge: an advance and an attack left too).</summary>
    public static bool Left(SoloSituation s, string cogId, GenericAbility ability) => ability == GenericAbility.Charge
        ? Under(s, cogId, GenericAbility.Charge) && Under(s, cogId, GenericAbility.Advance) && Under(s, cogId, GenericAbility.Attack)
        : Under(s, cogId, ability);

    /// <summary>Counts a use (a charge: an advance and an attack too).</summary>
    public static void Count(SoloSituation s, string cogId, GenericAbility ability)
    {
        GenericAbility[] counted = ability == GenericAbility.Charge
            ? [GenericAbility.Charge, GenericAbility.Advance, GenericAbility.Attack]
            : [ability];
        foreach (var a in counted)
        {
            var key = Key(s.Phase, cogId, a);
            s.Solo.Generic[key] = s.Solo.Generic.GetValueOrDefault(key) + 1;
        }
    }

    private static bool Under(SoloSituation s, string cogId, GenericAbility ability) => Used(s, cogId, ability) < Limit(s, ability);

    // A ministry revealed in this cycle (either side): its effect lasts until the end of the cycle.
    private static bool Revealed(SoloSituation s, string ministry) =>
        s.Game.Planning is { } planning && planning.Slots.Any(row => row.Take(planning.Revealed).Contains(PlanningCard.Ministry(ministry)));
}
