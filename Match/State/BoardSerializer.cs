using MatchLogic;
using Quaxly.McpBridge.Cards;
using Quaxly.McpBridge.Diagnostics;
using Quaxly.McpBridge.Match.Lifecycle;
using Quaxly.McpBridge.Match.Selection;
using RainierClientSDK;

namespace Quaxly.McpBridge.Match.State;

internal static class BoardSerializer
{
    public static PollPayload BuildPollPayload()
    {
        var mm = ClientContext.SafeGetMatchManager();
        var match = mm?.currentMatch;
        var board = GameReflect.GetBoardState(match);
        if (mm is null || match is null || board is null)
        {
            return new PollPayload
            {
                inMatch = false,
                inMatchQueue = ClientContext.SafeGetInMatchQueue(),
                debugMarkCount = DebugSnapshot.HotkeyMarkCount
            };
        }

        BattleLogTracker.EnsureMatch(match.matchID);
        var activeOp = SelectionTracker.Current;
        var activeSelection = GameReflect.GetSelectionRequest(activeOp);
        bool hasSelection = activeSelection is not null || SelectionTracker.IsMulliganOpen;
        string? selectionId = activeSelection?.selectionID ?? (SelectionTracker.IsMulliganOpen ? SelectionTracker.MulliganSelectionId : null);
        bool setupReady = (mm.IsSetupPhase && BattleLogTracker.CurrentTurn >= 1) ||
                          (mm.IsSetupPhase && !match.canEndTurn && GameReflect.IsEndTurnPressed(mm));

        return new PollPayload
        {
            inMatch = true,
            inMatchQueue = ClientContext.SafeGetInMatchQueue(),
            matchId = match.matchID,
            gameOver = match.gameOver || board.isGameOver,
            isMyTurn = mm.IsMyTurn,
            isSetupPhase = mm.IsSetupPhase,
            setupReady = setupReady,
            canPerformNewActions = mm.CanPerformNewActions,
            isOperationProcessing = mm.IsOperationProcessing,
            canEndTurn = match.canEndTurn,
            turnNumber = BattleLogTracker.CurrentTurn,
            latestEventSeq = BattleLogTracker.LatestSeq,
            hasSelection = hasSelection,
            selectionId = selectionId,
            debugMarkCount = DebugSnapshot.HotkeyMarkCount
        };
    }

    public static BoardStatePayload BuildStatePayload(int? sinceEventSeq = null, bool includeSelfEvents = false)
    {
        var mm = ClientContext.SafeGetMatchManager();
        var match = mm?.currentMatch;
        var board = GameReflect.GetBoardState(match);
        if (mm is null || match is null || board is null)
        {
            return new BoardStatePayload { inMatch = false };
        }

        BattleLogTracker.EnsureMatch(match.matchID);

        var stateInfo = new StateInformation { isGameActive = true };
        var isP1 = match.isPlayer1;
        var selfActive = isP1 ? board.p1Active : board.p2Active;
        var oppActive = isP1 ? board.p2Active : board.p1Active;
        var selfBench = isP1 ? board.p1Bench : board.p2Bench;
        var oppBench = isP1 ? board.p2Bench : board.p1Bench;
        var selfHand = isP1 ? board.p1Hand : board.p2Hand;
        var oppHand = isP1 ? board.p2Hand : board.p1Hand;
        var selfDeck = isP1 ? board.p1Deck : board.p2Deck;
        var oppDeck = isP1 ? board.p2Deck : board.p1Deck;
        var selfDiscard = isP1 ? board.p1Discard : board.p2Discard;
        var oppDiscard = isP1 ? board.p2Discard : board.p1Discard;
        var selfLost = isP1 ? board.p1LostZone : board.p2LostZone;
        var oppLost = isP1 ? board.p2LostZone : board.p1LostZone;
        var selfPrizes = isP1 ? board.p1Prize : board.p2Prize;
        var oppPrizes = isP1 ? board.p2Prize : board.p1Prize;

        var selfPlayerEntity = isP1 ? board.player1 : board.player2;
        var oppPlayerEntity = isP1 ? board.player2 : board.player1;

        var activeOp = SelectionTracker.Current;
        var activeSelection = GameReflect.GetSelectionRequest(activeOp);
        var matchId = match.matchID;

        List<string>? compactEvents = sinceEventSeq.HasValue
            ? BattleLogTracker.GetCompactEventsSince(sinceEventSeq.Value, includeSelfEvents)
            : null;

        var selfEffects = EntityHelper.SerializeEntityEffects(
            board,
            selfPlayerEntity,
            stateInfo,
            match.myPlayerInfo?.posStatusEffects,
            match.myPlayerInfo?.negsStatusEffects);
        var oppEffects = EntityHelper.SerializeEntityEffects(
            board,
            oppPlayerEntity,
            stateInfo,
            match.opPlayerInfo?.posStatusEffects,
            match.opPlayerInfo?.negsStatusEffects);

        var benchLimitSelf = match.myPlayerInfo?.benchLimit ?? 5;
        var supporterLimit = match.myPlayerInfo?.supporterLimit ?? 1;
        var energyLimit = match.myPlayerInfo?.energyLimit ?? 1;
        var benchLimitOpp = match.opPlayerInfo?.benchLimit ?? 5;
        var selfBenchList = (selfBench ?? new List<CardEntity>()).Select(p => PokemonSerializer.SerializePokemon(p, board, stateInfo, matchId, true, false, mm)).ToList();
        var oppBenchList = (oppBench ?? new List<CardEntity>()).Select(p => PokemonSerializer.SerializePokemon(p, board, stateInfo, matchId, false, false, mm)).ToList();
        bool isOver = match.gameOver || board.isGameOver;

        return new BoardStatePayload
        {
            inMatch = true,
            matchId = matchId,
            isMyTurn = mm.IsMyTurn,
            isSetupPhase = mm.IsSetupPhase ? (bool?)true : null,
            turnNumber = BattleLogTracker.CurrentTurn,
            latestEventSeq = BattleLogTracker.LatestSeq,
            newEvents = compactEvents,
            gameOver = isOver ? (bool?)true : null,
            winner = isOver ? (int?)match.winner : null,
            stadium = board.stadium is not null ? SerializeCardBrief(board.stadium, matchId) : null,
            self = new PlayerBoardPayload
            {
                benchLimit = benchLimitSelf != 5 ? (int?)benchLimitSelf : null,
                supporterLimit = supporterLimit != 1 ? (int?)supporterLimit : null,
                energyLimit = energyLimit != 1 ? (int?)energyLimit : null,
                playerEffects = selfEffects.Count > 0 ? selfEffects : null,
                active = selfActive is not null ? PokemonSerializer.SerializePokemon(selfActive, board, stateInfo, matchId, true, true, mm) : null,
                bench = selfBenchList.Count > 0 ? selfBenchList : null,
                hand = (selfHand ?? new List<CardEntity>()).Select(c => SerializeCardDetailed(c, matchId)).ToList(),
                deckCount = selfDeck?.Count ?? 0,
                prizesRemaining = selfPrizes?.Count ?? 0,
                discard = AggregateCardCounts(selfDiscard),
                lostZone = AggregateCardCounts(selfLost)
            },
            opponent = new PlayerBoardPayload
            {
                benchLimit = benchLimitOpp != 5 ? (int?)benchLimitOpp : null,
                playerEffects = oppEffects.Count > 0 ? oppEffects : null,
                active = oppActive is not null ? PokemonSerializer.SerializePokemon(oppActive, board, stateInfo, matchId, false, true, mm) : null,
                bench = oppBenchList.Count > 0 ? oppBenchList : null,
                handCount = oppHand?.Count ?? 0,
                deckCount = oppDeck?.Count ?? 0,
                prizesRemaining = oppPrizes?.Count ?? 0,
                discard = AggregateCardCounts(oppDiscard),
                lostZone = AggregateCardCounts(oppLost)
            },
            pendingSelection = activeSelection is not null
                ? SelectionSerializer.SerializeSelection(activeSelection, board, activeOp, matchId, stateInfo)
                : (SelectionTracker.IsMulliganOpen ? SelectionSerializer.SerializeMulliganConfirm() : null)
        };
    }

    private static Dictionary<string, int>? AggregateCardCounts(List<CardEntity>? cards)
    {
        if (cards is null || cards.Count == 0) return null;
        var dict = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var c in cards)
        {
            var name = !string.IsNullOrWhiteSpace(c.cardName) ? c.cardName : c.cardSourceID;
            dict[name] = dict.TryGetValue(name, out var cur) ? cur + 1 : 1;
        }
        return dict;
    }

    private static string SerializeCardDetailed(CardEntity ce, string matchId)
    {
        bool isPokemon = ce.cardSource?.cardFormat == CardFormat.Pokemon ||
                         (ce.cardSource?.cardStage is CardStage st && st != CardStage.NONE) ||
                         CardInfoService.TryGetCardRow(ce.cardSourceID)?.IsPokemonCard() == true;
        var shortId = ShortIdRegistry.ToEntityShortId(matchId, ce.entityID);
        var name = !string.IsNullOrWhiteSpace(ce.cardName) ? ce.cardName : ce.cardSourceID;
        return isPokemon && !string.IsNullOrWhiteSpace(ce.cardSourceID)
            ? $"{shortId}:{name} [{ce.cardSourceID}]"
            : $"{shortId}:{name}";
    }

    private static CardBrief SerializeCardBrief(CardEntity ce, string matchId) => new()
    {
        entityId = ShortIdRegistry.ToEntityShortId(matchId, ce.entityID),
        cardSourceId = ce.cardSourceID,
        cardName = ce.cardName
    };
}
