using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Quaxly.McpBridge.Match.Actions;
using Quaxly.McpBridge.Match.Selection;
using Quaxly.McpBridge.Match.State;

internal static class MatchTests
{
    private static readonly JsonSerializerSettings CompactJson = new()
    {
        Formatting = Formatting.None,
        NullValueHandling = NullValueHandling.Ignore
    };

    private static void AssertEqual<T>(T expected, T actual, string message = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new Exception($"{message} Expected <{expected}>, got <{actual}>.");
        }
    }

    private static void AssertTrue(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static void AssertFalse(bool condition, string message)
    {
        if (condition) throw new Exception(message);
    }

    public static void RunAll(Action<string, Action> run)
    {
        // --- ShortIdRegistry ---
        run("ShortIdRegistry: sequential assignment, idempotency, and round-trip", () =>
        {
            var m = "match-test-seq";
            AssertEqual("e1", ShortIdRegistry.ToEntityShortId(m, "guid-100"));
            AssertEqual("e2", ShortIdRegistry.ToEntityShortId(m, "guid-200"));
            AssertEqual("e1", ShortIdRegistry.ToEntityShortId(m, "guid-100"));
            AssertEqual("guid-100", ShortIdRegistry.ResolveEntityId("e1"));
            AssertEqual("guid-200", ShortIdRegistry.ResolveEntityId("e2"));
            AssertEqual("unknown-id", ShortIdRegistry.ResolveEntityId("unknown-id"));

            AssertEqual("a1", ShortIdRegistry.ToActionShortId(m, "act-100"));
            AssertEqual("a2", ShortIdRegistry.ToActionShortId(m, "act-200"));
            AssertEqual("a1", ShortIdRegistry.ToActionShortId(m, "act-100"));
            AssertEqual("act-100", ShortIdRegistry.ResolveActionGuid("a1"));
            AssertEqual("unknown-act", ShortIdRegistry.ResolveActionGuid("unknown-act"));
        });

        run("ShortIdRegistry: PRIVATE* cards stay anonymous and empty/null pass through", () =>
        {
            var m = "match-test-private";
            AssertEqual("PRIVATE", ShortIdRegistry.ToEntityShortId(m, "PRIVATE"));
            AssertEqual("PRIVATE_0", ShortIdRegistry.ToEntityShortId(m, "PRIVATE_0"));
            AssertEqual("", ShortIdRegistry.ToEntityShortId(m, null));
            AssertEqual("", ShortIdRegistry.ToEntityShortId(m, ""));
            AssertEqual("", ShortIdRegistry.ToActionShortId(m, null));
            AssertEqual<string?>(null, ShortIdRegistry.ResolveEntityId(null));
            AssertEqual("", ShortIdRegistry.ResolveEntityId(""));
            AssertEqual<string?>(null, ShortIdRegistry.ResolveActionGuid(null));
            // Next non-private card still starts at e1
            AssertEqual("e1", ShortIdRegistry.ToEntityShortId(m, "real-card-1"));
        });

        run("ShortIdRegistry: switching matchId resets counters and clears old mappings", () =>
        {
            AssertEqual("e1", ShortIdRegistry.ToEntityShortId("match-A", "alpha"));
            AssertEqual("e2", ShortIdRegistry.ToEntityShortId("match-A", "beta"));
            AssertEqual("a1", ShortIdRegistry.ToActionShortId("match-A", "alpha-act"));

            AssertEqual("e1", ShortIdRegistry.ToEntityShortId("match-B", "gamma"));
            AssertEqual("a1", ShortIdRegistry.ToActionShortId("match-B", "gamma-act"));
            AssertEqual("gamma", ShortIdRegistry.ResolveEntityId("e1"));
            AssertEqual("e2", ShortIdRegistry.ResolveEntityId("e2")); // old e2 cleared, returns raw id
            AssertEqual("gamma-act", ShortIdRegistry.ResolveActionGuid("a1"));
        });

        // --- EntityHelper ---
        run("EntityHelper: NormalizeEffectType strips MatchLogic prefix only", () =>
        {
            AssertEqual("SpecialConditionEffect", EntityHelper.NormalizeEffectType("MatchLogic.SpecialConditionEffect"));
            AssertEqual("PreventDamageEffect", EntityHelper.NormalizeEffectType("PreventDamageEffect"));
            AssertEqual("Other.CustomEffect", EntityHelper.NormalizeEffectType("Other.CustomEffect"));
        });

        run("EntityHelper: IsCosmeticEffectType filters visual-only effects", () =>
        {
            AssertTrue(EntityHelper.IsCosmeticEffectType("VFXEffect"), "VFXEffect");
            AssertTrue(EntityHelper.IsCosmeticEffectType("PassiveVisualEffect"), "PassiveVisualEffect");
            AssertTrue(EntityHelper.IsCosmeticEffectType("EvolveEffects"), "EvolveEffects");
            AssertFalse(EntityHelper.IsCosmeticEffectType("SpecialConditionEffect"), "SpecialConditionEffect");
            AssertFalse(EntityHelper.IsCosmeticEffectType("PreventDamageEffect"), "PreventDamageEffect");
        });

        // --- BattleLogTracker ---
        run("BattleLogTracker: CleanText strips rich-text tags and uses fallback", () =>
        {
            AssertEqual("Player drew 2 cards.", BattleLogTracker.CleanText("  <color=#FF0000><b>Player</b></color> drew 2 cards.  ", "fallback"));
            AssertEqual("Fallback text", BattleLogTracker.CleanText("   ", "<i>Fallback text</i>"));
            AssertEqual("", BattleLogTracker.CleanText(null, "  "));
        });

        run("BattleLogTracker: IsHighSignalSelfEvent detects key self events", () =>
        {
            var drawAct = new BattleLogTracker.BattleLogEventRecord { actor = "self", actionType = "DrawCard", text = "Action" };
            var flipTxt = new BattleLogTracker.BattleLogEventRecord { actor = "self", actionType = "Effect", text = "Player flipped Heads." };
            var prizeTxt = new BattleLogTracker.BattleLogEventRecord { actor = "self", text = "Player took a Prize card." };
            var attachRoutine = new BattleLogTracker.BattleLogEventRecord { actor = "self", actionType = "AttachCard", text = "Player attached Basic Fire Energy." };
            var revealTxt = new BattleLogTracker.BattleLogEventRecord { actor = "self", text = "Player revealed Buddy-Buddy Poffin." };

            AssertTrue(BattleLogTracker.IsHighSignalSelfEvent(drawAct), "DrawCard actionType");
            AssertTrue(BattleLogTracker.IsHighSignalSelfEvent(flipTxt), "flipped Heads text");
            AssertTrue(BattleLogTracker.IsHighSignalSelfEvent(prizeTxt), "Prize text");
            AssertTrue(BattleLogTracker.IsHighSignalSelfEvent(revealTxt), "revealed text");
            AssertFalse(BattleLogTracker.IsHighSignalSelfEvent(attachRoutine), "routine attach should be low-signal");
        });

        run("BattleLogTracker: EnsureMatch resets sequence and turn on matchId change", () =>
        {
            BattleLogTracker.EnsureMatch("log-match-1");
            BattleLogTracker.EnsureMatch("log-match-2");
            AssertEqual(0, BattleLogTracker.LatestSeq);
            AssertEqual(0, BattleLogTracker.CurrentTurn);
        });

        // --- PokemonSerializer.FormatPreviewDamageRange ---
        run("PokemonSerializer: FormatPreviewDamageRange handles fixed, range, flipUntil, and suppression", () =>
        {
            AssertEqual("180", PokemonSerializer.FormatPreviewDamageRange(180, 180, false, "180+"));
            AssertEqual("60~180", PokemonSerializer.FormatPreviewDamageRange(60, 180, false, "60x"));
            AssertEqual("0+", PokemonSerializer.FormatPreviewDamageRange(0, 60, true, "30+"));
            AssertEqual("30+", PokemonSerializer.FormatPreviewDamageRange(30, 90, true, null));
            AssertEqual<string?>(null, PokemonSerializer.FormatPreviewDamageRange(120, 120, false, "120"));
            AssertEqual<string?>(null, PokemonSerializer.FormatPreviewDamageRange(0, 0, false, null));
            AssertEqual<string?>(null, PokemonSerializer.FormatPreviewDamageRange(0, 0, false, ""));
        });

        // --- DTO JSON Contracts ---
        run("DTO Contract: ApiResult omits null fields", () =>
        {
            var okJson = JObject.Parse(JsonConvert.SerializeObject(ApiResult.Ok("EndTurn"), CompactJson));
            AssertEqual(true, okJson.Value<bool>("ok"));
            AssertEqual("EndTurn", okJson.Value<string>("executed"));
            AssertFalse(okJson.ContainsKey("error"), "ok result must omit error");

            var failJson = JObject.Parse(JsonConvert.SerializeObject(ApiResult.Fail("boom"), CompactJson));
            AssertEqual(false, failJson.Value<bool>("ok"));
            AssertEqual("boom", failJson.Value<string>("error"));
            AssertFalse(failJson.ContainsKey("executed"), "fail result must omit executed");
        });

        run("DTO Contract: ActionsPayload and MainActionItem", () =>
        {
            var payload = new ActionsPayload
            {
                inMatch = true,
                mode = "main",
                actions = new List<MainActionItem>
                {
                    new() { type = "place", entityId = "e1", cardName = "Ralts", targetPos = "Player1Bench" },
                    new() { type = "attack", entityId = "e2", cardName = "Gardevoir ex", actionGuid = "a1", actionName = "Miracle Force", previewDamage = "190" },
                    new() { type = "endTurn" }
                }
            };
            var jo = JObject.Parse(JsonConvert.SerializeObject(payload, CompactJson));
            AssertEqual(true, jo.Value<bool>("inMatch"));
            AssertEqual("main", jo.Value<string>("mode"));
            AssertFalse(jo.ContainsKey("selection"), "selection omitted");
            var actions = (JArray)jo["actions"]!;
            AssertEqual(3, actions.Count);
            AssertEqual("Player1Bench", actions[0].Value<string>("targetPos"));
            AssertEqual("190", actions[1].Value<string>("previewDamage"));
            AssertFalse(((JObject)actions[2]).ContainsKey("entityId"), "endTurn omits entityId");
        });

        run("DTO Contract: PollPayload and BoardStatePayload", () =>
        {
            var outOfMatch = JObject.Parse(JsonConvert.SerializeObject(new BoardStatePayload { inMatch = false }, CompactJson));
            AssertEqual("{\"inMatch\":false}", outOfMatch.ToString(Formatting.None));

            var poll = JObject.Parse(JsonConvert.SerializeObject(new PollPayload
            {
                inMatch = false,
                inMatchQueue = true,
                debugMarkCount = 2
            }, CompactJson));
            AssertEqual(false, poll.Value<bool>("inMatch"));
            AssertEqual(true, poll.Value<bool>("inMatchQueue"));
            AssertEqual(2, poll.Value<int>("debugMarkCount"));
            AssertFalse(poll.ContainsKey("matchId"), "matchId omitted when null");

            var state = JObject.Parse(JsonConvert.SerializeObject(new BoardStatePayload
            {
                inMatch = true,
                matchId = "m1",
                isMyTurn = true,
                turnNumber = 3,
                latestEventSeq = 42,
                stadium = new CardBrief { entityId = "e9", cardSourceId = "sv1_170", cardName = "Artazon" },
                self = new PlayerBoardPayload
                {
                    active = new PokemonSummary
                    {
                        entityId = "e1",
                        cardName = "Pikachu",
                        types = new List<string> { "L" },
                        hp = 60,
                        retreatCost = 1
                    },
                    hand = new List<string> { "e3:Nest Ball" },
                    deckCount = 40,
                    prizesRemaining = 6
                },
                opponent = new PlayerBoardPayload
                {
                    handCount = 5,
                    deckCount = 38,
                    prizesRemaining = 5
                }
            }, CompactJson));
            AssertEqual("Artazon", state["stadium"]!.Value<string>("cardName"));
            AssertEqual(60, state["self"]!["active"]!.Value<int>("hp"));
            AssertEqual(5, state["opponent"]!.Value<int>("handCount"));
            AssertFalse(((JObject)state["opponent"]!).ContainsKey("hand"), "opponent hand omitted");
        });

        run("DTO Contract: SelectionPayload and EntitySelection", () =>
        {
            var sel = new SelectionPayload
            {
                selectionId = "sel-1",
                originCard = "Nest Ball",
                prompt = "Choose a Basic Pokémon",
                selectionTime = 30f,
                details = new SelectionDetails
                {
                    kind = "EntitySelection",
                    originCard = "Nest Ball",
                    totalMinAmount = 0,
                    totalMaxAmount = 1,
                    available = new List<EntitySelectionGroup>
                    {
                        new()
                        {
                            groupIndex = 0,
                            groupTag = "Basic",
                            minAmount = 0,
                            maxAmount = 1,
                            availableTotal = 2,
                            cards = new List<SelectionCardItem>
                            {
                                new()
                                {
                                    cardName = "Ralts",
                                    cardSourceId = "sv1_084",
                                    pos = "Player1Deck",
                                    tag = "Basic",
                                    count = 2,
                                    entityIds = new List<string> { "e10", "e11" }
                                }
                            }
                        }
                    },
                    unavailable = new UnavailableCardsSummary
                    {
                        unavailableTotal = 1,
                        cards = new List<SelectionCardItem> { new() { cardName = "Boss's Orders", count = 1 } }
                    }
                }
            };
            var jo = JObject.Parse(JsonConvert.SerializeObject(sel, CompactJson));
            AssertEqual("sel-1", jo.Value<string>("selectionId"));
            AssertEqual(30f, jo.Value<float>("selectionTime"));
            AssertEqual("EntitySelection", jo["details"]!.Value<string>("kind"));
            AssertEqual(2, jo["details"]!["available"]![0]!["cards"]![0]!.Value<int>("count"));
            AssertEqual(1, jo["details"]!["unavailable"]!.Value<int>("unavailableTotal"));
        });

        run("DTO Contract: ActionRequest deserialization", () =>
        {
            var json = "{\"type\":\"selection\",\"groupSelections\":[{\"groupIndex\":0,\"entityIds\":[\"e1\",\"e2\"]}],\"transfers\":[{\"entityId\":\"e3\",\"targetEntityId\":\"e4\"}],\"damage\":[{\"entityId\":\"e5\",\"newDamageCounters\":3}],\"auto\":false}";
            var req = JsonConvert.DeserializeObject<ActionRequest>(json)!;
            AssertEqual("selection", req.type);
            AssertEqual(1, req.groupSelections!.Count);
            AssertEqual(2, req.groupSelections[0].entityIds!.Count);
            AssertEqual("e3", req.transfers![0].entityId);
            AssertEqual(3, req.damage![0].newDamageCounters);
            AssertEqual(false, req.auto);
        });
    }
}
