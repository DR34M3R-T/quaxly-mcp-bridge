using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Quaxly.McpBridge.Diagnostics;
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

    public static void RunAll()
    {
        // --- ShortIdRegistry ---
        TestRunner.Run("ShortIdRegistry: sequential assignment, idempotency, and round-trip", () =>
        {
            var m = "match-test-seq";
            TestRunner.AssertEqual("e1", ShortIdRegistry.ToEntityShortId(m, "guid-100"));
            TestRunner.AssertEqual("e2", ShortIdRegistry.ToEntityShortId(m, "guid-200"));
            TestRunner.AssertEqual("e1", ShortIdRegistry.ToEntityShortId(m, "guid-100"));
            TestRunner.AssertEqual("guid-100", ShortIdRegistry.ResolveEntityId("e1"));
            TestRunner.AssertEqual("guid-200", ShortIdRegistry.ResolveEntityId("e2"));
            TestRunner.AssertEqual("unknown-id", ShortIdRegistry.ResolveEntityId("unknown-id"));

            TestRunner.AssertEqual("a1", ShortIdRegistry.ToActionShortId(m, "act-100"));
            TestRunner.AssertEqual("a2", ShortIdRegistry.ToActionShortId(m, "act-200"));
            TestRunner.AssertEqual("a1", ShortIdRegistry.ToActionShortId(m, "act-100"));
            TestRunner.AssertEqual("act-100", ShortIdRegistry.ResolveActionGuid("a1"));
            TestRunner.AssertEqual("unknown-act", ShortIdRegistry.ResolveActionGuid("unknown-act"));
        });

        TestRunner.Run("ShortIdRegistry: PRIVATE* cards stay anonymous and empty/null pass through", () =>
        {
            var m = "match-test-private";
            TestRunner.AssertEqual("PRIVATE", ShortIdRegistry.ToEntityShortId(m, "PRIVATE"));
            TestRunner.AssertEqual("PRIVATE_0", ShortIdRegistry.ToEntityShortId(m, "PRIVATE_0"));
            TestRunner.AssertEqual("", ShortIdRegistry.ToEntityShortId(m, null));
            TestRunner.AssertEqual("", ShortIdRegistry.ToEntityShortId(m, ""));
            TestRunner.AssertEqual("", ShortIdRegistry.ToActionShortId(m, null));
            TestRunner.AssertEqual<string?>(null, ShortIdRegistry.ResolveEntityId(null));
            TestRunner.AssertEqual("", ShortIdRegistry.ResolveEntityId(""));
            TestRunner.AssertEqual<string?>(null, ShortIdRegistry.ResolveActionGuid(null));
            // Next non-private card still starts at e1
            TestRunner.AssertEqual("e1", ShortIdRegistry.ToEntityShortId(m, "real-card-1"));
        });

        TestRunner.Run("ShortIdRegistry: switching matchId resets counters and clears old mappings", () =>
        {
            TestRunner.AssertEqual("e1", ShortIdRegistry.ToEntityShortId("match-A", "alpha"));
            TestRunner.AssertEqual("e2", ShortIdRegistry.ToEntityShortId("match-A", "beta"));
            TestRunner.AssertEqual("a1", ShortIdRegistry.ToActionShortId("match-A", "alpha-act"));

            TestRunner.AssertEqual("e1", ShortIdRegistry.ToEntityShortId("match-B", "gamma"));
            TestRunner.AssertEqual("a1", ShortIdRegistry.ToActionShortId("match-B", "gamma-act"));
            TestRunner.AssertEqual("gamma", ShortIdRegistry.ResolveEntityId("e1"));
            TestRunner.AssertEqual("e2", ShortIdRegistry.ResolveEntityId("e2")); // old e2 cleared, returns raw id
            TestRunner.AssertEqual("gamma-act", ShortIdRegistry.ResolveActionGuid("a1"));
        });

        // --- EntityHelper ---
        TestRunner.Run("EntityHelper: NormalizeEffectType strips MatchLogic prefix only", () =>
        {
            TestRunner.AssertEqual("SpecialConditionEffect", EntityHelper.NormalizeEffectType("MatchLogic.SpecialConditionEffect"));
            TestRunner.AssertEqual("PreventDamageEffect", EntityHelper.NormalizeEffectType("PreventDamageEffect"));
            TestRunner.AssertEqual("Other.CustomEffect", EntityHelper.NormalizeEffectType("Other.CustomEffect"));
        });

        TestRunner.Run("EntityHelper: IsCosmeticEffectType filters visual-only effects", () =>
        {
            TestRunner.AssertTrue(EntityHelper.IsCosmeticEffectType("VFXEffect"), "VFXEffect");
            TestRunner.AssertTrue(EntityHelper.IsCosmeticEffectType("PassiveVisualEffect"), "PassiveVisualEffect");
            TestRunner.AssertTrue(EntityHelper.IsCosmeticEffectType("EvolveEffects"), "EvolveEffects");
            TestRunner.AssertFalse(EntityHelper.IsCosmeticEffectType("SpecialConditionEffect"), "SpecialConditionEffect");
            TestRunner.AssertFalse(EntityHelper.IsCosmeticEffectType("PreventDamageEffect"), "PreventDamageEffect");
        });

        // --- BattleLogTracker ---
        TestRunner.Run("BattleLogTracker: CleanText strips rich-text tags and uses fallback", () =>
        {
            TestRunner.AssertEqual("Player drew 2 cards.", BattleLogTracker.CleanText("  <color=#FF0000><b>Player</b></color> drew 2 cards.  ", "fallback"));
            TestRunner.AssertEqual("Fallback text", BattleLogTracker.CleanText("   ", "<i>Fallback text</i>"));
            TestRunner.AssertEqual("", BattleLogTracker.CleanText(null, "  "));
        });

        TestRunner.Run("BattleLogTracker: IsHighSignalSelfEvent detects key self events", () =>
        {
            var drawAct = new BattleLogTracker.BattleLogEventRecord { actor = "self", actionType = "DrawCard", text = "Action" };
            var flipTxt = new BattleLogTracker.BattleLogEventRecord { actor = "self", actionType = "Effect", text = "Player flipped Heads." };
            var prizeTxt = new BattleLogTracker.BattleLogEventRecord { actor = "self", text = "Player took a Prize card." };
            var attachRoutine = new BattleLogTracker.BattleLogEventRecord { actor = "self", actionType = "AttachCard", text = "Player attached Basic Fire Energy." };
            var revealTxt = new BattleLogTracker.BattleLogEventRecord { actor = "self", text = "Player revealed Buddy-Buddy Poffin." };

            TestRunner.AssertTrue(BattleLogTracker.IsHighSignalSelfEvent(drawAct), "DrawCard actionType");
            TestRunner.AssertTrue(BattleLogTracker.IsHighSignalSelfEvent(flipTxt), "flipped Heads text");
            TestRunner.AssertTrue(BattleLogTracker.IsHighSignalSelfEvent(prizeTxt), "Prize text");
            TestRunner.AssertTrue(BattleLogTracker.IsHighSignalSelfEvent(revealTxt), "revealed text");
            TestRunner.AssertFalse(BattleLogTracker.IsHighSignalSelfEvent(attachRoutine), "routine attach should be low-signal");
        });

        TestRunner.Run("BattleLogTracker: EnsureMatch resets sequence and turn on matchId change", () =>
        {
            BattleLogTracker.EnsureMatch("log-match-1");
            BattleLogTracker.EnsureMatch("log-match-2");
            TestRunner.AssertEqual(0, BattleLogTracker.LatestSeq);
            TestRunner.AssertEqual(0, BattleLogTracker.CurrentTurn);
        });

        // --- PokemonSerializer.FormatPreviewDamageRange ---
        TestRunner.Run("PokemonSerializer: FormatPreviewDamageRange handles fixed, range, flipUntil, and suppression", () =>
        {
            TestRunner.AssertEqual("180", PokemonSerializer.FormatPreviewDamageRange(180, 180, false, "180+"));
            TestRunner.AssertEqual("60~180", PokemonSerializer.FormatPreviewDamageRange(60, 180, false, "60x"));
            TestRunner.AssertEqual("0+", PokemonSerializer.FormatPreviewDamageRange(0, 60, true, "30+"));
            TestRunner.AssertEqual("30+", PokemonSerializer.FormatPreviewDamageRange(30, 90, true, null));
            TestRunner.AssertEqual<string?>(null, PokemonSerializer.FormatPreviewDamageRange(120, 120, false, "120"));
            TestRunner.AssertEqual<string?>(null, PokemonSerializer.FormatPreviewDamageRange(0, 0, false, null));
            TestRunner.AssertEqual<string?>(null, PokemonSerializer.FormatPreviewDamageRange(0, 0, false, ""));
        });

        // --- DTO JSON Contracts ---
        TestRunner.Run("DTO Contract: ApiResult omits null fields", () =>
        {
            var okJson = JObject.Parse(JsonConvert.SerializeObject(ApiResult.Ok("EndTurn"), CompactJson));
            TestRunner.AssertEqual(true, okJson.Value<bool>("ok"));
            TestRunner.AssertEqual("EndTurn", okJson.Value<string>("executed"));
            TestRunner.AssertFalse(okJson.ContainsKey("error"), "ok result must omit error");

            var failJson = JObject.Parse(JsonConvert.SerializeObject(ApiResult.Fail("boom"), CompactJson));
            TestRunner.AssertEqual(false, failJson.Value<bool>("ok"));
            TestRunner.AssertEqual("boom", failJson.Value<string>("error"));
            TestRunner.AssertFalse(failJson.ContainsKey("executed"), "fail result must omit executed");
        });

        TestRunner.Run("DTO Contract: ActionsPayload and MainActionItem", () =>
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
            TestRunner.AssertEqual(true, jo.Value<bool>("inMatch"));
            TestRunner.AssertEqual("main", jo.Value<string>("mode"));
            TestRunner.AssertFalse(jo.ContainsKey("selection"), "selection omitted");
            var actions = (JArray)jo["actions"]!;
            TestRunner.AssertEqual(3, actions.Count);
            TestRunner.AssertEqual("Player1Bench", actions[0].Value<string>("targetPos"));
            TestRunner.AssertEqual("190", actions[1].Value<string>("previewDamage"));
            TestRunner.AssertFalse(((JObject)actions[2]).ContainsKey("entityId"), "endTurn omits entityId");
        });

        TestRunner.Run("DTO Contract: PollPayload and BoardStatePayload", () =>
        {
            var outOfMatch = JObject.Parse(JsonConvert.SerializeObject(new BoardStatePayload { inMatch = false }, CompactJson));
            TestRunner.AssertEqual("{\"inMatch\":false}", outOfMatch.ToString(Formatting.None));

            var poll = JObject.Parse(JsonConvert.SerializeObject(new PollPayload
            {
                inMatch = false,
                inMatchQueue = true,
                debugMarkCount = 2
            }, CompactJson));
            TestRunner.AssertEqual(false, poll.Value<bool>("inMatch"));
            TestRunner.AssertEqual(true, poll.Value<bool>("inMatchQueue"));
            TestRunner.AssertEqual(2, poll.Value<int>("debugMarkCount"));
            TestRunner.AssertFalse(poll.ContainsKey("matchId"), "matchId omitted when null");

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
            TestRunner.AssertEqual("Artazon", state["stadium"]!.Value<string>("cardName"));
            TestRunner.AssertEqual(60, state["self"]!["active"]!.Value<int>("hp"));
            TestRunner.AssertEqual(5, state["opponent"]!.Value<int>("handCount"));
            TestRunner.AssertFalse(((JObject)state["opponent"]!).ContainsKey("hand"), "opponent hand omitted");
        });

        TestRunner.Run("DTO Contract: SelectionPayload and EntitySelection", () =>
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
                    totalMinAmount = 0,
                    totalMaxAmount = 1,
                    available = new List<EntitySelectionGroup>
                    {
                        new()
                        {
                            groupIndex = 0,
                            pos = "Player1Deck",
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
            TestRunner.AssertEqual("sel-1", jo.Value<string>("selectionId"));
            TestRunner.AssertEqual("Nest Ball", jo.Value<string>("originCard"));
            TestRunner.AssertEqual(30f, jo.Value<float>("selectionTime"));
            var details = (JObject)jo["details"]!;
            TestRunner.AssertEqual("EntitySelection", details.Value<string>("kind"));
            TestRunner.AssertFalse(details.ContainsKey("originCard"), "details must omit redundant originCard");
            TestRunner.AssertEqual("Player1Deck", details["available"]![0]!.Value<string>("pos"));
            TestRunner.AssertEqual(2, details["available"]![0]!["cards"]![0]!.Value<int>("count"));
            TestRunner.AssertEqual(1, details["unavailable"]!.Value<int>("unavailableTotal"));
        });

        TestRunner.Run("SelectionSerializer: IsPokemonTag filters energies, trainers, and unknown cards", () =>
        {
            TestRunner.AssertTrue(SelectionSerializer.IsPokemonTag("Pokemon"), "Pokemon");
            TestRunner.AssertTrue(SelectionSerializer.IsPokemonTag("Basic"), "Basic");
            TestRunner.AssertTrue(SelectionSerializer.IsPokemonTag("Stage1"), "Stage1");
            TestRunner.AssertTrue(SelectionSerializer.IsPokemonTag("Stage2"), "Stage2");
            TestRunner.AssertTrue(SelectionSerializer.IsPokemonTag("MEGA"), "MEGA");
            TestRunner.AssertFalse(SelectionSerializer.IsPokemonTag("BasicEnergy"), "BasicEnergy");
            TestRunner.AssertFalse(SelectionSerializer.IsPokemonTag("SpecialEnergy"), "SpecialEnergy");
            TestRunner.AssertFalse(SelectionSerializer.IsPokemonTag("Item"), "Item");
            TestRunner.AssertFalse(SelectionSerializer.IsPokemonTag("Supporter"), "Supporter");
            TestRunner.AssertFalse(SelectionSerializer.IsPokemonTag("Tool"), "Tool");
            TestRunner.AssertFalse(SelectionSerializer.IsPokemonTag("Stadium"), "Stadium");
            TestRunner.AssertFalse(SelectionSerializer.IsPokemonTag("Trainer"), "Trainer");
            TestRunner.AssertFalse(SelectionSerializer.IsPokemonTag("Card"), "Card");
            TestRunner.AssertFalse(SelectionSerializer.IsPokemonTag(""), "empty");
            TestRunner.AssertFalse(SelectionSerializer.IsPokemonTag(null), "null");
        });

        TestRunner.Run("ActionExecutor: IsSetupTransitionLag detects non-setup actions during setup", () =>
        {
            TestRunner.AssertFalse(ActionExecutor.IsSetupTransitionLag(false, false, true), "not setup phase");
            TestRunner.AssertFalse(ActionExecutor.IsSetupTransitionLag(true, false, false), "normal setup (even when turnNumber is already 1)");
            TestRunner.AssertFalse(ActionExecutor.IsSetupTransitionLag(true, true, false), "setup my turn");
            TestRunner.AssertFalse(ActionExecutor.IsSetupTransitionLag(true, true, true), "isMyTurn already flipped true");
            TestRunner.AssertTrue(ActionExecutor.IsSetupTransitionLag(true, false, true), "non-setup action lag");
        });

        TestRunner.Run("SelectionSerializer: IsHiddenZonePos separates hidden and public zones", () =>
        {
            TestRunner.AssertTrue(SelectionSerializer.IsHiddenZonePos("Player1Deck"), "Player1Deck");
            TestRunner.AssertTrue(SelectionSerializer.IsHiddenZonePos("Player2Deck"), "Player2Deck");
            TestRunner.AssertTrue(SelectionSerializer.IsHiddenZonePos("Player1Prize"), "Player1Prize");
            TestRunner.AssertTrue(SelectionSerializer.IsHiddenZonePos("Player2Prize"), "Player2Prize");
            TestRunner.AssertTrue(SelectionSerializer.IsHiddenZonePos("Unknown"), "Unknown");
            TestRunner.AssertTrue(SelectionSerializer.IsHiddenZonePos("NONE"), "NONE");
            TestRunner.AssertTrue(SelectionSerializer.IsHiddenZonePos(null), "null");
            TestRunner.AssertFalse(SelectionSerializer.IsHiddenZonePos("Player1Hand"), "Player1Hand");
            TestRunner.AssertFalse(SelectionSerializer.IsHiddenZonePos("Player1Discard"), "Player1Discard");
            TestRunner.AssertFalse(SelectionSerializer.IsHiddenZonePos("Player1Active"), "Player1Active");
            TestRunner.AssertFalse(SelectionSerializer.IsHiddenZonePos("Player1Bench"), "Player1Bench");
            TestRunner.AssertFalse(SelectionSerializer.IsHiddenZonePos("Player1LostZone"), "Player1LostZone");
            TestRunner.AssertFalse(SelectionSerializer.IsHiddenZonePos("BoardStadium"), "BoardStadium");
        });

        TestRunner.Run("SelectionSerializer: CompactEntitySelectionGroup hoists pos and deduplicates matching tag", () =>
        {
            var sameZoneSingleTag = new EntitySelectionGroup
            {
                groupIndex = 0,
                groupTag = "Basic",
                cards = new List<SelectionCardItem>
                {
                    new() { cardName = "Ralts", pos = "Player1Deck", tag = "Basic", count = 2 },
                    new() { cardName = "Pidgey", pos = "Player1Deck", tag = "Basic", count = 1 }
                }
            };
            SelectionSerializer.CompactEntitySelectionGroup(sameZoneSingleTag);
            TestRunner.AssertEqual("Player1Deck", sameZoneSingleTag.pos);
            TestRunner.AssertEqual<string?>(null, sameZoneSingleTag.cards[0].pos);
            TestRunner.AssertEqual<string?>(null, sameZoneSingleTag.cards[1].pos);
            TestRunner.AssertEqual<string?>(null, sameZoneSingleTag.cards[0].tag);
            TestRunner.AssertEqual<string?>(null, sameZoneSingleTag.cards[1].tag);

            var mixedZoneMultiTag = new EntitySelectionGroup
            {
                groupIndex = 1,
                groupTag = new List<string> { "Basic", "Item" },
                cards = new List<SelectionCardItem>
                {
                    new() { cardName = "Ralts", pos = "Player1Hand", tag = "Basic", count = 1 },
                    new() { cardName = "Nest Ball", pos = "Player1Discard", tag = "Item", count = 1 }
                }
            };
            SelectionSerializer.CompactEntitySelectionGroup(mixedZoneMultiTag);
            TestRunner.AssertEqual<string?>(null, mixedZoneMultiTag.pos);
            TestRunner.AssertEqual("Player1Hand", mixedZoneMultiTag.cards[0].pos);
            TestRunner.AssertEqual("Player1Discard", mixedZoneMultiTag.cards[1].pos);
            TestRunner.AssertEqual("Basic", mixedZoneMultiTag.cards[0].tag);
            TestRunner.AssertEqual("Item", mixedZoneMultiTag.cards[1].tag);
        });

        TestRunner.Run("DebugSnapshot: ResolveLogFilePath defaults to ~/.ptcg-mcp/debug and honors env override", () =>
        {
            var expectedDefault = Path.Combine("C:\\Users\\demo", ".ptcg-mcp", "debug", "bridge-snapshots.jsonl");
            TestRunner.AssertEqual(expectedDefault, DebugSnapshot.ResolveLogFilePath(null, "C:\\Users\\demo"));
            TestRunner.AssertEqual(expectedDefault, DebugSnapshot.ResolveLogFilePath("   ", "C:\\Users\\demo"));
            var expectedOverride = Path.Combine("D:\\custom-debug", "bridge-snapshots.jsonl");
            TestRunner.AssertEqual(expectedOverride, DebugSnapshot.ResolveLogFilePath("  D:\\custom-debug  ", "C:\\Users\\demo"));
        });

        TestRunner.Run("DTO Contract: ActionRequest deserialization", () =>
        {
            var json = "{\"type\":\"selection\",\"groupSelections\":[{\"groupIndex\":0,\"entityIds\":[\"e1\",\"e2\"]}],\"transfers\":[{\"entityId\":\"e3\",\"targetEntityId\":\"e4\"}],\"damage\":[{\"entityId\":\"e5\",\"newDamageCounters\":3}],\"auto\":false}";
            var req = JsonConvert.DeserializeObject<ActionRequest>(json)!;
            TestRunner.AssertEqual("selection", req.type);
            TestRunner.AssertEqual(1, req.groupSelections!.Count);
            TestRunner.AssertEqual(2, req.groupSelections[0].entityIds!.Count);
            TestRunner.AssertEqual("e3", req.transfers![0].entityId);
            TestRunner.AssertEqual(3, req.damage![0].newDamageCounters);
            TestRunner.AssertEqual(false, req.auto);
        });
    }
}
