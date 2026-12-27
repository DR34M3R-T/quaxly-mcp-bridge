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
    }
}
