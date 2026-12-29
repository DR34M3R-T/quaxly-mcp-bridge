using Quaxly.McpBridge.Cards;

internal static class CardsTests
{
    public static void RunAll()
    {
        TestRunner.Run("NormalizeFormatFilter: null and whitespace return null", () =>
        {
            TestRunner.AssertEqual<string?>(null, CollectionService.NormalizeFormatFilter(null));
            TestRunner.AssertEqual<string?>(null, CollectionService.NormalizeFormatFilter("   "));
        });

        TestRunner.Run("NormalizeFormatFilter: normalizes std/exp/tt aliases", () =>
        {
            TestRunner.AssertEqual("std", CollectionService.NormalizeFormatFilter("std"));
            TestRunner.AssertEqual("std", CollectionService.NormalizeFormatFilter(" Standard "));
            TestRunner.AssertEqual("exp", CollectionService.NormalizeFormatFilter("exp"));
            TestRunner.AssertEqual("exp", CollectionService.NormalizeFormatFilter("EXPANDED"));
            TestRunner.AssertEqual("tt", CollectionService.NormalizeFormatFilter("tt"));
            TestRunner.AssertEqual("tt", CollectionService.NormalizeFormatFilter("TrainerTrials"));
            TestRunner.AssertEqual("tt", CollectionService.NormalizeFormatFilter("trainer_trials"));
            TestRunner.AssertEqual("tt", CollectionService.NormalizeFormatFilter("trainer-trials"));
            TestRunner.AssertEqual("legacy", CollectionService.NormalizeFormatFilter(" Legacy "));
        });

        TestRunner.Run("StripRichText: preserves energy/type and mechanic sprites while stripping HTML tags", () =>
        {
            TestRunner.AssertEqual(
                string.Empty,
                CardInfoService.StripRichText(null));
            TestRunner.AssertEqual(
                string.Empty,
                CardInfoService.StripRichText("   "));
            TestRunner.AssertEqual(
                "The Weakness of each of your opponent's {N} Pokémon in play is now {P}.",
                CardInfoService.StripRichText("The Weakness of each of your opponent's <sprite name=\"dragon\" tint=1> Pokémon in play is now <sprite name=\"psychic\" tint=1>."));
            TestRunner.AssertEqual(
                "{G}{R}{W}{L}{P}{F}{D}{M}{Y}{N}{C}",
                CardInfoService.StripRichText(
                    "<sprite name=\"grass\" tint=1><sprite name=\"fire\" tint=1><sprite name=\"water\" tint=1>" +
                    "<sprite name=\"lightning\" tint=1><sprite name=\"psychic\" tint=1><sprite name=\"fighting\" tint=1>" +
                    "<sprite name=\"darkness\" tint=1><sprite name=\"metal\" tint=1><sprite name=\"fairy\" tint=1>" +
                    "<sprite name=\"dragon\" tint=1><sprite name=\"colorless\" tint=1>"));
            TestRunner.AssertEqual(
                "Pokémon ex VSTAR ACE SPEC TAG TEAM !",
                CardInfoService.StripRichText(
                    "<b>Pokémon <sprite name=\"ex\"></b> <color=#fff><sprite name=\"vstar_atk\" tint=1></color> " +
                    "<i><sprite name=\"acespec\" tint=1></i> <sprite name=\"tag_team\" tint=1> <sprite name=\"unknown_icon\">!"));
        });

        TestRunner.Run("NormalizeStage: omits stage for non-Pokemon and null/NONE values", () =>
        {
            TestRunner.AssertEqual<string?>(null, CardInfoService.NormalizeStage(false, "<null>"));
            TestRunner.AssertEqual<string?>(null, CardInfoService.NormalizeStage(false, "NONE"));
            TestRunner.AssertEqual<string?>(null, CardInfoService.NormalizeStage(false, "Basic"));
            TestRunner.AssertEqual<string?>(null, CardInfoService.NormalizeStage(true, "<null>"));
            TestRunner.AssertEqual<string?>(null, CardInfoService.NormalizeStage(true, "NONE"));
            TestRunner.AssertEqual<string?>(null, CardInfoService.NormalizeStage(true, null));
            TestRunner.AssertEqual<string?>(null, CardInfoService.NormalizeStage(true, "  "));
            TestRunner.AssertEqual("Basic", CardInfoService.NormalizeStage(true, "Basic"));
            TestRunner.AssertEqual("Stage 1", CardInfoService.NormalizeStage(true, " Stage 1 "));
            TestRunner.AssertEqual("Stage 2", CardInfoService.NormalizeStage(true, "Stage 2"));
        });

        TestRunner.Run("ResolveTrainerTagFromFormatNames: maps flags with Tool priority over Item", () =>
        {
            TestRunner.AssertEqual("Supporter", CardInfoService.ResolveTrainerTagFromFormatNames(new[] { "Supporter" }));
            TestRunner.AssertEqual("Item", CardInfoService.ResolveTrainerTagFromFormatNames(new[] { "Item" }));
            TestRunner.AssertEqual("Stadium", CardInfoService.ResolveTrainerTagFromFormatNames(new[] { "Stadium" }));
            TestRunner.AssertEqual("Tool", CardInfoService.ResolveTrainerTagFromFormatNames(new[] { "Tool" }));
            TestRunner.AssertEqual("Tool", CardInfoService.ResolveTrainerTagFromFormatNames(new[] { "Item", "Tool" }));
            TestRunner.AssertEqual("Item", CardInfoService.ResolveTrainerTagFromFormatNames(new[] { "Item-Pokemon" }));
            TestRunner.AssertEqual("Trainer", CardInfoService.ResolveTrainerTagFromFormatNames(new[] { "ACE SPEC" }));
            TestRunner.AssertEqual("Trainer", CardInfoService.ResolveTrainerTagFromFormatNames(Array.Empty<string>()));
            TestRunner.AssertEqual("Trainer", CardInfoService.ResolveTrainerTagFromFormatNames(null));
        });

        TestRunner.Run("MatchesCategoryFilter: handles omitted, parent, and subclass filters", () =>
        {
            TestRunner.AssertTrue(CollectionService.MatchesCategoryFilter(null, true, false, false, false, "Basic Stage"), "null filter matches Pokemon");
            TestRunner.AssertTrue(CollectionService.MatchesCategoryFilter("", false, true, false, false, "Supporter"), "empty filter matches Trainer");
            TestRunner.AssertTrue(CollectionService.MatchesCategoryFilter("   ", false, false, true, false, "BasicEnergy"), "whitespace filter matches Energy");

            TestRunner.AssertTrue(CollectionService.MatchesCategoryFilter("Pokemon", true, false, false, false, "Stage 1"), "parent Pokemon matches Stage 1");
            TestRunner.AssertFalse(CollectionService.MatchesCategoryFilter("Pokemon", false, true, false, false, "Supporter"), "parent Pokemon rejects Supporter");
            TestRunner.AssertTrue(CollectionService.MatchesCategoryFilter("Trainer", false, true, false, false, "Tool"), "parent Trainer matches Tool");
            TestRunner.AssertTrue(CollectionService.MatchesCategoryFilter("Energy", false, false, true, false, "BasicEnergy"), "parent Energy matches BasicEnergy");
            TestRunner.AssertTrue(CollectionService.MatchesCategoryFilter("Energy", false, false, false, true, "SpecialEnergy"), "parent Energy matches SpecialEnergy");

            TestRunner.AssertTrue(CollectionService.MatchesCategoryFilter("Supporter", false, true, false, false, "Supporter"), "Supporter matches Supporter");
            TestRunner.AssertFalse(CollectionService.MatchesCategoryFilter("Supporter", false, true, false, false, "Item"), "Supporter rejects Item");
            TestRunner.AssertTrue(CollectionService.MatchesCategoryFilter("Item", false, true, false, false, "Item"), "Item matches Item");
            TestRunner.AssertTrue(CollectionService.MatchesCategoryFilter("Tool", false, true, false, false, "Tool"), "Tool matches Tool");
            TestRunner.AssertTrue(CollectionService.MatchesCategoryFilter("Stadium", false, true, false, false, "Stadium"), "Stadium matches Stadium");
            TestRunner.AssertTrue(CollectionService.MatchesCategoryFilter("BasicEnergy", false, false, true, false, "BasicEnergy"), "BasicEnergy matches BasicEnergy");
            TestRunner.AssertTrue(CollectionService.MatchesCategoryFilter("Basic Energy", false, false, true, false, "BasicEnergy"), "Basic Energy matches BasicEnergy");
            TestRunner.AssertTrue(CollectionService.MatchesCategoryFilter("SpecialEnergy", false, false, false, true, "SpecialEnergy"), "SpecialEnergy matches SpecialEnergy");
            TestRunner.AssertTrue(CollectionService.MatchesCategoryFilter("Basic", true, false, false, false, "Basic Stage"), "Basic matches Basic Stage");
            TestRunner.AssertTrue(CollectionService.MatchesCategoryFilter("Basic Stage", true, false, false, false, "Basic"), "Basic Stage matches Basic");
            TestRunner.AssertFalse(CollectionService.MatchesCategoryFilter("Basic", false, false, true, false, "BasicEnergy"), "Basic rejects BasicEnergy");
            TestRunner.AssertTrue(CollectionService.MatchesCategoryFilter("Stage 1", true, false, false, false, "Stage 1"), "Stage 1 matches Stage 1");
            TestRunner.AssertTrue(CollectionService.MatchesCategoryFilter("Stage1", true, false, false, false, "Stage 1"), "Stage1 matches Stage 1");
            TestRunner.AssertTrue(CollectionService.MatchesCategoryFilter("Stage 2", true, false, false, false, "Stage 2"), "Stage 2 matches Stage 2");
            TestRunner.AssertFalse(CollectionService.MatchesCategoryFilter("Stage 2", true, false, false, false, "Stage 1"), "Stage 2 rejects Stage 1");
        });
    }
}
