using Quaxly.McpBridge.Server;

internal static class ServerTests
{
    public static void RunAll()
    {
        TestRunner.Run("QueryStringParser: no query returns empty", () =>
        {
            var r = QueryStringParser.Parse("/decks");
            TestRunner.AssertEqual(0, r.Count);
        });

        TestRunner.Run("QueryStringParser: empty query returns empty", () =>
        {
            var r = QueryStringParser.Parse("/decks?");
            TestRunner.AssertEqual(0, r.Count);
        });

        TestRunner.Run("QueryStringParser: decodes + and %20 and is case-insensitive", () =>
        {
            var r = QueryStringParser.Parse("/collection?Query=N%27s+Zoroark%20ex&limit=10&ownedOnly=false");
            TestRunner.AssertEqual(3, r.Count);
            TestRunner.AssertEqual("N's Zoroark ex", r["query"]);
            TestRunner.AssertEqual("10", r["LIMIT"]);
            TestRunner.AssertEqual("false", r["ownedOnly"]);
        });

        TestRunner.Run("QueryStringParser: ignores malformed segments", () =>
        {
            var r = QueryStringParser.Parse("/cards?foo&bar=baz&=noval&ok=1");
            TestRunner.AssertEqual(2, r.Count);
            TestRunner.AssertEqual("baz", r["bar"]);
            TestRunner.AssertEqual("1", r["ok"]);
        });
    }
}
