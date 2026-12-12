using Olomoc.Models;
using Olomoc.Services;
using Xunit;

namespace Olomoc.Tests;

/// <summary>Cabal composition (rulebook p.32), rules carried by the cards (buildRules), choices offered, search.</summary>
public class LegalityTests
{
    // Fictitious Coordination card carrying the ALL_MINISTRIES rule: no card of the catalog carries
    // it, but the editor can give it to a card.
    private const string AllMinistries = "(Tous les Ministères)";
    private static readonly Equipment AllMinistriesCard = new()
    {
        Id = "TEST-ALL-MINISTRIES",
        Kind = EquipmentKind.EQUIPMENT,
        Ministry = "COORDINATION",
        BuildRules = { new BuildRule { Type = BuildRuleType.ALL_MINISTRIES } },
        Published = true
    };

    private static AppData D => AppData.Value;

    // Slots: (cog id, equipment/boon id).
    private static LegalityResult Check(string faction, params (string Cog, string Equipment)[] slots) =>
        D.Catalog.CheckLegality(faction,
            slots.Select(s => (Cog?)D.Cog(s.Cog)).ToArray(),
            slots.Select(s => (Equipment?)(s.Equipment == AllMinistries ? AllMinistriesCard : D.Equipment(s.Equipment))).ToArray());

    private static void AssertLegal(LegalityResult r) =>
        Assert.True(r.IsLegal, "illegal: " + string.Join(" | ", r.Issues.Select(i => i.Key)));

    private static LegalityIssue AssertIssue(LegalityResult r, string key)
    {
        Assert.False(r.IsLegal);
        return Assert.Single(r.Issues, i => i.Key == key);
    }

    private static Cog?[] Cogs(params string?[] ids) => ids.Select(id => id is null ? null : (Cog?)D.Cog(id)).ToArray();

    [Fact]
    public void Three_cogs_or_two_of_different_ranks_each_equipped()
    {
        AssertLegal(Check("MAISEL", ("3R06", "E03" /* Phéromones */), ("2R11", "E07" /* Ration */), ("1R01", "E08" /* Lumen */)));
        AssertLegal(Check("MAISEL", ("3R06", "E03"), ("1R01", "E08")));
        AssertIssue(Check("MAISEL", ("3R06", "E03")), "composition");
        AssertIssue(D.Catalog.CheckLegality("MAISEL", Cogs("3R06", "1R01"), [D.Equipment("E03"), null]), "unequipped");
    }

    [Fact]
    public void Recruitment_cards_Harmonium_Asservisseur_and_all_Ministries()
    {
        // Harmonium: a cog of the Axis; without it, out of faction.
        AssertLegal(Check("MAISEL", ("3R06", "E03"), ("2R08", "D01" /* Carapace */), ("1R01", "E11" /* Harmonium */)));
        Assert.Equal(new[] { "2R08" }, AssertIssue(Check("MAISEL", ("3R06", "E03"), ("2R08", "D01"), ("1R01", "E08")), "outsideFaction").Args[1].Values);

        // Asservisseur mental: carried by the cog it recruits, not by another.
        AssertLegal(Check("OTHERS", ("3R17", "E26" /* Dose de Mélisse */), ("2R02", "E13" /* Asservisseur mental */), ("1R09", "D01")));
        Assert.Equal(new[] { "2R02" }, AssertIssue(Check("OTHERS", ("3R17", "E26"), ("2R02", "D01"), ("1R09", "E13")), "outsideFaction").Args[1].Values);

        // All the Ministries: the Fringe available.
        AssertLegal(Check("MAISEL", ("3R06", "E26"), ("2R04", "E03"), ("1R01", AllMinistries)));
        AssertIssue(Check("MAISEL", ("3R06", "E26"), ("2R04", "E03"), ("1R01", "E08")), "ministryAbsent");
    }

    [Fact]
    public void Choices_offered_by_the_recruitment_rules()
    {
        var c = D.Catalog;
        Assert.Contains(c.AvailableCogs(2, "MAISEL", null, CogQuery.Empty), x => x.Id == "2R08");
        Assert.Equal("Harmonium", D.L.ReferenceName(c.RecruitVia(D.Cog("2R08"), "MAISEL")!));
        Assert.Equal(c.Catalog.Cogs.Count(x => x.Rank == 2), c.AvailableCogs(2, "OTHERS", null, CogQuery.Empty).Count);
        foreach (var cog in c.Catalog.Cogs)
            Assert.Equal(c.AllFactions.Where(f => c.Fits(cog, f.Code)).Select(f => f.Code), c.FactionsOf(cog).Select(f => f.Faction));

        // Factions still possible: two Axis cogs, a single Harmonium.
        Assert.Equal(["URKARAS"], c.CompatibleFactions([null, null, D.Cog("1R16")]));
        Assert.DoesNotContain("MAISEL", c.CompatibleFactions(Cogs("3R07", "2R08", null)));
        Assert.Contains("OTHERS", c.CompatibleFactions(Cogs("3R07", "2R08", null)));

        // Equipment: of their Ministries (Harmony, Effort) and the faction; not Security, the Axis or another faction.
        var equipable = c.EquipableByCabal(Cogs("3R06", "2R11", null), new Equipment?[3], "MAISEL")!;
        Assert.All(new[] { "E03", "E07", "E11" }, id => Assert.Contains(id, equipable));
        Assert.All(new[] { "E08", "D01", "E13" }, id => Assert.DoesNotContain(id, equipable));
    }

    [Fact]
    public void Conflicting_choices_greyed_out_swapped_or_equipped_automatically()
    {
        var c = D.Catalog;
        // Harmonium already used (by 3R07, of the Axis): another Axis cog greyed out, displacing it.
        var axis = Cogs("3R07", null, "1R01");
        Assert.False(c.CanJoin(1, D.Cog("2R08"), axis, "MAISEL"));
        Assert.True(c.CanJoin(1, D.Cog("2R11"), axis, "MAISEL"));
        Assert.Equal(new[] { 0 }, c.CogConflict(1, D.Cog("2R08"), axis, "MAISEL")?.Displaced);

        // The card recruiting a cog equipped with it, unless already there.
        var maisel = Cogs(null, "2R08", "1R01");
        Assert.Equal("Harmonium", D.L.ReferenceName(c.RecruitCard(1, maisel, new Equipment?[3], "MAISEL")!));
        Assert.Null(c.RecruitCard(1, maisel, [null, null, D.Equipment("E11")], "MAISEL"));

        // Equipment already carried, or its Ministry already used: taken from the other cog.
        var cogs = Cogs("3R06", "2R11", "1R01");                                        // Harmony, Effort, Security
        Equipment?[] equipment = [D.Equipment("E03"), null, null];
        var duplicate = c.EquipmentConflict(1, D.Equipment("E03"), cogs, equipment);
        Assert.Equal("equipment.swap.duplicate", duplicate?.Reason);
        Assert.Equal(new[] { 0 }, duplicate!.Displaced);
        var ministry = c.EquipmentConflict(1, D.Equipment("E21" /* Collier de dévotion */), cogs, equipment);
        Assert.Equal("equipment.swap.ministry", ministry?.Reason);
        Assert.Equal(new[] { 0 }, ministry!.Displaced);
        Assert.Null(c.EquipmentConflict(1, D.Equipment("E07"), cogs, equipment));
    }

    [Fact]
    public void Search_free_words_and_stat_conditions_in_every_language()
    {
        string Parsed(string input)
        {
            var q = CogQuery.Parse(input, D.L.StatKeywords());
            return string.Join(" ", q.Conditions.Select(c => $"{c.Stat}{c.Op}{c.Value}")) + " | " + string.Join(",", q.Words);
        }
        Assert.Equal("Ranged>4 Dodge<=3 | kantor", Parsed("kantor tir>4 esq<=3"));
        Assert.Equal("Ranged>4 Dodge<=3 | ", Parsed("rng>4 dod<=3"));             // English keywords
        Assert.Equal("Dodge<3 | petra,garde", Parsed("Pétra GARDE tir> esq<3"));   // accents, case, a condition being typed

        var q = CogQuery.Parse("tir>4 esq<=3", D.L.StatKeywords());
        Assert.Equal(D.Catalog.Catalog.Cogs.Count(c => c.Stats.Ranged > 4 && c.Stats.Dodge <= 3),
            Enumerable.Range(1, 3).Sum(rank => D.Catalog.AvailableCogs(rank, null, null, q).Count));
    }
}
