using Newtonsoft.Json.Linq;
using Quaxly.McpBridge.Cards;
using Quaxly.McpBridge.Decks;
using Quaxly.McpBridge.Server;

var passed = 0;
var failed = 0;

void Run(string name, Action test)
{
    try
    {
        test();
        Console.WriteLine($"[PASS] {name}");
        passed++;
    }
    catch (Exception ex)
    {
        Console.WriteLine($"[FAIL] {name}: {ex.Message}");
        failed++;
    }
}

void AssertEqual<T>(T expected, T actual, string message = "")
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
    {
        throw new Exception($"{message} Expected <{expected}>, got <{actual}>.");
    }
}

void AssertTrue(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

void AssertFalse(bool condition, string message)
{
    if (condition) throw new Exception(message);
}

// --- QueryStringParser ---
Run("QueryStringParser: no query returns empty", () =>
{
    var r = QueryStringParser.Parse("/decks");
    AssertEqual(0, r.Count);
});

Run("QueryStringParser: empty query returns empty", () =>
{
    var r = QueryStringParser.Parse("/decks?");
    AssertEqual(0, r.Count);
});

Run("QueryStringParser: decodes + and %20 and is case-insensitive", () =>
{
    var r = QueryStringParser.Parse("/collection?Query=N%27s+Zoroark%20ex&limit=10&ownedOnly=false");
    AssertEqual(3, r.Count);
    AssertEqual("N's Zoroark ex", r["query"]);
    AssertEqual("10", r["LIMIT"]);
    AssertEqual("false", r["ownedOnly"]);
});

Run("QueryStringParser: ignores malformed segments", () =>
{
    var r = QueryStringParser.Parse("/cards?foo&bar=baz&=noval&ok=1");
    AssertEqual(2, r.Count);
    AssertEqual("baz", r["bar"]);
    AssertEqual("1", r["ok"]);
});

// --- CollectionService.NormalizeFormatFilter ---
Run("NormalizeFormatFilter: null and whitespace return null", () =>
{
    AssertEqual<string?>(null, CollectionService.NormalizeFormatFilter(null));
    AssertEqual<string?>(null, CollectionService.NormalizeFormatFilter("   "));
});

Run("NormalizeFormatFilter: normalizes std/exp/tt aliases", () =>
{
    AssertEqual("std", CollectionService.NormalizeFormatFilter("std"));
    AssertEqual("std", CollectionService.NormalizeFormatFilter(" Standard "));
    AssertEqual("exp", CollectionService.NormalizeFormatFilter("exp"));
    AssertEqual("exp", CollectionService.NormalizeFormatFilter("EXPANDED"));
    AssertEqual("tt", CollectionService.NormalizeFormatFilter("tt"));
    AssertEqual("tt", CollectionService.NormalizeFormatFilter("TrainerTrials"));
    AssertEqual("tt", CollectionService.NormalizeFormatFilter("trainer_trials"));
    AssertEqual("tt", CollectionService.NormalizeFormatFilter("trainer-trials"));
    AssertEqual("legacy", CollectionService.NormalizeFormatFilter(" Legacy "));
});

// --- DeckHelpers.TryParseJsonBody ---
Run("TryParseJsonBody: empty or whitespace yields empty JObject", () =>
{
    AssertTrue(DeckHelpers.TryParseJsonBody("", out var j1, out var e1), "empty should succeed");
    AssertEqual(0, j1.Count);
    AssertEqual<string?>(null, e1);
    AssertTrue(DeckHelpers.TryParseJsonBody("   ", out var j2, out _), "whitespace should succeed");
    AssertEqual(0, j2.Count);
});

Run("TryParseJsonBody: valid and invalid JSON", () =>
{
    AssertTrue(DeckHelpers.TryParseJsonBody("{\"deckName\":\"Test\"}", out var j, out var err), "valid json");
    AssertEqual("Test", j.Value<string>("deckName"));
    AssertEqual<string?>(null, err);

    AssertFalse(DeckHelpers.TryParseJsonBody("{not json", out _, out var badErr), "invalid json should fail");
    AssertTrue(badErr is not null && badErr.StartsWith("Invalid JSON:", StringComparison.Ordinal), "error prefix");
});

// --- DeckPatcher.TryParseCardsMap ---
var fakeCatalog = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
{
    ["SV9-098"] = "sv9_098",
    ["sv9_098"] = "sv9_098",
    ["SV6-130"] = "sv6_130",
    ["SV4-182"] = "sv4_182",
    ["SV1-198"] = "sv1_198"
};
string? ResolveFake(string id) => fakeCatalog.TryGetValue(id, out var canonical) ? canonical : null;

Run("TryParseCardsMap: resolves canonical IDs and skips <= 0", () =>
{
    var obj = JObject.Parse("{\"SV9-098\": 3, \"SV6-130\": 0, \"SV4-182\": -1}");
    AssertTrue(DeckPatcher.TryParseCardsMap(obj, out var cards, out var err, ResolveFake), err ?? "");
    AssertEqual(1, cards.Count);
    AssertEqual(3, cards["sv9_098"]);
});

Run("TryParseCardsMap: rejects non-int, unknown cardId, and empty result", () =>
{
    AssertFalse(DeckPatcher.TryParseCardsMap(JObject.Parse("{\"SV9-098\": \"abc\"}"), out _, out var e1, ResolveFake), "non-int");
    AssertTrue(e1?.Contains("Invalid quantity") == true, e1 ?? "");

    AssertFalse(DeckPatcher.TryParseCardsMap(JObject.Parse("{\"UNKNOWN\": 2}"), out _, out var e2, ResolveFake), "unknown");
    AssertTrue(e2?.Contains("Unknown cardId") == true, e2 ?? "");

    AssertFalse(DeckPatcher.TryParseCardsMap(JObject.Parse("{\"SV9-098\": 0}"), out _, out var e3, ResolveFake), "empty");
    AssertTrue(e3?.Contains("empty deck") == true, e3 ?? "");
});

// --- DeckPatcher.TryApplyChanges ---
Run("TryApplyChanges: add default/explicit/merge and validation", () =>
{
    var cards = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["sv9_098"] = 2 };
    var arr = JArray.Parse("[{\"op\":\"add\",\"cardId\":\"SV9-098\"},{\"op\":\"add\",\"cardId\":\"SV6-130\",\"count\":2}]");
    AssertTrue(DeckPatcher.TryApplyChanges(cards, arr, out var err, ResolveFake), err ?? "");
    AssertEqual(3, cards["sv9_098"]);
    AssertEqual(2, cards["sv6_130"]);

    AssertFalse(DeckPatcher.TryApplyChanges(cards, JArray.Parse("[{\"op\":\"add\",\"cardId\":\"SV9-098\",\"count\":0}]"), out _, ResolveFake), "add 0");
    AssertFalse(DeckPatcher.TryApplyChanges(cards, JArray.Parse("[{\"op\":\"add\",\"cardId\":\"NOPE\",\"count\":1}]"), out _, ResolveFake), "add unknown");
});

Run("TryApplyChanges: remove partial, full removal, missing, invalid", () =>
{
    var cards = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["sv9_098"] = 3, ["sv6_130"] = 1 };
    var arr = JArray.Parse("[{\"op\":\"remove\",\"cardId\":\"sv9_098\",\"count\":2},{\"op\":\"remove\",\"cardId\":\"sv6_130\"}]");
    AssertTrue(DeckPatcher.TryApplyChanges(cards, arr, out var err, ResolveFake), err ?? "");
    AssertEqual(1, cards["sv9_098"]);
    AssertFalse(cards.ContainsKey("sv6_130"), "sv6_130 should be removed");

    AssertFalse(DeckPatcher.TryApplyChanges(cards, JArray.Parse("[{\"op\":\"remove\",\"cardId\":\"sv4_182\"}]"), out _, ResolveFake), "remove missing");
    AssertFalse(DeckPatcher.TryApplyChanges(cards, JArray.Parse("[{\"op\":\"remove\",\"cardId\":\"sv9_098\",\"count\":-1}]"), out _, ResolveFake), "remove <=0");
});

Run("TryApplyChanges: set positive, set <=0 removes, missing count, unknown", () =>
{
    var cards = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["sv9_098"] = 2 };
    var arr = JArray.Parse("[{\"op\":\"set\",\"cardId\":\"SV4-182\",\"count\":4},{\"op\":\"set\",\"cardId\":\"sv9_098\",\"count\":0}]");
    AssertTrue(DeckPatcher.TryApplyChanges(cards, arr, out var err, ResolveFake), err ?? "");
    AssertFalse(cards.ContainsKey("sv9_098"), "set 0 should remove");
    AssertEqual(4, cards["sv4_182"]);

    AssertFalse(DeckPatcher.TryApplyChanges(cards, JArray.Parse("[{\"op\":\"set\",\"cardId\":\"SV4-182\"}]"), out _, ResolveFake), "set missing count");
    AssertFalse(DeckPatcher.TryApplyChanges(cards, JArray.Parse("[{\"op\":\"set\",\"cardId\":\"NOPE\",\"count\":1}]"), out _, ResolveFake), "set unknown");
});

Run("TryApplyChanges: replace full, partial, over-count clamp, merge", () =>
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
    AssertTrue(DeckPatcher.TryApplyChanges(cards, arr, out var err, ResolveFake), err ?? "");
    AssertEqual(1, cards["sv9_098"]);
    AssertEqual(2, cards["sv4_182"]);
    AssertFalse(cards.ContainsKey("sv6_130"), "sv6_130 should be fully moved");
    AssertEqual(3, cards["sv1_198"]);

    AssertFalse(DeckPatcher.TryApplyChanges(cards, JArray.Parse("[{\"op\":\"replace\",\"fromCardId\":\"NOPE\",\"toCardId\":\"SV4-182\"}]"), out _, ResolveFake), "replace missing");
    AssertFalse(DeckPatcher.TryApplyChanges(cards, JArray.Parse("[{\"op\":\"replace\",\"fromCardId\":\"sv9_098\",\"toCardId\":\"NOPE\"}]"), out _, ResolveFake), "replace unknown target");
});

Run("TryApplyChanges: null count, non-int count, non-object item, unsupported op", () =>
{
    var cards = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["sv9_098"] = 1 };
    AssertTrue(DeckPatcher.TryApplyChanges(cards, JArray.Parse("[{\"op\":\"add\",\"cardId\":\"SV9-098\",\"count\":null}]"), out var err, ResolveFake), err ?? "");
    AssertEqual(2, cards["sv9_098"]);

    AssertFalse(DeckPatcher.TryApplyChanges(cards, JArray.Parse("[{\"op\":\"add\",\"cardId\":\"SV9-098\",\"count\":\"two\"}]"), out _, ResolveFake), "non-int count");
    AssertFalse(DeckPatcher.TryApplyChanges(cards, JArray.Parse("[\"oops\"]"), out _, ResolveFake), "non-object");
    AssertFalse(DeckPatcher.TryApplyChanges(cards, JArray.Parse("[{\"op\":\"swap\",\"cardId\":\"sv9_098\"}]"), out _, ResolveFake), "unsupported op");
});

MatchTests.RunAll(Run);

Console.WriteLine($"Summary: {passed} passed, {failed} failed.");
return failed == 0 ? 0 : 1;
