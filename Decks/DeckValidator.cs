using MatchLogic;
using Quaxly.McpBridge.Cards;
using SharedSDKUtils;

namespace Quaxly.McpBridge.Decks;

internal static class DeckValidator
{
    internal static DeckValidationResult ValidateAndCheckOwnership(PlayerInventoryManager inv, DeckInfo deck, bool mutateDeck = true)
    {
        bool validStandard = false;
        bool validStandardIgnoreUnowned = false;
        bool validExpanded = false;
        bool validExpandedIgnoreUnowned = false;
        bool validTrainerTrials = false;
        bool validTrainerTrialsIgnoreUnowned = false;
        var missingCards = new List<MissingCardInfo>();
        var validationErrors = new List<string>();

        var ownedProvider = inv.OwnedCardQuantityProvider;
        if (ownedProvider is not null && deck.cards is not null)
        {
            foreach (var kv in deck.cards)
            {
                var row = CardInfoService.TryGetCardRow(kv.Key);
                if (row?.IsBasicEnergy() == true) continue;

                int owned = 0;
                try
                {
                    owned = ownedProvider.GetOwnedQuantityForCardOrZero(kv.Key);
                }
                catch
                {
                    owned = 0;
                }

                if (owned < kv.Value)
                {
                    missingCards.Add(new MissingCardInfo
                    {
                        cardId = kv.Key,
                        name = CardInfoService.GetCardNameBySourceId(kv.Key),
                        needed = kv.Value,
                        owned = owned
                    });
                }
            }
        }

        var dvm = DeckValidationManager.instance;
        if (dvm is not null)
        {
            try
            {
                validStandard = dvm.ValidateDeck(deck, GameMode.Standard, out var validPkg);
                if (mutateDeck) deck.valid = validStandard;
                if (validPkg.entries is not null)
                {
                    foreach (var entry in validPkg.entries)
                    {
                        validationErrors.Add(entry.ToString());
                    }
                }
            }
            catch (Exception ex)
            {
                validationErrors.Add($"Validation error: {ex.Message}");
            }

            try
            {
                validStandardIgnoreUnowned = dvm.ValidateDeckIgnoreUnowned(deck, GameMode.Standard, out _);
            }
            catch
            {
                validStandardIgnoreUnowned = validStandard;
            }

            try
            {
                validExpanded = dvm.ValidateDeck(deck, GameMode.Expanded, out _);
                if (mutateDeck) deck.validExpanded = validExpanded;
            }
            catch
            {
                validExpanded = false;
            }

            try
            {
                validExpandedIgnoreUnowned = dvm.ValidateDeckIgnoreUnowned(deck, GameMode.Expanded, out _);
            }
            catch
            {
                validExpandedIgnoreUnowned = validExpanded;
            }

            try
            {
                validTrainerTrials = dvm.ValidateDeck(deck, GameMode.TrainerTrials, out _);
            }
            catch
            {
                validTrainerTrials = false;
            }

            try
            {
                validTrainerTrialsIgnoreUnowned = dvm.ValidateDeckIgnoreUnowned(deck, GameMode.TrainerTrials, out _);
            }
            catch
            {
                validTrainerTrialsIgnoreUnowned = validTrainerTrials;
            }
        }
        else
        {
            validationErrors.Add("DeckValidationManager is not initialized for full validation.");
            validStandard = deck.size == 60 && missingCards.Count == 0;
            validStandardIgnoreUnowned = deck.size == 60;
        }

        var validRule = new List<string>();
        if (validStandard) validRule.Add("std");
        if (validExpanded) validRule.Add("exp");
        if (validTrainerTrials) validRule.Add("tt");

        var friendMatch = new List<string>();
        if (validStandardIgnoreUnowned) friendMatch.Add("std");
        if (validExpandedIgnoreUnowned) friendMatch.Add("exp");

        var playableModes = new PlayableModes
        {
            validRule = validRule,
            friendMatch = friendMatch,
            testDeck = validStandardIgnoreUnowned || validExpandedIgnoreUnowned || validTrainerTrialsIgnoreUnowned || deck.size == 60
        };

        return new DeckValidationResult
        {
            ValidStandard = validStandard,
            ValidExpanded = validExpanded,
            ValidTrainerTrials = validTrainerTrials,
            ValidIgnoreUnowned = validStandardIgnoreUnowned,
            PlayableModes = playableModes,
            MissingCards = missingCards,
            ValidationErrors = validationErrors
        };
    }
}
