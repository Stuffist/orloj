using Olomoc.Models;

namespace Olomoc.Solo;

// A solo game against the System (« Seul — le Bloc vous attend », Occicat, November 2026): an ordinary
// online game (OnlineGame) played on the device, seat 0 the player (always P1), seat 1 the System,
// whose decisions come from an ISoloOpponent and are applied by SoloRules. What the solo mode adds is
// kept here, in OnlineGame.Solo.

/// <summary>Hostility of the game: the Rogue cards put on top of the Artefact pile (1 to 3).</summary>
public enum Hostility { Amateur = 1, Veteran = 2, Reckless = 3 }

/// <summary>The solo mode's own state, stored with the game.</summary>
public sealed class SoloGame
{
    public const int PlayerSeat = 0;
    public const int SystemSeat = 1;

    /// <summary>The brain playing the System (<see cref="SoloOpponents"/>).</summary>
    public string Opponent { get; set; } = InstinctOpponent.Key;
    public Hostility Hostility { get; set; } = Hostility.Amateur;
    /// <summary>The System cog deployed on each numbered point of the Block (1 to 3, in order).</summary>
    public List<string> Points { get; set; } = new();
    /// <summary>Cycle the per-cycle state below belongs to.</summary>
    public int Cycle { get; set; } = 1;
    /// <summary>Phases (0 to 4) of the cycle whose System card was played (or passed).</summary>
    public List<int> Played { get; set; } = new();
    /// <summary>The System card being played (null: none).</summary>
    public SoloTurn? Turn { get; set; }
    /// <summary>Abilities used once per phase: "{phase}:{cog}#{index}", for the cycle.</summary>
    public List<string> Used { get; set; } = new();
    /// <summary>Generic abilities used per phase and cog, for their limits (<see cref="SoloLimits"/>): "{phase}:{cog}:{ability}", for the cycle.</summary>
    public Dictionary<string, int> Generic { get; set; } = new();
    /// <summary>« Surveillance » played: the cycle whose planning puts the lowest rank activation on the right.</summary>
    public int? SurveillanceCycle { get; set; }
    /// <summary>Mécanismes already looked at (a Faille quantique drawn is applied once).</summary>
    public int Mechanisms { get; set; }
    /// <summary>The last System cog that attacked each player's cog (who to credit when it goes out of action).</summary>
    public Dictionary<string, string> Attackers { get; set; } = new();
    /// <summary>Player's cogs out of action whose victory points were given to the System (or waived).</summary>
    public List<string> Credited { get; set; } = new();
    /// <summary>Player's cogs out of action waiting for the player to say who did it.</summary>
    public List<string> Pending { get; set; } = new();
}

/// <summary>
/// The System card of a phase, being played: the card, the cog it activates (activation, propaganda),
/// the steps taken so far (their texts), done or waiting for the player to resolve an attack.
/// </summary>
public sealed class SoloTurn
{
    public int Phase { get; set; }
    public string Card { get; set; } = "";
    public string? CogId { get; set; }
    public List<SoloStep> Steps { get; set; } = new();
    /// <summary>The last step is an attack the player resolves before the System goes on.</summary>
    public bool Waiting { get; set; }
    public bool Done { get; set; }
}

/// <summary>A step of the System, shown to the player: interface text "solo.step.{Key}" and its arguments (cog ids as "cog:{id}").</summary>
public sealed record SoloStep(string Key, IReadOnlyList<string> Args);

/// <summary>What a System cog does next (decided by an ISoloOpponent, applied by SoloRules).</summary>
public enum SoloActionKind
{
    /// <summary>Nothing more (no action token, nothing to do): the activation ends.</summary>
    Stop,
    /// <summary>A Rest: removes the Stunned token, otherwise a Darkness token (Detail: "stunned", "darkness").</summary>
    Rest,
    /// <summary>A specific ability (Ability: its index on the card) on Target.</summary>
    Ability,
    /// <summary>A melee attack on Target (engaged).</summary>
    Melee,
    /// <summary>A charge on Target: moves to engage it, then attacks.</summary>
    Charge,
    /// <summary>An advance directly toward Target.</summary>
    Advance,
}

public sealed record SoloAction(SoloActionKind Kind, string CogId, string? Target = null, int Ability = 0, string? Detail = null)
{
    public static SoloAction Stop(string cog, string why) => new(SoloActionKind.Stop, cog, Detail: why);
}

/// <summary>Where a solo game stands: still playing, won or lost (and why).</summary>
public enum SoloOutcome { Playing, Won, Lost }

/// <summary>Settings of a new solo game (Variant null: drawn; Layout: a ready-made table, null: none).</summary>
public sealed record SoloOptions(
    string PlayerName,
    string SystemName,
    CabalExport Cabal,
    string Agenda,
    Hostility Hostility,
    string? Variant = null,
    string? Opponent = null,
    string? Layout = null);
