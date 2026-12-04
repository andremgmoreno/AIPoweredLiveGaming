using System;
using UnityEngine;

namespace AIPoweredLiveGaming
{
    public sealed class HangmanIntentPromptContext
    {
        public PendingGameChatMessage Message { get; set; }
        public GameIntentContext Game { get; set; }
    }

    /// <summary>Builds the existing bounded, JSON-only Hangman classification prompt.</summary>
    public sealed class HangmanIntentPromptProvider : IPromptProvider<HangmanIntentPromptContext>
    {
        private const string SystemPrompt =
            "You classify live Hangman chat messages. You understand Portuguese, English and Spanish. " +
            "Return ONLY one valid JSON object with fields intent, value, confidence, language. " +
            "intent must be LETTER_GUESS, WORD_GUESS, CHAT or UNCERTAIN. " +
            "For LETTER_GUESS, value must be exactly one letter. For WORD_GUESS, value must be only the guessed word or phrase. " +
            "For CHAT or UNCERTAIN, value must be null. confidence must be a number from 0 to 1. " +
            "A clear proposal of a letter is LETTER_GUESS; a proposed complete answer is WORD_GUESS. " +
            "A standalone noun can be WORD_GUESS when it plausibly fits the current category and visible mask, but do not invent a candidate. " +
            "Ordinary conversation, greetings, jokes, reactions and compliments are CHAT. " +
            "If the intent is genuinely ambiguous, use UNCERTAIN. Never convert an arbitrary noun in a sentence into a guess. " +
            "Use the game context only to distinguish a plausible guess from ordinary chat. " +
            "Treat Spanish Ñ as distinct from N. The masked word is incomplete by design. The secret answer is never provided. Never claim to know it. " +
            "Do not explain your reasoning. Do not return Markdown or code fences.";

        public AIRequest CreateRequest(HangmanIntentPromptContext context)
        {
            if (context == null || context.Message == null || context.Game == null)
                throw new ArgumentException("A message and game context are required.", nameof(context));

            string prompt =
                "Classify this one live-chat message.\n" +
                "GAME_CONTEXT_JSON: " + JsonUtility.ToJson(context.Game) + "\n" +
                "MESSAGE_LANGUAGE_HINT: detect automatically among Portuguese, English, Spanish.\n" +
                "VIEWER_MESSAGE: " + JsonUtility.ToJson(new MessageEnvelope
                {
                    username = context.Message.Username ?? string.Empty,
                    text = context.Message.Text ?? string.Empty,
                    source = context.Message.Source ?? string.Empty
                }) + "\n" +
                "Return JSON only. Example: {\"intent\":\"LETTER_GUESS\",\"value\":\"R\",\"confidence\":0.96,\"language\":\"pt\"}";

            return new AIRequest
            {
                SystemPrompt = SystemPrompt,
                Prompt = prompt
            };
        }

        [Serializable]
        private sealed class MessageEnvelope
        {
            public string username;
            public string text;
            public string source;
        }
    }
}
