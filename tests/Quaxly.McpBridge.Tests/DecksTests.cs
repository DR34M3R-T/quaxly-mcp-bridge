using Newtonsoft.Json.Linq;
using Quaxly.McpBridge.Decks;

internal static class DecksTests
{
    private static readonly Dictionary<string, string> FakeCatalog = new(StringComparer.OrdinalIgnoreCase)
    {
        ["SV9-098"] = "sv9_098",
        ["sv9_098"] = "sv9_098",
        ["SV6-130"] = "sv6_130",
        ["SV4-182"] = "sv4_182",
        ["SV1-198"] = "sv1_198"
    };

    private static string? ResolveFake(string id) =>
        FakeCatalog.TryGetValue(id, out var canonical) ? canonical : null;

    public static void RunAll()
    {
        TestRunner.Run("TryParseJsonBody: empty or whitespace yields empty JObject", () =>
        {
            TestRunner.AssertTrue(DeckHelpers.TryParseJsonBody("", out var j1, out var e1), "empty should succeed");
            TestRunner.AssertEqual(0, j1.Count);
            TestRunner.AssertEqual<string?>(null, e1);
            TestRunner.AssertTrue(DeckHelpers.TryParseJsonBody("   ", out var j2, out _), "whitespace should succeed");
            TestRunner.AssertEqual(0, j2.Count);
        });

        TestRunner.Run("TryParseJsonBody: valid and invalid JSON", () =>
        {
            TestRunner.AssertTrue(DeckHelpers.TryParseJsonBody("{\"deckName\":\"Test\"}", out var j, out var err), "valid json");
            TestRunner.AssertEqual("Test", j.Value<string>("deckName"));
            TestRunner.AssertEqual<string?>(null, err);

            TestRunner.AssertFalse(DeckHelpers.TryParseJsonBody("{not json", out _, out var badErr), "invalid json should fail");
            TestRunner.AssertTrue(badErr is not null && badErr.StartsWith("Invalid JSON:", StringComparison.Ordinal), "error prefix");
        });

        TestRunner.Run("TryParseCardsMap: resolves canonical IDs and skips <= 0", () =>
        {
            var obj = JObject.Parse("{\"SV9-098\": 3, \"SV6-130\": 0, \"SV4-182\": -1}");
            TestRunner.AssertTrue(DeckPatcher.TryParseCardsMap(obj, out var cards, out var err, ResolveFake), err ?? "");
            TestRunner.AssertEqual(1, cards.Count);
            TestRunner.AssertEqual(3, cards["sv9_098"]);
        });

        TestRunner.Run("TryParseCardsMap: rejects non-int, unknown cardId, and empty result", () =>
        {
            TestRunner.AssertFalse(DeckPatcher.TryParseCardsMap(JObject.Parse("{\"SV9-098\": \"abc\"}"), out _, out var e1, ResolveFake), "non-int");
            TestRunner.AssertTrue(e1?.Contains("Invalid quantity") == true, e1 ?? "");

            TestRunner.AssertFalse(DeckPatcher.TryParseCardsMap(JObject.Parse("{\"UNKNOWN\": 2}"), out _, out var e2, ResolveFake), "unknown");
            TestRunner.AssertTrue(e2?.Contains("Unknown cardId") == true, e2 ?? "");

            TestRunner.AssertFalse(DeckPatcher.TryParseCardsMap(JObject.Parse("{\"SV9-098\": 0}"), out _, out var e3, ResolveFake), "empty");
            TestRunner.AssertTrue(e3?.Contains("empty deck") == true, e3 ?? "");
        });

        TestRunner.Run("TryApplyChanges: add default/explicit/merge and validation", () =>
        {
            var cards = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["sv9_098"] = 2 };
            var arr = JArray.Parse("[{\"op\":\"add\",\"cardId\":\"SV9-098\"},{\"op\":\"add\",\"cardId\":\"SV6-130\",\"count\":2}]");
            TestRunner.AssertTrue(DeckPatcher.TryApplyChanges(cards, arr, out var err, ResolveFake), err ?? "");
            TestRunner.AssertEqual(3, cards["sv9_098"]);
            TestRunner.AssertEqual(2, cards["sv6_130"]);

            TestRunner.AssertFalse(DeckPatcher.TryApplyChanges(cards, JArray.Parse("[{\"op\":\"add\",\"cardId\":\"SV9-098\",\"count\":0}]"), out _, ResolveFake), "add 0");
            TestRunner.AssertFalse(DeckPatcher.TryApplyChanges(cards, JArray.Parse("[{\"op\":\"add\",\"cardId\":\"NOPE\",\"count\":1}]"), out _, ResolveFake), "add unknown");
        });

        TestRunner.Run("TryApplyChanges: remove partial, full removal, missing, invalid", () =>
        {
            var cards = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["sv9_098"] = 3, ["sv6_130"] = 1 };
            var arr = JArray.Parse("[{\"op\":\"remove\",\"cardId\":\"sv9_098\",\"count\":2},{\"op\":\"remove\",\"cardId\":\"sv6_130\"}]");
            TestRunner.AssertTrue(DeckPatcher.TryApplyChanges(cards, arr, out var err, ResolveFake), err ?? "");
            TestRunner.AssertEqual(1, cards["sv9_098"]);
            TestRunner.AssertFalse(cards.ContainsKey("sv6_130"), "sv6_130 should be removed");

            TestRunner.AssertFalse(DeckPatcher.TryApplyChanges(cards, JArray.Parse("[{\"op\":\"remove\",\"cardId\":\"sv4_182\"}]"), out _, ResolveFake), "remove missing");
            TestRunner.AssertFalse(DeckPatcher.TryApplyChanges(cards, JArray.Parse("[{\"op\":\"remove\",\"cardId\":\"sv9_098\",\"count\":-1}]"), out _, ResolveFake), "remove <=0");
        });

        TestRunner.Run("TryApplyChanges: set positive, set <=0 removes, missing count, unknown", () =>
        {
            var cards = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["sv9_098"] = 2 };
            var arr = JArray.Parse("[{\"op\":\"set\",\"cardId\":\"SV4-182\",\"count\":4},{\"op\":\"set\",\"cardId\":\"sv9_098\",\"count\":0}]");
            TestRunner.AssertTrue(DeckPatcher.TryApplyChanges(cards, arr, out var err, ResolveFake), err ?? "");
            TestRunner.AssertFalse(cards.ContainsKey("sv9_098"), "set 0 should remove");
            TestRunner.AssertEqual(4, cards["sv4_182"]);

            TestRunner.AssertFalse(DeckPatcher.TryApplyChanges(cards, JArray.Parse("[{\"op\":\"set\",\"cardId\":\"SV4-182\"}]"), out _, ResolveFake), "set missing count");
            TestRunner.AssertFalse(DeckPatcher.TryApplyChanges(cards, JArray.Parse("[{\"op\":\"set\",\"cardId\":\"NOPE\",\"count\":1}]"), out _, ResolveFake), "set unknown");
        });

        TestRunner.Run("TryApplyChanges: replace full, partial, over-count clamp, merge", () =>
        {
            var cards = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["sv9_098"] = 3,
                ["sv6_130"] = 2,
                ["sv1_198"] = 1
            };
            var arr = JArray.Parse(
                "[{\"op\":\"replace\",\"fromCardId\":\"sv9_098\",\"toCardId\":\"SV4-182\",\"count\":2}," +
                "{\"op\":\"replace\",\"fromCardId\":\"sv6_130\",\"toCardId\":\"SV1-198\",\"count\":9}]");
            TestRunner.AssertTrue(DeckPatcher.TryApplyChanges(cards, arr, out var err, ResolveFake), err ?? "");
            TestRunner.AssertEqual(1, cards["sv9_098"]);
            TestRunner.AssertEqual(2, cards["sv4_182"]);
            TestRunner.AssertFalse(cards.ContainsKey("sv6_130"), "sv6_130 should be fully moved");
            TestRunner.AssertEqual(3, cards["sv1_198"]);

            TestRunner.AssertFalse(DeckPatcher.TryApplyChanges(cards, JArray.Parse("[{\"op\":\"replace\",\"fromCardId\":\"NOPE\",\"toCardId\":\"SV4-182\"}]"), out _, ResolveFake), "replace missing");
            TestRunner.AssertFalse(DeckPatcher.TryApplyChanges(cards, JArray.Parse("[{\"op\":\"replace\",\"fromCardId\":\"sv9_098\",\"toCardId\":\"NOPE\"}]"), out _, ResolveFake), "replace unknown target");
        });

        TestRunner.Run("TryApplyChanges: null count, non-int count, non-object item, unsupported op", () =>
        {
            var cards = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["sv9_098"] = 1 };
            TestRunner.AssertTrue(DeckPatcher.TryApplyChanges(cards, JArray.Parse("[{\"op\":\"add\",\"cardId\":\"SV9-098\",\"count\":null}]"), out var err, ResolveFake), err ?? "");
            TestRunner.AssertEqual(2, cards["sv9_098"]);

            TestRunner.AssertFalse(DeckPatcher.TryApplyChanges(cards, JArray.Parse("[{\"op\":\"add\",\"cardId\":\"SV9-098\",\"count\":\"two\"}]"), out _, ResolveFake), "non-int count");
            TestRunner.AssertFalse(DeckPatcher.TryApplyChanges(cards, JArray.Parse("[\"oops\"]"), out _, ResolveFake), "non-object");
            TestRunner.AssertFalse(DeckPatcher.TryApplyChanges(cards, JArray.Parse("[{\"op\":\"swap\",\"cardId\":\"sv9_098\"}]"), out _, ResolveFake), "unsupported op");
        });
    }
}
