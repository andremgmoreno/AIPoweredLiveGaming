namespace AIPoweredLiveGaming
{
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

/// <summary>
/// Deterministic first-pass classifier for AI-Powered Live Gaming Hangman chat.
/// It deliberately prefers safe, explicit patterns over guessing intent.
/// No Unity dependencies and no LLM calls.
/// </summary>
public static class GameIntentRuleEngine
{
    public enum Intent { LetterGuess, WordGuess, Chat, Uncertain }
    public enum Language { Portuguese, English, Spanish, Unknown }

    [Serializable]
    public sealed class Result
    {
        public Intent intent;
        public string value;
        public float confidence;
        public Language language;
        public bool requiresLlm;
        public string matchedRule;

        public override string ToString()
        {
            return $"intent={intent}, value={(value ?? "<null>")}, confidence={confidence:0.00}, " +
                   $"language={language}, requiresLlm={requiresLlm}, rule={matchedRule}";
        }
    }

    private sealed class Rule
    {
        public readonly Regex regex;
        public readonly Intent intent;
        public readonly int captureGroup;
        public readonly string name;
        public readonly Language language;

        public Rule(string pattern, Intent intent, int captureGroup, string name, Language language)
        {
            regex = new Regex(pattern, RegexOptions.IgnoreCase |
                RegexOptions.CultureInvariant | RegexOptions.Compiled);
            this.intent = intent;
            this.captureGroup = captureGroup;
            this.name = name;
            this.language = language;
        }
    }

    private const string LETTER = @"([a-zñ])";
    private const string END = @"\b";

    // Keep these patterns conservative: a random letter inside a sentence
    // must never become a move. The letter must be attached to a clear cue.
    private static readonly Rule[] LetterRules =
    {
        new Rule(@"^\s*([a-zñ])\s*[!?.:,;]*\s*$",
            Intent.LetterGuess, 1, "single-letter", Language.Unknown),

        // ---------------- PORTUGUESE: explicit letter references ----------------
        new Rule(@"\b(?:a\s+)?letra\s+(?:e\s+)?([a-zñ])\b",
            Intent.LetterGuess, 1, "pt-explicit-letter", Language.Portuguese),
        new Rule(@"\b(?:tem|existe|aparece|sai|contem)\s+(?:(?:a\s+letra|o|a|no|na)\s+)?([a-zñ])\b(?!\s+[a-zñ])",
            Intent.LetterGuess, 1, "pt-existence-letter", Language.Portuguese),
        new Rule(@"\b(?:tem|existe|aparece|contem)\s+(?:um|uma)\s+([a-zñ])\b(?!\s+[a-zñ])",
            Intent.LetterGuess, 1, "pt-indefinite-letter", Language.Portuguese),
        new Rule(@"\b(?:acho|penso)\s+que\s+(?:tem|existe|aparece|contem)\s+(?:a\s+letra\s+)?([a-zñ])\b(?!\s+[a-zñ])",
            Intent.LetterGuess, 1, "pt-think-exists-letter", Language.Portuguese),
        new Rule(@"\b(?:acho|penso)\s+que\s+(?:tem|existe|aparece|contem)\s+(?:um|uma)\s+([a-zñ])\b(?!\s+[a-zñ])",
            Intent.LetterGuess, 1, "pt-think-indefinite-letter", Language.Portuguese),
        new Rule(@"\b(?:ser[aá]\s+que\s+tem|ser[aá]\s+que\s+existe)\s+(?:a\s+letra\s+)?([a-zñ])\b(?!\s+[a-zñ])",
            Intent.LetterGuess, 1, "pt-question-letter", Language.Portuguese),
        new Rule(@"\b(?:ser[aá]\s+que\s+tem|ser[aá]\s+que\s+existe)\s+(?:um|uma)\s+([a-zñ])\b(?!\s+[a-zñ])",
            Intent.LetterGuess, 1, "pt-question-indefinite-letter", Language.Portuguese),
        new Rule(@"\b(?:chuto|escolho|escolheria|vou\s+de|vai\s+de|vamos\s+de|fico\s+com|vou\s+com|minha\s+letra\s+[eé])\s+(?:a\s+letra\s+)?([a-zñ])\b(?!\s+[a-zñ])",
            Intent.LetterGuess, 1, "pt-choice-letter", Language.Portuguese),
        new Rule(@"\b(?:meu\s+chute|meu\s+palpite|minha\s+tentativa)\s+[eé]\s+(?:a\s+letra\s+)?([a-zñ])\b(?!\s+[a-zñ])",
            Intent.LetterGuess, 1, "pt-my-guess-letter", Language.Portuguese),
        new Rule(@"\b(?:chuto|apostaria|vou\s+apostar|aposto)\s+(?:no|na|em|na\s+letra)\s+([a-zñ])\b(?!\s+[a-zñ])",
            Intent.LetterGuess, 1, "pt-preposition-letter", Language.Portuguese),
        new Rule(@"\b(?:eu\s+iria\s+de|eu\s+escolheria|eu\s+tentaria|eu\s+colocaria|eu\s+marcaria|vamos\s+tentar)\s+(?:(?:a\s+letra|o|a)\s+)?([a-zñ])\b(?!\s+[a-zñ])",
            Intent.LetterGuess, 1, "pt-colloquial-choice-letter", Language.Portuguese),
        new Rule(@"\b(?:coloca|coloque|marca|marque|tenta|tente|testa|teste|joga|jogue|manda|mande)\s+(?:(?:a\s+letra|um|uma|o|a)\s+)?([a-zñ])\b(?!\s+[a-zñ])",
            Intent.LetterGuess, 1, "pt-imperative-letter", Language.Portuguese),
        new Rule(@"\b(?:pode\s+ser|talvez\s+seja|deve\s+ter)\s+(?:a\s+letra\s+)?([a-zñ])\b(?!\s+[a-zñ])",
            Intent.LetterGuess, 1, "pt-possibility-letter", Language.Portuguese),
        new Rule(@"\b(?:tem|existe)\s+(?:a\s+letra\s+)?([a-zñ])\s+(?:nessa|na)\s+palavra\b",
            Intent.LetterGuess, 1, "pt-word-contains-letter", Language.Portuguese),
        new Rule(@"\b(?:a\s+palavra\s+tem|a\s+palavra\s+contem)\s+(?:a\s+letra\s+)?([a-zñ])\b(?!\s+[a-zñ])",
            Intent.LetterGuess, 1, "pt-word-has-letter", Language.Portuguese),

        // ---------------- ENGLISH: explicit letter references ----------------
        new Rule(@"\b(?:the\s+)?letter\s+(?:is\s+)?([a-zñ])\b",
            Intent.LetterGuess, 1, "en-explicit-letter", Language.English),
        new Rule(@"\b(?:there\s+is|there's|is\s+there)\s+an?\s+([a-zñ])\b(?!\s+[a-zñ])",
            Intent.LetterGuess, 1, "en-existence-letter", Language.English),
        new Rule(@"\b(?:does\s+it\s+have|does\s+the\s+word\s+have|the\s+word\s+has|it\s+has)\s+(?:the\s+)?letter\s+([a-zñ])\b",
            Intent.LetterGuess, 1, "en-explicit-existence-letter", Language.English),
        new Rule(@"\b(?:does\s+the\s+word\s+have|the\s+word\s+has|it\s+has)\s+an?\s+([a-zñ])\b(?!\s+[a-zñ])",
            Intent.LetterGuess, 1, "en-article-existence-letter", Language.English),
        new Rule(@"\b(?:I\s+think|I\s+believe|I\s+bet)\s+(?:there\s+is|there's)\s+an?\s+([a-zñ])\b(?!\s+[a-zñ])",
            Intent.LetterGuess, 1, "en-think-letter", Language.English),
        new Rule(@"\b(?:I\s+think|I\s+believe|I\s+bet)\s+(?:it\s+has|the\s+word\s+has)\s+(?:the\s+)?letter\s+([a-zñ])\b",
            Intent.LetterGuess, 1, "en-think-explicit-letter", Language.English),
        new Rule(@"\b(?:I\s+think|I\s+believe|I\s+bet)\s+(?:it\s+has|the\s+word\s+has)\s+an?\s+([a-zñ])\b(?!\s+[a-zñ])",
            Intent.LetterGuess, 1, "en-think-article-letter", Language.English),
        new Rule(@"\b(?:I\s+choose|I\s+pick|I'?ll\s+choose|I'?ll\s+pick|I'?ll\s+go\s+with|I'?m\s+going\s+with|I\s+would\s+pick|I\s+would\s+choose|let'?s\s+try|let'?s\s+go\s+with|we\s+should\s+try|go\s+with|my\s+letter\s+is|my\s+guess\s+is)\s+(?:(?:the\s+letter)\s+)?([a-zñ])\b(?!\s+[a-zñ])",
            Intent.LetterGuess, 1, "en-choice-letter", Language.English),
        new Rule(@"\b(?:I\s+choose|I\s+pick|I'?ll\s+choose|I'?ll\s+pick|I'?ll\s+go\s+with|I'?m\s+going\s+with|I\s+would\s+pick|I\s+would\s+choose)\s+an?\s+([a-zñ])\b(?!\s+[a-zñ])",
            Intent.LetterGuess, 1, "en-choice-article-letter", Language.English),
        new Rule(@"\b(?:try|test|pick|choose|use|put|enter|guess)\s+(?:the\s+letter\s+)?([a-zñ])\b(?!\s+[a-zñ])",
            Intent.LetterGuess, 1, "en-imperative-letter", Language.English),
        new Rule(@"\b(?:maybe|perhaps|possibly)\s+(?:there\s+is|there's)\s+an?\s+([a-zñ])\b(?!\s+[a-zñ])",
            Intent.LetterGuess, 1, "en-possibility-letter", Language.English),
        new Rule(@"\b(?:the\s+word\s+contains|the\s+word\s+has|contains)\s+(?:the\s+letter\s+)?([a-zñ])\b(?!\s+[a-zñ])",
            Intent.LetterGuess, 1, "en-word-contains-letter", Language.English),
        new Rule(@"\b(?:the\s+word\s+contains|the\s+word\s+has|contains)\s+an?\s+([a-zñ])\b(?!\s+[a-zñ])",
            Intent.LetterGuess, 1, "en-word-contains-article-letter", Language.English),
        new Rule(@"\b(?:my\s+letter|letter)\s*[:=-]\s*([a-zñ])\b",
            Intent.LetterGuess, 1, "en-labelled-letter", Language.English),

        // ---------------- SPANISH: explicit letter references ----------------
        new Rule(@"\b(?:la\s+)?letra\s+(?:es\s+)?([a-zñ])\b",
            Intent.LetterGuess, 1, "es-explicit-letter", Language.Spanish),
        new Rule(@"\b(?:hay|tiene|contiene|aparece|sale)\s+(?:(?:la\s+letra|la|el)\s+)?([a-zñ])\b",
            Intent.LetterGuess, 1, "es-existence-letter", Language.Spanish),
        new Rule(@"\b(?:hay|tiene|contiene|aparece)\s+(?:una?\s+)?([a-zñ])\b",
            Intent.LetterGuess, 1, "es-indefinite-letter", Language.Spanish),
        new Rule(@"\b(?:creo|pienso)\s+que\s+(?:hay|tiene|contiene|aparece)\s+(?:la\s+letra\s+)?([a-zñ])\b",
            Intent.LetterGuess, 1, "es-think-letter", Language.Spanish),
        new Rule(@"\b(?:creo|pienso)\s+que\s+(?:hay|tiene|contiene)\s+(?:una?\s+)?([a-zñ])\b",
            Intent.LetterGuess, 1, "es-think-indefinite-letter", Language.Spanish),
        new Rule(@"\b(?:elijo|escojo|voy\s+con|vamos\s+con|me\s+quedo\s+con|mi\s+letra\s+es|mi\s+apuesta\s+es|yo\s+elegiria|yo\s+escogeria|yo\s+probaria|vamos\s+a\s+probar)\s+(?:(?:la\s+letra|la|el)\s+)?([a-zñ])\b",
            Intent.LetterGuess, 1, "es-choice-letter", Language.Spanish),
        new Rule(@"\b(?:prueba|probaria|intenta|intentar[ií]a|pon|poner|marca|marcar[ií]a|elige|escoge)\s+(?:la\s+letra\s+)?([a-zñ])\b",
            Intent.LetterGuess, 1, "es-imperative-letter", Language.Spanish),
        new Rule(@"\b(?:quiz[aá]s|tal vez|puede que)\s+(?:hay|haya|tenga)\s+(?:una?\s+)?([a-zñ])\b",
            Intent.LetterGuess, 1, "es-possibility-letter", Language.Spanish),
        new Rule(@"\b(?:la\s+palabra\s+contiene|la\s+palabra\s+tiene)\s+(?:la\s+letra\s+)?([a-zñ])\b",
            Intent.LetterGuess, 1, "es-word-contains-letter", Language.Spanish),
        new Rule(@"\b(?:mi\s+letra|letra)\s*[:=-]\s*([a-zñ])\b",
            Intent.LetterGuess, 1, "es-labelled-letter", Language.Spanish)
    };

    // Explicit phrases for full-word guesses. We intentionally do NOT treat
    // every "it is..." / "é..." as a guess; it must contain a guessing cue.
    private static readonly Rule[] WordRules =
    {
        // ---------------- PORTUGUESE: full word / phrase guesses ----------------
        new Rule(@"\b(?:a\s+palavra\s+[eé]|palavra\s+[eé]|a\s+resposta\s+[eé]|resposta\s+[eé]|o\s+meu\s+chute\s+[eé]|meu\s+chute\s+[eé]|meu\s+palpite\s+[eé]|meu\s+palpite\s+[eé]\s+que)\s+(.+?)\s*[!?.,;:]*\s*$",
            Intent.WordGuess, 1, "pt-explicit-word-guess", Language.Portuguese),
        new Rule(@"\b(?:(?:eu\s+)?acho|penso|creio|acredito)\s+que\s+(?:(?:a\s+resposta|a\s+palavra)\s+[eé]\s+|(?:e|seja)\s+(?:um|uma|o|a)\s+)(.+?)\s*[!?.,;:]*\s*$",
            Intent.WordGuess, 1, "pt-think-word-guess", Language.Portuguese),
        new Rule(@"\b(?:ser[aá]\s+que\s+(?:(?:a\s+resposta\s+[eé])|(?:[eé]\s+(?:um|uma|o|a))))\s+(.+?)\s*[!?.,;:]*\s*$",
            Intent.WordGuess, 1, "pt-question-word-guess", Language.Portuguese),
        new Rule(@"\b(?:chuto|apostaria|aposto|vou\s+apostar|meu\s+voto\s+[eé])\s+(?:em\s+)?(.+?)\s*[!?.,;:]*\s*$",
            Intent.WordGuess, 1, "pt-action-word-guess", Language.Portuguese),
        new Rule(@"\b(?:eu\s+)?(?:apostaria|apostei|vou\s+de|fico\s+com|escolho|escolheria)\s+(.+?)\s*[!?.,;:]*\s*$",
            Intent.WordGuess, 1, "pt-choice-word-guess", Language.Portuguese),
                new Rule(@"\b(?:pode\s+ser|deve\s+ser|talvez\s+seja)\s+(?:(?:a\s+palavra)\s+[eé]\s+|(?:um|uma|o|a)\s+)(.+?)\s*[!?.,;:]*\s*$",
            Intent.WordGuess, 1, "pt-possible-word-guess", Language.Portuguese),
        new Rule(@"\b(?:pra\s+mim|para\s+mim)\s+[eé]\s+(?:(?:a\s+palavra)\s+[eé]\s+|(?:um|uma|o|a)\s+)(.+?)\s*[!?.,;:]*\s*$",
            Intent.WordGuess, 1, "pt-personal-opinion-word-guess", Language.Portuguese),
        new Rule(@"\b(?:tenho\s+certeza\s+que\s+[eé]|eu\s+diria\s+que\s+[eé]|estou\s+convencido\s+de\s+que\s+[eé])\s+(?:um|uma|o|a)\s+(.+?)\s*[!?.,;:]*\s*$",
            Intent.WordGuess, 1, "pt-confident-word-guess", Language.Portuguese),
        new Rule(@"\b(?:a\s+minha\s+resposta|minha\s+resposta|meu\s+palpite|meu\s+chute)\s*[:=-]\s*(.+?)\s*[!?.,;:]*\s*$",
            Intent.WordGuess, 1, "pt-labelled-word-guess", Language.Portuguese),

        // ---------------- ENGLISH: full word / phrase guesses ----------------
        new Rule(@"\b(?:the\s+word\s+is|the\s+answer\s+is|my\s+answer\s+is|my\s+guess\s+is|my\s+guess\s+would\s+be|the\s+solution\s+is|the\s+correct\s+word\s+is)\s+(.+?)\s*[!?.,;:]*\s*$",
            Intent.WordGuess, 1, "en-explicit-word-guess", Language.English),
        new Rule(@"\b(?:I\s+think|I\s+believe|I\s+guess|I\s+reckon|I\s+suspect|I\s+would\s+say|I\s+would\s+guess)\s+(?:the\s+word\s+is\s+|the\s+answer\s+is\s+|it'?s\s+(?:a|an|the)\s+|it\s+is\s+(?:a|an|the)\s+|its\s+(?:a|an|the)\s+)(.+?)\s*[!?.,;:]*\s*$",
            Intent.WordGuess, 1, "en-think-word-guess", Language.English),
        new Rule(@"\b(?:could\s+it\s+be|might\s+it\s+be|is\s+it|would\s+it\s+be|maybe\s+it'?s|perhaps\s+it'?s|it\s+must\s+be)\s+(?:a|an|the)\s+(.+?)\s*[!?.,;:]*\s*$",
            Intent.WordGuess, 1, "en-question-word-guess", Language.English),
        new Rule(@"\b(?:I'?ll\s+guess|I\s+guess|I'?m\s+going\s+with|I\s+go\s+with|I\s+bet\s+on|I\s+would\s+go\s+with|I\s+would\s+say|I'?d\s+say)\s+(.+?)\s*[!?.,;:]*\s*$",
            Intent.WordGuess, 1, "en-action-word-guess", Language.English),
        new Rule(@"\b(?:my\s+answer|my\s+guess|answer|guess)\s*[:=-]\s*(.+?)\s*[!?.,;:]*\s*$",
            Intent.WordGuess, 1, "en-labelled-word-guess", Language.English),

        // ---------------- SPANISH: full word / phrase guesses ----------------
        new Rule(@"\b(?:la\s+palabra\s+es|la\s+respuesta\s+es|mi\s+respuesta\s+es|mi\s+palabra\s+es|mi\s+apuesta\s+es|la\s+soluci[oó]n\s+es)\s+(.+?)\s*[!?.,;:]*\s*$",
            Intent.WordGuess, 1, "es-explicit-word-guess", Language.Spanish),
        new Rule(@"\b(?:creo|pienso|supongo|imagino|diria)\s+que\s+(?:podria\s+ser\s+(?:un|una|el|la)\s+|la\s+palabra\s+es\s+|la\s+respuesta\s+es\s+|es\s+(?:un|una|el|la)\s+)(.+?)\s*[!?.,;:]*\s*$",
            Intent.WordGuess, 1, "es-think-word-guess", Language.Spanish),
        new Rule(@"\b(?:podr[ií]a\s+ser|puede\s+ser|quiz[aá]s\s+sea|tal\s+vez\s+sea|ser[aá])\s+(?:un|una|el|la)\s+(.+?)\s*[!?.,;:]*\s*$",
            Intent.WordGuess, 1, "es-possible-word-guess", Language.Spanish),
        new Rule(@"\b(?:apuesto\s+por|voy\s+con|me\s+quedo\s+con|mi\s+apuesta\s+es|para\s+mi\s+es|yo\s+diria\s+que\s+es|estoy\s+seguro\s+de\s+que\s+es|estoy\s+segura\s+de\s+que\s+es)\s+(?:(?:un|una|el|la)\s+)?(.+?)\s*[!?.,;:]*\s*$",
            Intent.WordGuess, 1, "es-action-word-guess", Language.Spanish),
        new Rule(@"\b(?:mi\s+respuesta|mi\s+palabra|mi\s+apuesta|respuesta|palabra)\s*[:=-]\s*(.+?)\s*[!?.,;:]*\s*$",
            Intent.WordGuess, 1, "es-labelled-word-guess", Language.Spanish),
    };

    // Common reactions/greetings are safe CHAT outcomes even when they are a
    // single token. This reduces unnecessary LLM calls for typical live chat.
    private static readonly HashSet<string> ChatOnlyTokens =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            // Portuguese
            "oi", "ola", "eai", "iae", "salve", "opa", "bomdia", "boatarde", "boanoite", "oie", "eae", "fala", "falou", "tchau", "adeus",
            "kk", "kkk", "kkkk", "kkkkk", "kkkkkk", "kkkkkkk", "haha", "hahaha", "hahahaha", "rs", "rsrs", "rsrsrs", "hehe", "hehehe",
            
            "valeu", "obrigado", "obrigada",
            "obg", "vlw", "tmj", "amem", 
            "kkkkkkkk", "socorro", "caraca", "nossa", "eita", "ufa", "aff", "pqp", "mds", "mano", "miga", "amg",
            // English
            "hi", "hello", "hey", "heya", "hiya", "yo", "sup", "howdy", "bye", "goodbye", "lol", "lmao", "rofl", "haha", "hahaha", "hehe", "hehehe",
            "wow", "omg", "gg", "wp", "bruh", "huh", "yikes",
            "thanks", "thankyou", "thankyouverymuch", "thx", "ty", "tysm", "cheers", "ok", "okay",
            "welcome", "letsgo", 
            // Spanish
            "hola", "buenas", "buenosdias", "holi", "holaaa", "buenastardes", "buenasnoches", "holi", "holaa", "adios", "hastaluego",
            "jaja", "jajaja", "jajajaja", "jeje", "jejeje", "gracias", "saludos",
            
            "buenas"
        };

    private static readonly Regex SingleTokenRegex = new Regex(
        @"^[\p{L}\p{M}]+$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex ChatReactionRegex = new Regex(
        @"^(?:[😂🤣❤️❤😍🔥👏👍🙏💀😭]+|[!?.,*_~\-]+|(?:ha){2,}|(?:ja){2,}|(?:kk){2,}|(?:rs){2,})$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private sealed class ChatHeuristic
    {
        public readonly Regex regex;
        public readonly string name;

        public ChatHeuristic(string pattern, string name)
        {
            regex = new Regex(pattern, RegexOptions.Compiled |
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            this.name = name;
        }
    }

    // Conservative phrase-level social heuristics. These are deliberately
    // topic/structure based; isolated words are not treated as CHAT here.
    private static readonly ChatHeuristic[] ConversationalChatHeuristics =
    {
        // Portuguese: praise, reactions, opinions about the game/robots.
        new ChatHeuristic(@"^(?:(?:eu\s+)?(?:adorei|amei|gostei|adoro|amo|curti|estou\s+adorando)\b.*|(?:muito|bem)\s+(?:bom|boa|legal|divertido|divertida|engracado|engracada|interessante)\b.*|(?:esse|este|o)\s+(?:jogo|robo|tandus|tobbie)\b.*\b(?:e|ta|esta|parece|ficou)\b.*|(?:eu\s+)?acho\s+que\s+(?:o|esse|este)\s+(?:jogo|robo|tandus|tobbie)\b.*)$", "pt-opinion-or-praise"),
        new ChatHeuristic(@"^(?:como\s+(?:funciona|jogar|faz)|onde\s+(?:fica|posso|consigo)|quando\s+(?:comeca|termina|vai)|qual\s+(?:e|a)\s+(?:a\s+)?(?:regra|objetivo|funcao)|por\s+que)\b.*$", "pt-social-question"),

        // English: praise, reactions, opinions about the game/robots.
        new ChatHeuristic(@"^(?:(?:i\s+)?(?:love|loved|like|liked|enjoy|enjoyed)\b.*|(?:this|the)\s+(?:game|robot|dog|tobbie)\b.*\b(?:is|are|looks|seems|feels)\b.*|(?:so|very|really)\s+(?:good|great|fun|funny|cool|interesting)\b.*|i\s+think\s+(?:this|the)\s+(?:game|robot|dog|tobbie)\b.*)$", "en-opinion-or-praise"),
        new ChatHeuristic(@"^(?:how\s+(?:does|do|can)|where\s+(?:is|can)|when\s+(?:does|do|will)|what\s+is\s+the\s+(?:game|goal|rule)|why)\b.*$", "en-social-question"),

        // Spanish: praise, reactions, opinions about the game/robots.
        new ChatHeuristic(@"^(?:(?:me\s+)?(?:encanta|encanto|gusta|gusto|encant[oó])\b.*|(?:este|ese|el)\s+(?:juego|robot|perro|tandus|tobbie)\b.*\b(?:es|esta|parece|se\s+ve)\b.*|(?:muy|super)\s+(?:bueno|buena|divertido|divertida|genial|interesante)\b.*|creo\s+que\s+(?:este|ese|el)\s+(?:juego|robot|perro|tandus|tobbie)\b.*)$", "es-opinion-or-praise"),
        new ChatHeuristic(@"^[¿¡]?(?:como\s+(?:funciona|jugar)|donde\s+(?:esta|puedo)|cuando\s+(?:empieza|termina)|cual\s+es\s+(?:el\s+)?(?:juego|objetivo|regla)|por\s+que)\b.*$", "es-social-question")
    };

    private static readonly Regex ExplicitGuessCueRegex = new Regex(
        @"\b(chuto|chute|palpite|aposto|apostar|acho\s+que|penso\s+que|creio\s+que|acredito\s+que|" +
        @"guess|my\s+guess|I\s+think|I\s+believe|I\s+reckon|the\s+word|the\s+answer|" +
        @"creo\s+que|pienso\s+que|mi\s+respuesta|la\s+palabra|apuesto|podria\s+ser)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex LanguagePortuguese = new Regex(
        @"\b(acho|penso|creio|acredito|palavra|resposta|letra|chuto|chute|palpite|aposto|tem|sera|voce)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex LanguageEnglish = new Regex(
        @"\b(the|letter|word|guess|think|answer|there|pick|choose|maybe|please|with)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex LanguageSpanish = new Regex(
        @"\b(creo|pienso|palabra|respuesta|letra|tiene|hay|apuesto|quizas|puede|vamos|con)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static Result Parse(string message)
    {
        string original = (message ?? string.Empty).Trim();
        if (original.Length == 0)
            return Create(Intent.Chat, null, 1f, Language.Unknown, false, "empty");

        string normalized = NormalizeForMatching(original);

        // 1. Strong deterministic letter patterns.
        Result letter = TryRules(normalized, LetterRules, original);
        if (letter != null) return letter;

        // 2. Strong deterministic complete-word patterns.
        Result word = TryRules(normalized, WordRules, original);
        if (word != null) return word;

        // 3. Clear reactions/greetings should not consume LLM time.
        string compact = CompactToken(normalized);
        if (ChatOnlyTokens.Contains(compact) || ChatReactionRegex.IsMatch(normalized))
            return Create(Intent.Chat, null, 0.99f, DetectLanguage(normalized), false, "known-chat-reaction");

        // 4. Phrase-level conversational heuristics. Keep these before the
        // unresolved-guess cue check so e.g. "I think this game is great" is
        // recognized as social, while "I think maybe..." remains uncertain.
        Result conversational = TryConversationalChatHeuristics(normalized);
        if (conversational != null) return conversational;

        // 5. Longer obvious conversational messages are already CHAT.
        // Single words are treated separately because they can be real guesses.
        string token = StripOuterPunctuation(original);
        if (SingleTokenRegex.IsMatch(token))
        {
            if (ChatOnlyTokens.Contains(compact))
                return Create(Intent.Chat, null, 0.99f, DetectLanguage(normalized), false, "known-chat-token");

            return Create(Intent.Uncertain, token, 0.45f,
                DetectLanguage(normalized), true, "single-word-ambiguous");
        }

        // 6. A guessing expression without a safely extractable candidate
        // goes to the LLM rather than being silently discarded.
        if (ExplicitGuessCueRegex.IsMatch(normalized))
            return Create(Intent.Uncertain, null, 0.40f,
                DetectLanguage(normalized), true, "guess-cue-unresolved");

        return Create(Intent.Chat, null, 0.95f,
            DetectLanguage(normalized), false, "ordinary-chat");
    }

    private static Result TryConversationalChatHeuristics(string normalized)
    {
        foreach (var heuristic in ConversationalChatHeuristics)
        {
            if (!heuristic.regex.IsMatch(normalized)) continue;

            return Create(Intent.Chat, null, 0.90f, DetectLanguage(normalized),
                false, "chat-heuristic-" + heuristic.name);
        }

        return null;
    }

    private static Result TryRules(string normalized, Rule[] rules, string original)
    {
        foreach (Rule rule in rules)
        {
            Match match = rule.regex.Match(normalized);
            if (!match.Success || rule.captureGroup >= match.Groups.Count) continue;

            string extracted = match.Groups[rule.captureGroup].Value.Trim();

            // The normalized copy is used for robust matching, but prefer the
            // original capture when the same pattern also matches it. This
            // preserves accents for natural speech and TTS pronunciation.
            Match originalMatch = rule.regex.Match(original ?? string.Empty);
            if (originalMatch.Success && rule.captureGroup < originalMatch.Groups.Count)
            {
                string originalCapture = originalMatch.Groups[rule.captureGroup].Value.Trim();
                if (!string.IsNullOrWhiteSpace(originalCapture))
                    extracted = originalCapture;
            }

            if (string.IsNullOrWhiteSpace(extracted)) continue;

            if (rule.intent == Intent.LetterGuess)
            {
                if (extracted.Length != 1 || !char.IsLetter(extracted[0])) continue;

                return Create(Intent.LetterGuess, extracted.ToUpperInvariant(), 0.99f,
                    rule.language == Language.Unknown ? DetectLanguage(normalized) : rule.language,
                    false, rule.name);
            }

            string word = CleanWordCandidate(extracted);
            if (!ContainsLetter(word) || word.Length > 60) continue;

            return Create(Intent.WordGuess, word, 0.96f, rule.language,
                false, rule.name);
        }

        return null;
    }

    private static string CleanWordCandidate(string candidate)
    {
        string value = StripOuterPunctuation(candidate.Trim());
        bool changed;

        do
        {
            changed = false;
            string[] articles =
            {
                "o ", "a ", "os ", "as ", "um ", "uma ",
                "the ", "a ", "an ",
                "el ", "la ", "los ", "las ", "un ", "una "
            };

            foreach (string article in articles)
            {
                if (!value.StartsWith(article, StringComparison.OrdinalIgnoreCase)) continue;
                value = value.Substring(article.Length).Trim();
                changed = true;
                break;
            }
        }
        while (changed);

        value = Regex.Replace(value, @"\s+", " ");
        return value.Trim();
    }

    private static string StripOuterPunctuation(string value)
    {
        return string.IsNullOrWhiteSpace(value) ? string.Empty :
            value.Trim().Trim('!', '?', '.', ',', ';', ':', '"', '\'', '(', ')',
                '[', ']', '{', '}', '¿', '¡').Trim();
    }

    private static string CompactToken(string value)
    {
        return Regex.Replace(value ?? string.Empty, @"[\s\p{P}\p{S}]+", string.Empty);
    }

    private static bool ContainsLetter(string value)
    {
        foreach (char c in value)
            if (char.IsLetter(c)) return true;
        return false;
    }

    private static string NormalizeForMatching(string value)
    {
        // Preserve Spanish Ñ as a distinct letter while folding other accents.
        const char enyeMarker = '\uE000';
        string protectedValue = value.Replace('ñ', enyeMarker).Replace('Ñ', enyeMarker);
        string decomposed = protectedValue.Normalize(NormalizationForm.FormD);
        StringBuilder builder = new StringBuilder(decomposed.Length);

        foreach (char c in decomposed)
        {
            UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(c);
            if (category == UnicodeCategory.NonSpacingMark ||
                category == UnicodeCategory.SpacingCombiningMark ||
                category == UnicodeCategory.EnclosingMark) continue;
            builder.Append(c);
        }

        return builder.ToString().Normalize(NormalizationForm.FormC)
            .Replace(enyeMarker, 'ñ').ToLowerInvariant();
    }

    private static Language DetectLanguage(string normalized)
    {
        bool pt = LanguagePortuguese.IsMatch(normalized);
        bool en = LanguageEnglish.IsMatch(normalized);
        bool es = LanguageSpanish.IsMatch(normalized);

        // The strongest language-specific vocabulary wins. For short or mixed
        // messages, Unknown is safer than pretending we know the language.
        if (pt && !en && !es) return Language.Portuguese;
        if (en && !pt && !es) return Language.English;
        if (es && !pt && !en) return Language.Spanish;
        if (pt && !es && Regex.IsMatch(normalized, @"\b(acho|chuto|chute|palpite|aposto)\b"))
            return Language.Portuguese;
        if (es && !pt && Regex.IsMatch(normalized, @"\b(creo|pienso|palabra|respuesta|apuesto)\b"))
            return Language.Spanish;
        return Language.Unknown;
    }

    private static Result Create(Intent intent, string value, float confidence,
        Language language, bool requiresLlm, string matchedRule)
    {
        return new Result
        {
            intent = intent,
            value = value,
            confidence = confidence,
            language = language,
            requiresLlm = requiresLlm,
            matchedRule = matchedRule
        };
    }

    /// <summary>
    /// Deterministic regression examples. Run from the optional test runner.
    /// These tests check intent, extracted value and whether an LLM is needed.
    /// </summary>
    public static List<string> RunSelfTests()
    {
        var failures = new List<string>();

        // Single letters and Portuguese letter guesses
        Assert("A", Intent.LetterGuess, "A", false, failures);
        Assert("Letra R", Intent.LetterGuess, "R", false, failures);
        Assert("A letra é S", Intent.LetterGuess, "S", false, failures);
        Assert("tem a letra B", Intent.LetterGuess, "B", false, failures);
        Assert("Tem uma letra R", Intent.LetterGuess, "R", false, failures);
        Assert("Acho que tem um S", Intent.LetterGuess, "S", false, failures);
        Assert("Chuto no A", Intent.LetterGuess, "A", false, failures);
        Assert("Marca um S", Intent.LetterGuess, "S", false, failures);
        Assert("Penso que existe R", Intent.LetterGuess, "R", false, failures);
        Assert("Será que tem M?", Intent.LetterGuess, "M", false, failures);
        Assert("Chuto no A", Intent.LetterGuess, "A", false, failures);
        Assert("Vou de C", Intent.LetterGuess, "C", false, failures);
        Assert("Eu iria de R", Intent.LetterGuess, "R", false, failures);
        Assert("Vai de C!", Intent.LetterGuess, "C", false, failures);
        Assert("Vamos de T", Intent.LetterGuess, "T", false, failures);
        Assert("Fico com E", Intent.LetterGuess, "E", false, failures);
        Assert("Meu palpite é R", Intent.LetterGuess, "R", false, failures);
        Assert("Meu chute é X", Intent.LetterGuess, "X", false, failures);
        Assert("Coloca a letra P", Intent.LetterGuess, "P", false, failures);
        Assert("Marca um S", Intent.LetterGuess, "S", false, failures);
        Assert("Tenta o N", Intent.LetterGuess, "N", false, failures);
        Assert("Tenta o N", Intent.LetterGuess, "N", false, failures);
        Assert("Testa a letra L", Intent.LetterGuess, "L", false, failures);
        Assert("A palavra tem a letra D", Intent.LetterGuess, "D", false, failures);
        Assert("A palavra contém F", Intent.LetterGuess, "F", false, failures);
        Assert("Pode ser a letra G", Intent.LetterGuess, "G", false, failures);

        // English letter guesses
        Assert("R", Intent.LetterGuess, "R", false, failures);
        Assert("The letter is T", Intent.LetterGuess, "T", false, failures);
        Assert("Letter A", Intent.LetterGuess, "A", false, failures);
        Assert("There is an M", Intent.LetterGuess, "M", false, failures);
        Assert("Is there an A?", Intent.LetterGuess, "A", false, failures);
        Assert("Does it have the letter S?", Intent.LetterGuess, "S", false, failures);
        Assert("Is there an A?", Intent.LetterGuess, "A", false, failures);
        Assert("Does it have the letter S?", Intent.LetterGuess, "S", false, failures);
        Assert("There's a P", Intent.LetterGuess, "P", false, failures);
        Assert("Does the word have an S?", Intent.LetterGuess, "S", false, failures);
        Assert("I think there's an M", Intent.LetterGuess, "M", false, failures);
        Assert("I believe it has a T", Intent.LetterGuess, "T", false, failures);
        Assert("I choose B", Intent.LetterGuess, "B", false, failures);
        Assert("I would pick T", Intent.LetterGuess, "T", false, failures);
        Assert("I'll go with E", Intent.LetterGuess, "E", false, failures);
        Assert("Let's try N", Intent.LetterGuess, "N", false, failures);
        Assert("Try the letter C", Intent.LetterGuess, "C", false, failures);
        Assert("The word contains R", Intent.LetterGuess, "R", false, failures);
        Assert("My letter is Z", Intent.LetterGuess, "Z", false, failures);
        Assert("My guess is R", Intent.LetterGuess, "R", false, failures);

        // Spanish letter guesses
        Assert("La letra es C", Intent.LetterGuess, "C", false, failures);
        Assert("¿Tiene la letra A?", Intent.LetterGuess, "A", false, failures);
        Assert("Letra A", Intent.LetterGuess, "A", false, failures);
        Assert("Hay una P", Intent.LetterGuess, "P", false, failures);
        Assert("Creo que hay una P", Intent.LetterGuess, "P", false, failures);
        Assert("Pienso que tiene S", Intent.LetterGuess, "S", false, failures);
        Assert("Elijo la letra M", Intent.LetterGuess, "M", false, failures);
        Assert("Yo probaría la R", Intent.LetterGuess, "R", false, failures);
        Assert("Voy con la T", Intent.LetterGuess, "T", false, failures);
        Assert("Voy con la letra T", Intent.LetterGuess, "T", false, failures);
        Assert("Prueba la letra R", Intent.LetterGuess, "R", false, failures);
        Assert("La palabra contiene N", Intent.LetterGuess, "N", false, failures);
        Assert("Mi letra es Ñ", Intent.LetterGuess, "Ñ", false, failures);

        // Portuguese full-word guesses
        Assert("Acho que é um cachorro", Intent.WordGuess, "cachorro", false, failures);
        Assert("Acho que tem um cachorro", Intent.Uncertain, null, true, failures);
        Assert("Eu acho que é um cachorro", Intent.WordGuess, "cachorro", false, failures);
        Assert("A palavra é o cachorro", Intent.WordGuess, "cachorro", false, failures);
        Assert("A resposta é girafa", Intent.WordGuess, "girafa", false, failures);
        Assert("Meu chute é elefante", Intent.WordGuess, "elefante", false, failures);
        Assert("Meu palpite é zebra", Intent.WordGuess, "zebra", false, failures);
        Assert("Será que é um cachorro?", Intent.WordGuess, "cachorro", false, failures);
        Assert("Acredito que seja uma tartaruga", Intent.WordGuess, "tartaruga", false, failures);
        Assert("Vou apostar em papagaio", Intent.WordGuess, "papagaio", false, failures);
        Assert("Pode ser um leão", Intent.WordGuess, "leão", false, failures);
        Assert("Minha resposta: cavalo", Intent.WordGuess, "cavalo", false, failures);
        Assert("Pra mim é uma girafa", Intent.WordGuess, "girafa", false, failures);
        Assert("Tenho certeza que é uma onça", Intent.WordGuess, "onça", false, failures);

        // English full-word guesses
        Assert("The word is tiger", Intent.WordGuess, "tiger", false, failures);
        Assert("The answer is elephant", Intent.WordGuess, "elephant", false, failures);
        Assert("I think it's an elephant", Intent.WordGuess, "elephant", false, failures);
        Assert("I believe it is a tiger", Intent.WordGuess, "tiger", false, failures);
        Assert("I think there is a tiger", Intent.Uncertain, null, true, failures);
        Assert("I believe the word is dolphin", Intent.WordGuess, "dolphin", false, failures);
        Assert("My guess is crocodile", Intent.WordGuess, "crocodile", false, failures);
        Assert("Could it be a lion?", Intent.WordGuess, "lion", false, failures);
        Assert("Maybe it's a tiger", Intent.WordGuess, "tiger", false, failures);
        Assert("I'll guess giraffe", Intent.WordGuess, "giraffe", false, failures);
        Assert("My answer: monkey", Intent.WordGuess, "monkey", false, failures);
        Assert("I would say a dolphin", Intent.WordGuess, "dolphin", false, failures);

        // Spanish full-word guesses
        Assert("La palabra es mariposa", Intent.WordGuess, "mariposa", false, failures);
        Assert("La respuesta es perro", Intent.WordGuess, "perro", false, failures);
        Assert("Creo que es un caballo", Intent.WordGuess, "caballo", false, failures);
        Assert("Creo que hay un tigre", Intent.Uncertain, null, true, failures);
        Assert("Pienso que es un gato", Intent.WordGuess, "gato", false, failures);
        Assert("Podría ser un elefante", Intent.WordGuess, "elefante", false, failures);
        Assert("Apuesto por cocodrilo", Intent.WordGuess, "cocodrilo", false, failures);
        Assert("Mi respuesta: jirafa", Intent.WordGuess, "jirafa", false, failures);
        Assert("Para mí es un caballo", Intent.WordGuess, "caballo", false, failures);

        // Common chat reactions should bypass the LLM
        Assert("oi", Intent.Chat, null, false, failures);
        Assert("Olá!", Intent.Chat, null, false, failures);
        Assert("kkkkkkkk", Intent.Chat, null, false, failures);
        Assert("aff", Intent.Chat, null, false, failures);
        Assert("tchau", Intent.Chat, null, false, failures);
        Assert("valeu", Intent.Chat, null, false, failures);
        Assert("hello", Intent.Chat, null, false, failures);
        Assert("lol", Intent.Chat, null, false, failures);
        Assert("wow", Intent.Chat, null, false, failures);
        Assert("hehehe", Intent.Chat, null, false, failures);
        Assert("thanks", Intent.Chat, null, false, failures);
        Assert("hola", Intent.Chat, null, false, failures);
        Assert("jajaja", Intent.Chat, null, false, failures);
        Assert("gracias", Intent.Chat, null, false, failures);
        Assert("saludos", Intent.Chat, null, false, failures);
        Assert("😂😂😂", Intent.Chat, null, false, failures);
        Assert("❤️🔥", Intent.Chat, null, false, failures);
        Assert("Muito bom esse jogo", Intent.Chat, null, false, failures);
        Assert("I love these robots", Intent.Chat, null, false, failures);
        Assert("Me encanta este juego", Intent.Chat, null, false, failures);

        // Phrase-level conversational heuristics must identify social messages
        // explicitly, not merely fall through to the ordinary-chat default.
        AssertRule("Muito bom esse jogo", Intent.Chat, "chat-heuristic-pt-opinion-or-praise", failures);
        AssertRule("Esse robô é engraçado", Intent.Chat, "chat-heuristic-pt-opinion-or-praise", failures);
        AssertRule("Como funciona o jogo?", Intent.Chat, "chat-heuristic-pt-social-question", failures);
        AssertRule("Acho que o jogo está difícil", Intent.Chat, "chat-heuristic-pt-opinion-or-praise", failures);
        AssertRule("I love these robots", Intent.Chat, "chat-heuristic-en-opinion-or-praise", failures);
        AssertRule("This game is great", Intent.Chat, "chat-heuristic-en-opinion-or-praise", failures);
        AssertRule("How does the game work?", Intent.Chat, "chat-heuristic-en-social-question", failures);
        AssertRule("I think this game is difficult", Intent.Chat, "chat-heuristic-en-opinion-or-praise", failures);
        AssertRule("Me encanta este juego", Intent.Chat, "chat-heuristic-es-opinion-or-praise", failures);
        AssertRule("¿Cómo funciona el juego?", Intent.Chat, "chat-heuristic-es-social-question", failures);

        // Ambiguous single nouns and unresolved guess cues should reach LLM
        Assert("cachorro", Intent.Uncertain, "cachorro", true, failures);
        Assert("boa", Intent.Uncertain, "boa", true, failures);
        Assert("nice", Intent.Uncertain, "nice", true, failures);
        Assert("gato", Intent.Uncertain, "gato", true, failures);
        Assert("elephant", Intent.Uncertain, "elephant", true, failures);
        Assert("mariposa", Intent.Uncertain, "mariposa", true, failures);
        Assert("Acho que talvez", Intent.Uncertain, null, true, failures);

        return failures;
    }

    private static void AssertRule(string message, Intent expectedIntent,
        string expectedRule, List<string> failures)
    {
        Result actual = Parse(message);
        if (actual.intent != expectedIntent || actual.requiresLlm ||
            !string.Equals(actual.matchedRule, expectedRule, StringComparison.Ordinal))
        {
            failures.Add(
                $"'{message}' expected {expectedIntent}/rule={expectedRule}/LLM=false " +
                $"but got {actual}"
            );
        }
    }

    private static void Assert(string message, Intent expectedIntent, string expectedValue,
        bool expectedLlm, List<string> failures)
    {
        Result actual = Parse(message);
        bool valueMatches = string.Equals(actual.value, expectedValue,
            StringComparison.OrdinalIgnoreCase);

        if (actual.intent != expectedIntent || !valueMatches ||
            actual.requiresLlm != expectedLlm)
        {
            failures.Add(
                $"'{message}' expected {expectedIntent}/{expectedValue}/LLM={expectedLlm} " +
                $"but got {actual}"
            );
        }
    }
}

}
