namespace AIPoweredLiveGaming
{
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

public class TikTokQueueBehaviorSimulator : MonoBehaviour
{
    private sealed class IntentCoverageCase
    {
        public readonly string Expected;
        public readonly string Message;

        public IntentCoverageCase(string expected, string message)
        {
            Expected = expected;
            Message = message;
        }
    }

    // Curated messages travel through TikTokBridge.ReceiveChatMessage, exactly
    // like real chat. Ambiguous cases are intentionally sparse to avoid flooding Ollama.
    private static readonly IntentCoverageCase[] IntentCoverageCases =
    {
        new IntentCoverageCase("CHAT", "Oi, cheguei agora! Como funciona o jogo?"),
        new IntentCoverageCase("CHAT", "Muito bom esse jogo, adorei os robôs!"),
        new IntentCoverageCase("LETTER_GUESS", "Acho que tem um S"),
        new IntentCoverageCase("CHAT", "Esse robô é engraçado demais!"),
        new IntentCoverageCase("WORD_GUESS", "Acho que é um cachorro"),
        new IntentCoverageCase("CHAT", "How does the game work?"),
        new IntentCoverageCase("LETTER_GUESS", "I think there's an A"),
        new IntentCoverageCase("CHAT", "I love these robots!"),
        new IntentCoverageCase("WORD_GUESS", "The word is giraffe"),
        new IntentCoverageCase("CHAT", "¿Cómo funciona el juego?"),
        new IntentCoverageCase("LETTER_GUESS", "Voy con la letra T"),
        new IntentCoverageCase("CHAT", "Me encanta este juego"),
        new IntentCoverageCase("UNCERTAIN_LLM", "Acho que talvez seja a letra seguinte ao M"),
        new IntentCoverageCase("CHAT", "Hoje estou adorando a live, está muito divertida!"),
        new IntentCoverageCase("WORD_GUESS", "Meu palpite é zebra"),
        new IntentCoverageCase("LETTER_GUESS", "Será que tem M?"),
        new IntentCoverageCase("CHAT", "This game is great and the dog is funny"),
        new IntentCoverageCase("UNCERTAIN_LLM", "cachorro"),
        new IntentCoverageCase("WORD_GUESS", "La palabra es mariposa"),
        new IntentCoverageCase("CHAT", "Que ideia incrível juntar robôs e jogo!"),
        new IntentCoverageCase("LETTER_GUESS", "Chuto no R"),
        new IntentCoverageCase("UNCERTAIN_LLM", "I think it might be the letter after M"),
        new IntentCoverageCase("CHAT", "O que acontece quando a rodada termina?"),
        new IntentCoverageCase("WORD_GUESS", "I think it's a tiger")
    };
    public enum MixedTrafficProfile
    {
        StressTest,
        Sustainable
    }

    // Names are built at runtime from these pools. Unique first/last-name
    // combinations prevent separate simulated viewers from sharing one Garden identity.
    private static readonly string[] FirstNames =
    {
        "Ana", "Bruno", "Caio", "Gabriela", "Joao", "Mariana", "Rafael", "Fernanda",
        "Lucas", "Beatriz", "Pedro", "Camila", "Julia", "Mateus", "Larissa", "Felipe",
        "Isabela", "Gustavo", "Amanda", "Thiago", "Leticia", "Vinicius", "Bianca", "Eduardo",
        "Manuela", "Henrique", "Clara", "Daniel", "Luiza", "Rodrigo", "Helena", "Diego",
        "Valentina", "Leonardo", "Sofia", "Arthur", "Melissa", "Marcelo", "Alice", "Vitor",
        "Laura", "Samuel", "Nicole", "André", "Livia", "Enzo", "Cecilia", "Igor",
        "Maya", "Renato", "Elisa", "Otavio", "Marina", "Caue", "Yasmin", "Davi",
        "Esther", "Alex", "Rebeca", "Murilo", "Nina", "Roberto", "Aline", "Heitor"
    };

    private static readonly string[] LastNames =
    {
        "Silva", "Santos", "Oliveira", "Souza", "Pereira", "Costa", "Rodrigues", "Almeida",
        "Nascimento", "Lima", "Araujo", "Fernandes", "Carvalho", "Gomes", "Martins", "Rocha",
        "Ribeiro", "Alves", "Monteiro", "Mendes", "Barbosa", "Cardoso", "Moreira", "Teixeira",
        "Correia", "Dias", "Castro", "Freitas", "Vieira", "Campos", "Andrade", "Moura",
        "Nunes", "Cavalcanti", "Barros", "Batista", "Melo", "Rezende", "Machado", "Farias",
        "Coelho", "Pinto", "Duarte", "Cunha", "Pires", "Miranda", "Ramos", "Tavares",
        "Azevedo", "Borges", "Moraes", "Queiroz", "Santana", "Fonseca", "Peixoto", "Macedo",
        "Leal", "Amaral", "Lopes", "Brito", "Medeiros", "Garcia", "Siqueira", "Neves"
    };

    // Small set of simulated events for the Garden test, not a production gift catalogue.
    // Coin values are representative test inputs; real TikTok events provide their own values.
    private sealed class SimulatedGift
    {
        public readonly string Name;
        public readonly int Coins;

        public SimulatedGift(string name, int coins)
        {
            Name = name;
            Coins = coins;
        }
    }

    private sealed class RealTikTokProfile
    {
        public readonly string DisplayName;
        public readonly string Username;

        public RealTikTokProfile(string displayName, string username)
        {
            DisplayName = displayName;
            Username = username;
        }
    }

    // Public handles supplied for the real-profile avatar test.
    // The final standalone "sol" entry had no handle, so it is intentionally omitted.
    private static readonly RealTikTokProfile[] RealTikTokProfiles =
    {
        new RealTikTokProfile("reader•puzzles", "white.star.prod"),
        new RealTikTokProfile("NatTheDandysWorldMaster", "natalkalop"),
        new RealTikTokProfile("Gustavo Pioczkoski", "gustavo_pioczkoski"),
        new RealTikTokProfile("Carolin", "carolin0161"),
        new RealTikTokProfile("Ayaz🔵", "ayazjaj3"),
        new RealTikTokProfile("Lyra ❤️ 🎂 🇻🇳", "lyra3446"),
        new RealTikTokProfile("Abu Eileen", "abu.eileen36"),
        new RealTikTokProfile("💋Lyna 🇻🇳✨", "lady991203"),
        new RealTikTokProfile("Nina maus", "wrwwwwwwwwww"),
        new RealTikTokProfile("bkkwom", "bkkwom"),
        new RealTikTokProfile("Noah_hnvr", "noah.lange5"),
        new RealTikTokProfile("bulgaria mafia", "epicgamesstoreofficial"),
        new RealTikTokProfile("so edita pra futebol", "so.edita.pra.fute"),
        new RealTikTokProfile("Jason Rühlmann", "jason33344"),
        new RealTikTokProfile("Spider-Man", "jadebenton11"),
        new RealTikTokProfile("Douglas Rocha", "douglasrocha1605"),
        new RealTikTokProfile("Valeria 🇻🇳", "thuynana"),
        new RealTikTokProfile("Dora Domingues", "dominguesdora"),
        new RealTikTokProfile("patrickpokemon55", "patrickpokemon55"),
        new RealTikTokProfile("Iulian iuli", "iulian.iuli72"),
        new RealTikTokProfile("𝓐𝓭𝓷𝓪𝓷𝔄𝔟𝔢", "adnan_shqipeee"),
        new RealTikTokProfile("playforyournation", "playforyournation"),
        new RealTikTokProfile("Sternzeichen", "kay.com2566"),
        new RealTikTokProfile("Andre Moreno", "andremgmoreno"),
        new RealTikTokProfile("Wilame", "wilamegab"),
        new RealTikTokProfile("thomsylvaoficial", "thomsylvaoficial"),
        new RealTikTokProfile("Cairo ⚡️🐐", "cairofelipemart"),
        new RealTikTokProfile("Princesa🧩Tropa do QC🧩🧘🏻‍♀️", "nandaa_raquell"),
        new RealTikTokProfile("Maka|TikTok Shop", "ofertasmaka")
    };

    // Mimics only the avatar member of the real TikTok sender object.
    // GardenAvatarUrlResolver sees the public Avatar property and extracts its URL.
    private sealed class SimulatedTikTokSender
    {
        public string Avatar { get; }

        public SimulatedTikTokSender(string avatarUrl)
        {
            Avatar = avatarUrl;
        }
    }

    private const string SimulatedAvatarUrlPrefix =
        "https://api.dicebear.com/10.x/avataaars/png?seed=";

    // Keep ordinary gifts available for Garden regression tests, but bias the
    // Hall of Fame test toward gifts at/above its configured coin threshold.
    private static readonly SimulatedGift[] RegularSimulatedGifts =
    {
        new SimulatedGift("Rose", 1),
        new SimulatedGift("Finger Heart", 5),
        new SimulatedGift("Doughnut", 30)
    };

    private static readonly SimulatedGift[] SuperSimulatedGiftTemplates =
    {
        new SimulatedGift("Hand Heart", 100),
        new SimulatedGift("Sunglasses", 199)
    };
    [Header("References")]
    [SerializeField] private TikTokBridge bridge;
    [SerializeField] private WordGame wordGame;

    [Header("Auto Start")]
    [SerializeField] private bool simulateOnStart = true;

    [Header("General Timing")]
    [SerializeField, Min(0.05f)] private float letterInterval = 0.75f;
    [SerializeField, Min(0.05f)] private float socialInterval = 0.45f;
    [SerializeField, Min(0.05f)] private float wordGuessInterval = 0.7f;
    [SerializeField, Min(0f)] private float pauseBetweenPhases = 3f;
    [SerializeField, Min(0f)] private float pauseAfterFinalPhase = 3f;

    [Header("Simulation Mode")]
    [Tooltip("Recommended test: continuously interleave letters, comments and gifts. When enabled, this takes precedence over the legacy modes below.")]
    [SerializeField] private bool runMixedTrafficTest = true;

    [Header("Mixed Traffic Profile")]
    [Tooltip("StressTest preserves the fast stress scenario. Sustainable slows the event stream and reduces super gifts so speech queues can be evaluated under a lower, steadier load.")]
    [SerializeField] private MixedTrafficProfile mixedTrafficProfile = MixedTrafficProfile.StressTest;

    [Tooltip("Event interval used by the Sustainable profile. 35 seconds yields approximately one Toy speech job every 47 seconds at the 2-letter/1-comment/1-gift pattern, before round-transition substitutions.")]
    [SerializeField, Min(1f)] private float sustainableTrafficInterval = 35f;

    [Tooltip("Super-gift probability used by the Sustainable profile. Most gifts will be ordinary gifts below the Hall of Fame threshold.")]
    [SerializeField, Range(0, 100)] private int sustainableSuperGiftProbabilityPercent = 10;

    [Tooltip("Write a progress summary every N events in the Sustainable profile. Ten events take about six minutes at the default interval.")]
    [SerializeField, Min(1)] private int sustainableProgressLogEvery = 10;

    [Tooltip("Write a progress summary every N mixed events. The mixed test keeps running across rounds until Stop Simulation is invoked or Play Mode ends.")]
    [SerializeField, Min(1)] private int mixedTrafficEventCount = 180;

    [Tooltip("Delay between mixed events. 1.25 seconds creates moderate queue pressure while keeping the test readable.")]
    [SerializeField, Min(0.05f)] private float mixedTrafficInterval = 1.25f;

    [Tooltip("Legacy serialized setting retained for scene compatibility. Mixed traffic no longer stops waiting for the next round.")]
    [SerializeField, Min(0f)] private float mixedRoundWaitTimeoutSeconds = 45f;

    [Header("Legacy Simulation Modes")]
    [Tooltip("Used only when the recommended Mixed Traffic Test is disabled. When enabled, sends only letters and the dedicated Garden gift tests.")]
    [SerializeField] private bool lettersAndGiftsOnly = true;

    [Tooltip("Number of letter messages sent in each pure-game cycle.")]
    [SerializeField, Min(1)] private int gameOnlyEventsPerCycle = 30;

    [SerializeField, Min(0.05f)] private float gameOnlyInterval = 0.75f;
    [SerializeField, Min(1)] private int numberOfCycles = 1;

    [Header("Garden Gift Tests")]
    [Tooltip("Run the Garden viewer and repeat-gift stress test first, before letter traffic starts.")]
    [SerializeField] private bool runGardenGiftTests = true;

    [Tooltip("Total unique viewers. Up to 29 use the supplied real TikTok profiles; any extra viewers use generated test profiles.")]
    [SerializeField, Range(1, 1000)] private int differentViewerCount = 29;

    [Tooltip("Every generated viewer sends one initial gift. A random subset may send extra gifts if enabled.")]
    [SerializeField] private bool testDifferentViewers = true;

    [Tooltip("When enabled, a random subset of viewers sends additional gifts after the first gift.")]
    [SerializeField] private bool allowRepeatGifts = true;

    [Tooltip("Chance, independently for each viewer, of sending additional gifts after the first one.")]
    [SerializeField, Range(0, 100)] private int repeatGiftProbabilityPercent = 25;

    [Tooltip("Minimum number of EXTRA gifts sent by viewers selected to repeat.")]
    [SerializeField, Min(1)] private int minAdditionalGiftsPerRepeatViewer = 1;

    [Tooltip("Maximum number of EXTRA gifts sent by viewers selected to repeat.")]
    [SerializeField, Min(1)] private int maxAdditionalGiftsPerRepeatViewer = 4;

    [Tooltip("Spacing between gift events. Real-profile mode enforces at least 0.6s; the anonymous image service allows 50 fresh lookups/day and 120/minute.")]
    [SerializeField, Min(0.01f)] private float gardenGiftInterval = 0.6f;

    [Header("Hall of Fame Super Gift Mix")]
    [Tooltip("Percentage of simulated gifts that will be super gifts. 80 means roughly 8 out of every 10 gifts are worth at least the threshold.")]
    [SerializeField, Range(0, 100)] private int superGiftProbabilityPercent = 80;

    [Tooltip("Keep this equal to HallOfFameController's Super Gift Threshold. Default is 50 coins.")]
    [SerializeField, Min(50)] private int simulatedSuperGiftThresholdCoins = 50;

    [Header("Avatar Simulation")]
    [Tooltip("Passes a simulated sender containing a profile-image URL through TikTokBridge, exercising the real avatar download/cache path.")]
    [SerializeField] private bool simulateProfileAvatars = true;

    [Tooltip("Uses real public TikTok profile pictures for the provided handles. If the viewer count exceeds the supplied profile list, remaining viewers use generated test avatars.")]
    [SerializeField] private bool useRealTikTokProfilePhotos = true;

    [Header("Full Social Mode")]
    [SerializeField, Min(3)] private int lettersPerBurst = 7;
    [SerializeField, Min(1)] private int socialEventsPerPhase = 18;
    [SerializeField] private bool testWordGuesses = true;
    [SerializeField, Min(1)] private int wrongWordGuessesPerTest = 3;
    [Tooltip("-1 selects the middle cycle automatically.")]
    [SerializeField] private int wordGuessTestCycle = -1;
    [SerializeField, Min(0f)] private float pauseBeforeCorrectWord = 0.5f;

    [Header("Wrong Word Guesses")]
    [SerializeField]
    private string[] wrongWordGuesses =
    {
        "cachorro", "castelo", "carro", "pizza",
        "amor", "banana", "computador", "flor"
    };

    [Header("Social Mix")]
    [SerializeField, Min(0)] private int commentsEvery = 2;
    [SerializeField, Min(0)] private int joinsEvery = 4;
    [SerializeField, Min(0)] private int heartsEvery = 3;
    [SerializeField, Min(0)] private int giftsEvery = 7;

    [Header("Letter Order")]
    [SerializeField] private string letters = "CEGIKMORSTUV";


    [Header("Test Comments")]
    [Tooltip("When enabled, uses the custom list below instead of the large realistic live-chat library.")]
    [SerializeField] private bool useCustomCommentList = false;
    [SerializeField] private string[] customComments = new string[0];

    [Header("Intent Coverage Test")]
    [Tooltip("During mixed traffic, sends a finite curated sequence of natural-language CHAT, LETTER_GUESS, WORD_GUESS and UNCERTAIN messages through the real TikTokBridge path.")]
    [SerializeField] private bool runIntentCoverageInMixedTraffic = true;

    [Tooltip("If disabled, curated intent messages run only once; remaining comment slots use the realistic live-chat library.")]
    [SerializeField] private bool repeatIntentCoverage = false;

    [Tooltip("Every Nth observed round, send two natural-language wrong word guesses followed by the actual current word. Set 0 to disable this round-completion test.")]
    [SerializeField, Min(0)] private int naturalWordGuessTestEveryRounds = 2;

    // Realistic Brazilian Portuguese live-chat library. Comments are shuffled
    // and consumed without repetition until the full library has been used.
    private static readonly string[] RealisticLiveComments =
    {
        "Oi gente! Cheguei agora, alguém consegue me explicar como funciona o jogo?",
        "Como faz para participar? É só escrever uma letra aqui no chat?",
        "Tem que acertar a palavra inteira ou posso mandar uma letra por vez?",
        "Quando a gente acerta uma letra, ganha ponto? Como funciona a pontuação?",
        "E se eu mandar uma letra que já apareceu, acontece alguma coisa?",
        "Pode dar uma dica da categoria antes de começar a próxima palavra?",
        "Quanto tempo dura cada rodada?",
        "Vocês escolhem as palavras ou o jogo sorteia automaticamente?",
        "Tem como jogar junto sem mandar presente?",
        "Acabei de entrar e já quero participar kkkkk por onde eu começo?",
        "Qual é a regra para ganhar a rodada? Quem acerta mais letras vence?",
        "O jogo vai mostrando as letras erradas também ou só as certas?",
        "Se várias pessoas mandarem a mesma letra ao mesmo tempo, conta para todo mundo?",
        "Tem como pedir uma dica quando ninguém consegue descobrir a palavra?",
        "Adorei a ideia! Vocês vão adicionar outras categorias além dessas?",
        "O robô que fala é quem escolhe a resposta ou só lê o que a IA escreve?",
        "Quem é esse humano que aparece atrás de vocês? É ele que está comandando a live?",
        "Tem alguém controlando os robôs ou eles fazem tudo sozinhos?",
        "O humano aí atrás está programando enquanto vocês apresentam? 😂",
        "Queria ver o criador aparecer e explicar como teve essa ideia!",
        "Esse projeto foi feito por uma pessoa só ou tem uma equipe por trás?",
        "Há quanto tempo vocês estão trabalhando nesse projeto?",
        "O humano que aparece no fundo também conversa com vocês ou fica só observando?",
        "Isso tudo foi montado em casa? Ficou muito bem feito!",
        "Qual é o nome do robô branco que fica falando com a gente?",
        "O cachorrinho azul é o Tandus? E o outro é o Toy?",
        "Quais são os nomes dos dois robôs? Quero aprender quem é quem!",
        "O robô azul também entende os comentários ou só reage com movimentos?",
        "O Tandus tem personalidade própria ou vocês programaram cada reação dele?",
        "O Toy é responsável por apresentar o jogo e o Tandus responde aos comentários?",
        "Por que o Tandus fica com essa carinha quando está ouvindo? Muito fofo!",
        "Dá para pedir para o Toy e o Tandus fazerem alguma coisa juntos?",
        "O cachorrinho consegue andar de verdade ou fica sempre nesse lugar?",
        "Quero ver o Tandus comemorando quando alguém acertar uma palavra!",
        "O visor do Tandus muda de expressão conforme o que ele está falando?",
        "Esse cachorrinho azul é muito simpático, parece que está prestando atenção em tudo kkk",
        "Como vocês fizeram o robô falar? A voz é gravada ou gerada na hora?",
        "A resposta do Tandus é criada por inteligência artificial em tempo real?",
        "Ele realmente lê a pergunta que a pessoa mandou antes de responder?",
        "Quanto tempo demora para o comentário chegar até o robô e ele responder?",
        "O Tandus consegue responder perguntas diferentes ou tem frases prontas?",
        "Vocês usam uma IA local ou conectam o robô a algum serviço na internet?",
        "Como fizeram para conectar o jogo, a voz e os movimentos dos robôs?",
        "Esse projeto está rodando em Unity? A interface parece muito bem trabalhada!",
        "O robô consegue ouvir a resposta que ele mesmo está falando?",
        "O que acontece quando chegam muitos comentários ao mesmo tempo? Ele responde em fila?",
        "Esse jardim é parte do jogo ou é uma recompensa da live?",
        "Como funciona esse jardim cheio de flores? As moedas fazem as plantas crescerem?",
        "O jardim cresce quando alguém manda presente ou também conta curtida e comentário?",
        "Cada pessoa tem uma flor diferente no jardim? Como eu encontro a minha?",
        "Se eu mandar um presente agora, aparece uma flor com a minha foto?",
        "As flores ficam guardadas para as próximas lives ou começam do zero?",
        "Esse jardim é muito bonito! Vocês que desenharam todos os elementos?",
        "Tem algum limite de flores que podem aparecer no jardim?",
        "O jardim representa quem está apoiando a live? Achei uma ideia muito legal!",
        "Quero descobrir onde fica minha flor, como faço para participar dessa parte?",
        "O que significa AI-Powered Live Gaming? É o nome do canal, do jogo ou de todo o projeto?",
        "AI-Powered Live Gaming é um universo com vários robôs e personagens?",
        "Onde posso acompanhar as novidades do AI-Powered Live Gaming fora da live?",
        "Vocês pretendem criar outros jogos com o Toy e o Tandus?",
        "Esse projeto vai ter uma versão para jogar no computador ou no celular?",
        "Tem uma história por trás dos personagens do AI-Powered Live Gaming?",
        "Como surgiu a ideia de misturar robôs, jogo e interação com a live?",
        "Eu nunca tinha visto uma live assim, parece um programa de televisão interativo!",
        "Vocês vão fazer outros quadros além da forca?",
        "Dá para sugerir ideias para os próximos jogos do AI-Powered Live Gaming?",
        "Cheguei pelo vídeo recomendado e fiquei curioso com esse projeto, muito criativo!",
        "Boa noite, pessoal! Que bom encontrar uma live diferente assim ❤️",
        "Primeira vez aqui e já estou gostando, vou ficar para ver a próxima rodada!",
        "Alguém mais está tentando descobrir a palavra sem olhar as letras? kkkkk",
        "Essa palavra está difícil, mas acho que já descobri qual é!",
        "Não acredito que ninguém tentou essa letra ainda 😂",
        "Vai, vai, vai! Agora falta pouco para completar a palavra!",
        "Essa rodada está muito boa, não encerra ainda!",
        "O Toy comemorando é a melhor parte da live kkkkk",
        "Tandus, você está muito quietinho hoje, está tudo bem? 😄",
        "Quero ver uma reação especial quando alguém acertar a palavra inteira!",
        "Manda um abraço para quem está assistindo do Brasil! 🇧🇷",
        "Tem gente assistindo de Portugal também? Saudações daqui!",
        "Boa sorte para todo mundo que está jogando!",
        "Quem está chegando agora, manda um oi para aparecer no chat!",
        "Estou torcendo por quem está participando desde o começo!",
        "Essa live merece mais gente assistindo, muito original!",
        "O visual do jogo está lindo, principalmente a moldura e o jardim!",
        "Gostei muito das animações, parece que os robôs estão apresentando um programa!",
        "A câmera mostra os robôs de verdade enquanto o jogo acontece na tela, né?",
        "Como vocês colocaram os elementos do jogo por cima da imagem da câmera?",
        "A live é transmitida com uma câmera de celular ou uma webcam?",
        "Os movimentos do robô são sincronizados com as falas?",
        "O som do Tandus sai do próprio robô ou vem do computador?",
        "O Toy e o Tandus conseguem trocar informações entre si?",
        "Quando o Tandus responde, o Toy também sabe qual foi a pergunta?",
        "Vocês conseguem mudar as expressões do visor do Tandus dependendo da resposta?",
        "Queria ver vocês mostrando os bastidores de como tudo funciona!",
        "Tem como o público escolher uma ação para os robôs fazerem?",
        "Se eu fizer uma pergunta sobre o jardim, o Tandus consegue explicar como ele funciona?",
        "Tandus, quem é seu melhor amigo aí: o Toy ou o humano atrás da câmera? 😂",
        "Toy, apresenta o seu amigo azul para quem está chegando agora!",
        "Qual dos dois robôs é mais antigo?",
        "O Toy já tinha esse jeito de apresentador antes do jogo?",
        "O Tandus tem sensores para saber onde está ou vocês controlam a posição dele?",
        "Esse robô azul é montado com peças de impressão 3D?",
        "Vocês podem mostrar o Tandus andando um pouquinho?",
        "Quero ver o Toy olhando para a câmera e dando oi para o chat!",
        "Será que o Tandus consegue contar uma piada para a gente?",
        "Faz uma pergunta para o Toy responder também!",
        "O que acontece quando ninguém manda nenhuma letra por um tempo?",
        "A palavra muda se a rodada ficar muito difícil?",
        "Existe uma pontuação geral dos participantes ou só vale a rodada atual?",
        "Tem ranking de quem mais participou das lives?",
        "Quem manda mais letras tem mais chance de aparecer no placar?",
        "Os presentes ajudam no jardim, mas também mudam alguma coisa dentro do jogo?",
        "Qual presente vale mais pontos para o jardim?",
        "O jardim fica maior conforme a live recebe mais apoio?",
        "Tem algum presente especial que libera uma animação diferente dos robôs?",
        "Quando aparece o painel dos melhores apoiadores, como funciona a classificação?",
        "Dá para participar só conversando com o Tandus, sem jogar a forca?",
        "Tandus, você consegue responder uma pergunta de cada vez ou recebe várias juntas?",
        "Se eu fizer uma pergunta agora, você consegue responder pelo meu nome?",
        "Vocês leem todos os comentários ou selecionam alguns para responder?",
        "Adorei que vocês mostram a mensagem original antes da resposta, fica muito mais fácil acompanhar!",
        "Às vezes a resposta chega depois de alguns segundos, é porque a IA está pensando?",
        "A voz do Tandus é sempre a mesma ou muda conforme o tipo de comentário?",
        "O que vocês gostariam de adicionar ao projeto na próxima atualização?",
        "Tem planos de colocar mais personagens nessa tela?",
        "Essa é uma live experimental ou já é o formato oficial do AI-Powered Live Gaming?",
        "Estou curioso para saber até onde vocês conseguem levar essa ideia!",
        "Se o público sugerir uma palavra, ela pode entrar no jogo em outra rodada?",
        "Dá para escolher a categoria pelo chat?",
        "Quem está por trás desse projeto merece reconhecimento, ficou muito caprichado!",
        "O mais legal é ver um projeto de robótica interagindo com pessoas de verdade ao vivo!",
        "Eu ficaria assistindo vocês conversarem mesmo depois que o jogo acabasse 😂",
        "Tandus, conta para a gente como é trabalhar com o Toy todos os dias!",
        "Toy, você está gostando de apresentar o jogo hoje?",
        "Qual foi a pergunta mais diferente que alguém já fez para vocês?",
        "Vocês conseguem guardar as melhores perguntas para responder em outra live?",
        "Seria legal ter um momento em que o Tandus responde perguntas sobre ele mesmo!",
        "Essa combinação de jogo, jardim e robôs ficou muito criativa. Parabéns!",
        "O comentário aparece na tela enquanto o Tandus responde? Agora consigo entender melhor a conversa!",
        "Cheguei atrasado, o que aconteceu nas rodadas anteriores?",
        "Alguém me explica quem é quem? Vi dois robôs e um jardim e fiquei curioso kkk",
        "Acho que vou acompanhar as próximas lives para ver o jardim crescer!",
        "Tem algum horário certo para encontrar vocês ao vivo?",
        "Manda um salve para a galera que está acompanhando até agora!",
        "Se eu voltar amanhã, vou encontrar as mesmas flores no jardim?",
        "O Tandus pode escolher uma letra para ajudar o Toy ou isso não vale?",
        "Qual é a parte mais difícil de fazer tudo funcionar junto: o robô, o jogo ou a inteligência artificial?",
        "Vocês construíram esse sistema para funcionar sem alguém precisar apertar botões o tempo inteiro?",
        "Muito legal ver a tecnologia sendo usada de um jeito divertido e interativo!",
        "Cheguei agora e achei a live muito diferente! Alguém pode me explicar como os comentários viram respostas do robô?",
        "Se eu mandar uma letra e depois fizer uma pergunta, o sistema entende que são duas coisas diferentes ou mistura tudo?",
        "Quando várias pessoas comentam ao mesmo tempo, o Tandus escolhe uma pergunta para responder ou responde seguindo a ordem em que chegaram?",
        "Esse jardim cresce ao vivo com os presentes? Cada flor representa uma pessoa ou a quantidade de moedas que a live recebeu?",
        "O humano que aparece atrás dos robôs é quem criou o AI-Powered Live Gaming? Seria muito legal ouvir um pouco da história do projeto!",
        "O Toy e o Tandus são robôs diferentes, mas parecem trabalhar em equipe. Como vocês dividiram as funções de cada um?",
        "A resposta do Tandus é criada na hora por inteligência artificial? Ele parece entender perguntas que não estavam previstas!",
        "Como vocês fizeram para o Tandus mostrar uma expressão no visor enquanto fala? A expressão acompanha o sentido da resposta ou é escolhida por evento?",
        "Estou tentando descobrir como funciona a pontuação: as letras corretas dão pontos para quem enviou ou os pontos vão para um placar geral?",
        "Se alguém perguntar sobre o AI-Powered Live Gaming e outra pessoa sobre o jogo, o Tandus consegue responder às duas perguntas?",
        "Vocês pensam em criar outras brincadeiras para os espectadores participarem pelo chat, além da forca? Eu teria várias ideias para sugerir!",
        "O jardim fica salvo depois que a transmissão termina? Se eu voltar em outra live, vou conseguir encontrar a flor que ajudei a colocar?",
        "O que acontece quando alguém manda um presente durante uma rodada? O presente só ajuda o jardim ou também provoca alguma reação especial nos robôs?",
        "Queria entender melhor quem faz o quê: o Toy apresenta a rodada, o Tandus conversa com o chat e o humano acompanha tudo por trás?",
        "A câmera está mostrando os robôs físicos e vocês colocam o jogo por cima da imagem? Como conseguiram alinhar todos esses elementos na transmissão?",
        "O projeto junta programação, robótica e inteligência artificial. Qual dessas partes deu mais trabalho para funcionar ao vivo?",
        "Se o Tandus não souber responder alguma pergunta, ele consegue admitir que não sabe ou tenta encontrar uma resposta mesmo assim?",
        "Vocês definiram uma personalidade para o Tandus ou o jeito dele falar vem das instruções dadas à inteligência artificial?",
        "Dá para o público sugerir nomes, categorias ou palavras para as próximas rodadas? Acho que isso deixaria a live ainda mais interativa.",
        "Estou aqui há alguns minutos e gostei de ver que os comentários aparecem enquanto o robô responde. Assim a gente entende de onde veio cada conversa!",
        "O AI-Powered Live Gaming começou como um projeto de robótica ou a ideia inicial já era criar uma live interativa com personagens?",
        "O robô azul consegue se movimentar sozinho quando recebe uma reação ou alguém envia os comandos para ele pelo computador?",
        "Quando o jogo termina, os robôs continuam conversando com o público ou a transmissão fica esperando a próxima rodada começar?",
        "Quais são os nomes de todos os personagens que aparecem no logo do AI-Powered Live Gaming? Já reconheci o robô, mas quero conhecer os outros também!",
        "Se eu mandar uma pergunta mais comprida, o Tandus consegue entender o contexto ou é melhor escrever uma pergunta de cada vez?",
        "O jardim tem algum objetivo além de ficar bonito na tela? Existe uma meta coletiva para a comunidade completar durante a live?",
        "Seria muito interessante ver um vídeo mostrando como vocês montaram o Tandus, desde as peças até o visor e a conexão com o jogo.",
        "O Toy consegue perceber quando o Tandus está falando ou os dois recebem uma programação para não falar ao mesmo tempo?",
        "Estou curioso para saber se vocês conseguem mudar o comportamento dos robôs durante a transmissão sem precisar parar o jogo.",
        "Adorei conversar com um robô pelos comentários! Vocês vão liberar perguntas mais livres em outros momentos da live?"
    };

    private readonly List<int> commentShuffleBag = new List<int>();
    private int commentShuffleBagPoolSize = -1;
    private bool commentShuffleBagUsesCustomList;
    private int lastCommentIndex = -1;

    private Coroutine simulationRoutine;
    private bool running;
    private int userIndex;
    private int letterIndex;
    private int giftSequenceIndex;

    // Counters for the continuous mixed-traffic regression test.
    private int mixedLettersSent;
    private int mixedGiftsSent;
    private int mixedCommentsSent;
    private int mixedRoundWaitEventsSent;
    private int mixedRoundsObserved;
    private long mixedTotalEventsSent;
    private int intentCoverageMessagesSent;
    private int intentCoverageChatSent;
    private int intentCoverageLetterSent;
    private int intentCoverageWordSent;
    private int intentCoverageUncertainSent;
    private int naturalWordGuessTestRounds;
    private int intentCoverageIndex;
    private readonly List<string> simulatedViewers = new List<string>();
    private readonly HashSet<string> realProfileUsernames =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> realProfileDisplayNames =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    private void Start()
    {
        ResolveReferences();

        if (simulateOnStart)
            StartSimulation();
    }

    private void ResolveReferences()
    {
        if (bridge == null)
            bridge = FindObjectOfType<TikTokBridge>();

        if (wordGame == null)
            wordGame = FindObjectOfType<WordGame>();
    }

    public void StartSimulation()
    {
        if (running)
            return;

        ResolveReferences();

        if (bridge == null)
        {
            Debug.LogError("QUEUE TEST SIM: TikTokBridge not found.", this);
            return;
        }

        if ((runMixedTrafficTest || !lettersAndGiftsOnly) && wordGame == null)
        {
            Debug.LogError(
                "QUEUE TEST SIM: WordGame not found. Mixed traffic and full social modes need WordGame to pause letters safely between rounds.",
                this
            );
            return;
        }

        GenerateRandomViewerNames();
        userIndex = 0;
        letterIndex = 0;
        giftSequenceIndex = 0;

        running = true;
        simulationRoutine = StartCoroutine(RunSimulation());

        if (runMixedTrafficTest)
        {
            Debug.Log(
                "QUEUE TEST START | MIXED TRAFFIC | " +
                $"profile={mixedTrafficProfile} | " +
                $"progressLogEvery={(mixedTrafficProfile == MixedTrafficProfile.Sustainable ? Mathf.Max(1, sustainableProgressLogEvery) : Mathf.Max(1, mixedTrafficEventCount))} events | " +
                "pattern=LETTER,COMMENT,LETTER,GIFT | " +
                $"interval={GetEffectiveMixedTrafficInterval():0.00}s | " +
                $"viewers={simulatedViewers.Count} | " +
                $"profileAvatars={simulateProfileAvatars} | " +
                $"superGiftChance={GetEffectiveMixedTrafficSuperGiftChance()}% | " +
                $"superGiftThreshold={Mathf.Max(50, simulatedSuperGiftThresholdCoins)} coins | " +
                "roundTransitionSocialTraffic=true | runUntilStopped=true",
                this
            );
        }
        else
        {
            Debug.Log(
                lettersAndGiftsOnly
                    ? $"QUEUE TEST START | PURE GAME | cycles={Mathf.Max(1, numberOfCycles)} | " +
                      $"lettersPerCycle={gameOnlyEventsPerCycle} | gardenTests={runGardenGiftTests} | " +
                      $"uniqueGardenViewers={(testDifferentViewers ? simulatedViewers.Count : 0)} | " +
                      $"randomNames={!useRealTikTokProfilePhotos} | " +
                      $"profileAvatarSimulation={simulateProfileAvatars} | " +
                      $"realTikTokProfiles={(simulateProfileAvatars && useRealTikTokProfilePhotos)} | " +
                      $"repeatGiftChance={(allowRepeatGifts ? repeatGiftProbabilityPercent : 0)}% | " +
                      $"superGiftChance={Mathf.Clamp(superGiftProbabilityPercent, 0, 100)}% | " +
                      $"superGiftThreshold={Mathf.Max(50, simulatedSuperGiftThresholdCoins)} coins | " +
                      $"extraGiftsPerRepeatViewer={minAdditionalGiftsPerRepeatViewer}-{Mathf.Max(minAdditionalGiftsPerRepeatViewer, maxAdditionalGiftsPerRepeatViewer)}"
                    : $"QUEUE TEST START | FULL SOCIAL | cycles={Mathf.Max(1, numberOfCycles)}",
                this
            );
        }
    }

    [ContextMenu("Stop Simulation")]
    public void StopSimulation()
    {
        if (running && runMixedTrafficTest)
            LogMixedTrafficSummary("STOPPED");

        running = false;

        if (simulationRoutine != null)
        {
            StopCoroutine(simulationRoutine);
            simulationRoutine = null;
        }

        Debug.Log("QUEUE TEST SIMULATION STOPPED", this);
    }

    private IEnumerator RunSimulation()
    {
        int totalCycles = Mathf.Max(1, numberOfCycles);

        // The recommended mode keeps all three requested event types active
        // throughout the run. It deliberately does not preload dozens of gifts
        // before letters begin, and it does not end when a word is solved.
        if (runMixedTrafficTest)
        {
            yield return MixedTrafficPhase();
            FinishSimulation("MIXED TRAFFIC");
            yield break;
        }

        if (lettersAndGiftsOnly)
        {
            // Run Garden gifts FIRST so plant creation and growth can be
            // verified immediately, without waiting for the letter traffic.
            if (running && runGardenGiftTests)
                yield return GardenGiftTestPhase();

            if (!running)
            {
                FinishSimulation("PURE GAME - STOPPED DURING GARDEN TEST");
                yield break;
            }

            for (int cycle = 1; cycle <= totalCycles && running; cycle++)
            {
                Debug.Log(
                    $"QUEUE TEST | CYCLE {cycle}/{totalCycles} | LETTERS ONLY",
                    this
                );

                yield return LettersOnlyPhase();

                if (!running)
                    break;

                if (cycle < totalCycles && pauseAfterFinalPhase > 0f)
                    yield return new WaitForSeconds(pauseAfterFinalPhase);
            }

            FinishSimulation("PURE GAME");
            yield break;
        }

        int targetWordGuessCycle = ResolveWordGuessCycle(totalCycles);

        for (int cycle = 1; cycle <= totalCycles && running; cycle++)
        {
            Debug.Log($"QUEUE TEST | CYCLE {cycle}/{totalCycles} | LETTER BURST", this);
            yield return LetterBurst(lettersPerBurst);

            if (!running)
                break;

            Debug.Log($"QUEUE TEST | CYCLE {cycle} | SOCIAL PAUSE/FLOOD", this);
            yield return SocialPhase();

            if (!running)
                break;

            if (testWordGuesses && cycle == targetWordGuessCycle)
            {
                Debug.Log($"QUEUE TEST | CYCLE {cycle} | WORD GUESS TEST", this);
                yield return WordGuessTestPhase();

                if (!running)
                    break;
            }

            Debug.Log($"QUEUE TEST | CYCLE {cycle} | LETTERS RESUME", this);
            yield return LetterBurst(lettersPerBurst);

            if (!running)
                break;

            if (pauseAfterFinalPhase > 0f)
                yield return new WaitForSeconds(pauseAfterFinalPhase);
        }

        FinishSimulation("FULL SOCIAL");
    }

    /// <summary>
    /// Continuous mixed test for the real event path:
    /// 50% letters, 25% comments and 25% gifts.
    /// When a round ends, letters pause rather than being sent into a non-playing
    /// WordGame. Comments and gifts continue during the transition, then letters
    /// automatically resume as soon as HangmanUI starts the next round.
    /// </summary>
    /// <summary>
    /// Long-running mixed traffic test:
    /// 50% letters, 25% comments and 25% gifts while a round is active.
    /// Letters are never sent while WordGame is Waiting/Won/Lost. Their slots
    /// become social traffic during transitions, and letter sending resumes
    /// automatically as soon as the next round is Playing.
    /// </summary>
    private IEnumerator MixedTrafficPhase()
    {
        if (bridge == null || wordGame == null)
        {
            Debug.LogError(
                "QUEUE TEST MIXED TRAFFIC ABORTED -> TikTokBridge or WordGame is missing.",
                this
            );
            yield break;
        }

        float interval = GetEffectiveMixedTrafficInterval();
        int summaryEvery = mixedTrafficProfile == MixedTrafficProfile.Sustainable
            ? Mathf.Max(1, sustainableProgressLogEvery)
            : Mathf.Max(1, mixedTrafficEventCount);

        mixedLettersSent = 0;
        mixedGiftsSent = 0;
        mixedCommentsSent = 0;
        mixedRoundWaitEventsSent = 0;
        mixedRoundsObserved = 0;
        mixedTotalEventsSent = 0;
        intentCoverageMessagesSent = 0;
        intentCoverageChatSent = 0;
        intentCoverageLetterSent = 0;
        intentCoverageWordSent = 0;
        intentCoverageUncertainSent = 0;
        naturalWordGuessTestRounds = 0;
        intentCoverageIndex = 0;

        int slot = 0;
        int transitionSocialPulse = 0;
        int eventsSinceSummary = 0;

        bool wasPlaying = wordGame.State == HangmanGameState.Playing;
        string lastRoundWord = wasPlaying ? wordGame.CurrentWord : string.Empty;

        if (wasPlaying)
        {
            mixedRoundsObserved = 1;
            Debug.Log(
                $"QUEUE TEST MIXED TRAFFIC ROUND ACTIVE | round={mixedRoundsObserved} | " +
                $"word=[{lastRoundWord}]",
                this
            );
        }

        Debug.Log(
            "QUEUE TEST MIXED TRAFFIC START -> " +
            $"profile={mixedTrafficProfile} | progressLogEvery={summaryEvery} events | " +
            $"interval={interval:0.00}s | " +
            $"superGiftChance={GetEffectiveMixedTrafficSuperGiftChance()}% | " +
            "activeRoundRatio=2 letters : 1 comment : 1 gift | " +
            $"intentCoverage={runIntentCoverageInMixedTraffic} cases={IntentCoverageCases.Length} repeat={repeatIntentCoverage} | " +
            $"naturalWordGuessEveryRounds={naturalWordGuessTestEveryRounds} | " +
            "transition=comments+gifts only | lifetime=until manually stopped",
            this
        );

        // This loop intentionally has no event-count exit condition. The old
        // fixed 180-event loop finished while the first word was still active,
        // so no traffic was sent when the next round eventually started.
        while (running)
        {
            bool isPlaying = wordGame.State == HangmanGameState.Playing;
            string currentWord = isPlaying ? wordGame.CurrentWord : string.Empty;

            bool newRoundStarted =
                isPlaying &&
                (!wasPlaying ||
                 !string.Equals(currentWord, lastRoundWord, StringComparison.Ordinal));

            if (newRoundStarted)
            {
                mixedRoundsObserved++;
                Debug.Log(
                    $"QUEUE TEST MIXED TRAFFIC ROUND RESUMED | round={mixedRoundsObserved} | " +
                    $"word=[{currentWord}] | letters resumed",
                    this
                );
            }

            if (newRoundStarted &&
                naturalWordGuessTestEveryRounds > 0 &&
                mixedRoundsObserved > 1 &&
                mixedRoundsObserved % naturalWordGuessTestEveryRounds == 0 &&
                naturalWordGuessTestRounds < mixedRoundsObserved / naturalWordGuessTestEveryRounds)
            {
                yield return NaturalWordGuessTestPhase();
            }

            if (!isPlaying && wasPlaying)
            {
                Debug.Log(
                    "QUEUE TEST MIXED TRAFFIC ROUND ENDED | " +
                    $"word=[{lastRoundWord}] | letters paused; comments/gifts continue",
                    this
                );
            }

            // Sequence while Playing: LETTER, COMMENT, LETTER, GIFT.
            // A letter slot is replaced with a comment/gift while the game is
            // between rounds; it is not buffered and cannot leak into next round.
            if (slot == 0 || slot == 2)
            {
                if (isPlaying)
                {
                    string username = NextMixedUser();
                    char letter = NextLetter();

                    SendLetterWithAvatar(username, letter);
                    mixedLettersSent++;

                    Debug.Log(
                        $"QUEUE TEST MIXED EVENT | total={mixedTotalEventsSent + 1} | " +
                        $"type=LETTER | @{username} -> {letter} | round={mixedRoundsObserved}",
                        this
                    );
                }
                else
                {
                    SendTransitionSocialEvent(ref transitionSocialPulse);
                }
            }
            else if (slot == 1)
            {
                string username = NextMixedUser();
                bool sentCoverageCase =
                    isPlaying && runIntentCoverageInMixedTraffic &&
                    (repeatIntentCoverage || intentCoverageIndex < IntentCoverageCases.Length);

                if (sentCoverageCase)
                    SendIntentCoverageComment(username);
                else
                    SendComment(username);

                mixedCommentsSent++;

                Debug.Log(
                    $"QUEUE TEST MIXED EVENT | total={mixedTotalEventsSent + 1} | " +
                    $"type={(sentCoverageCase ? "INTENT_COVERAGE_COMMENT" : "COMMENT")} | @{username}",
                    this
                );
            }
            else
            {
                string username = NextMixedUser();
                SendGift(
                    username,
                    isPlaying ? "MIXED TRAFFIC" : "ROUND TRANSITION",
                    mixedGiftsSent + 1,
                    0
                );
                mixedGiftsSent++;

                Debug.Log(
                    $"QUEUE TEST MIXED EVENT | total={mixedTotalEventsSent + 1} | " +
                    $"type=GIFT | @{username} | roundState={wordGame.State}",
                    this
                );
            }

            mixedTotalEventsSent++;
            eventsSinceSummary++;

            if (eventsSinceSummary >= summaryEvery)
            {
                LogMixedTrafficSummary("PROGRESS");
                eventsSinceSummary = 0;
            }

            wasPlaying = isPlaying;
            if (isPlaying)
                lastRoundWord = currentWord;

            slot = (slot + 1) % 4;
            yield return new WaitForSeconds(interval);
        }

        LogMixedTrafficSummary("ENDED");
    }

    private void SendTransitionSocialEvent(ref int transitionSocialPulse)
    {
        string username = NextMixedUser();

        if ((transitionSocialPulse % 2) == 0)
        {
            SendComment(username);
            mixedCommentsSent++;
        }
        else
        {
            SendGift(
                username,
                "ROUND TRANSITION",
                mixedGiftsSent + 1,
                0
            );
            mixedGiftsSent++;
        }

        transitionSocialPulse++;
        mixedRoundWaitEventsSent++;
    }

    private void LogMixedTrafficSummary(string reason)
    {
        Debug.Log(
            $"QUEUE TEST MIXED TRAFFIC SUMMARY | reason={reason} | " +
            $"events={mixedTotalEventsSent} | roundsObserved={mixedRoundsObserved} | " +
            $"lettersSent={mixedLettersSent} | commentsSent={mixedCommentsSent} | " +
            $"intentCoverageMessagesSent={intentCoverageMessagesSent}/{IntentCoverageCases.Length} " +
            $"(CHAT={intentCoverageChatSent},LETTER={intentCoverageLetterSent},WORD={intentCoverageWordSent},UNCERTAIN={intentCoverageUncertainSent}) | " +
            $"naturalWordGuessTestRounds={naturalWordGuessTestRounds} | " +
            $"giftsSent={mixedGiftsSent} | transitionSocialEvents={mixedRoundWaitEventsSent} | " +
            $"profile={mixedTrafficProfile} interval={GetEffectiveMixedTrafficInterval():0.00}s " +
            $"superGiftChance={GetEffectiveMixedTrafficSuperGiftChance()}% | running={running}",
            this
        );
    }

    private string NextMixedUser()
    {
        if (simulatedViewers.Count == 0)
            GenerateRandomViewerNames();

        if (simulatedViewers.Count == 0)
            return "viewer_test";

        // Random selection lets the same simulated people produce different
        // event types during one run, instead of assigning one event type to
        // each fixed position in a rotating viewer list.
        return simulatedViewers[
            UnityEngine.Random.Range(0, simulatedViewers.Count)
        ];
    }

    private void FinishSimulation(string mode)
    {
        Debug.Log($"QUEUE TEST SIMULATION FINISHED | {mode}", this);
        running = false;
        simulationRoutine = null;
    }

    private IEnumerator LettersOnlyPhase()
    {
        int count = Mathf.Max(1, gameOnlyEventsPerCycle);

        for (int i = 0; i < count && running; i++)
        {
            string username = NextUser();
            char letter = NextLetter();

            SendLetterWithAvatar(username, letter);
            yield return new WaitForSeconds(gameOnlyInterval);
        }
    }

    private IEnumerator GardenGiftTestPhase()
    {
        giftSequenceIndex = 0;

        int uniqueViewersProcessed = 0;
        int repeatViewers = 0;
        int additionalGiftEvents = 0;
        int totalGiftEvents = 0;
        int superGiftEvents = 0;

        int minExtra = Mathf.Max(1, minAdditionalGiftsPerRepeatViewer);
        int maxExtra = Mathf.Max(minExtra, maxAdditionalGiftsPerRepeatViewer);
        int repeatChance = allowRepeatGifts
            ? Mathf.Clamp(repeatGiftProbabilityPercent, 0, 100)
            : 0;
        float effectiveGiftInterval = GetEffectiveGardenGiftInterval();

        Debug.Log(
            "GARDEN TEST | START | supplied TikTok profiles + generated overflow | varied gifts | bridge-only processing | " +
            $"giftInterval={effectiveGiftInterval:0.00}s",
            this
        );

        if (testDifferentViewers)
        {
            Debug.Log(
                $"GARDEN TEST | VIEWER BATCH | uniqueUsers={simulatedViewers.Count} | " +
                $"giftTypes={RegularSimulatedGifts.Length + SuperSimulatedGiftTemplates.Length} | " +
                $"superGiftChance={Mathf.Clamp(superGiftProbabilityPercent, 0, 100)}% | " +
                $"superGiftThreshold={Mathf.Max(50, simulatedSuperGiftThresholdCoins)} coins | " +
                $"repeatChance={repeatChance}% | extraGiftsRange={minExtra}-{maxExtra}",
                this
            );

            // Pass 1: every simulated viewer sends exactly one initial gift.
            // This creates or updates all viewer identities before any repeats.
            for (int i = 0; i < simulatedViewers.Count && running; i++)
            {
                string username = simulatedViewers[i];
                if (SendGift(username, "FIRST GIFT", i + 1, simulatedViewers.Count))
                    superGiftEvents++;

                uniqueViewersProcessed++;
                totalGiftEvents++;

                if (effectiveGiftInterval > 0f)
                    yield return new WaitForSeconds(effectiveGiftInterval);
            }

            // Pass 2: independently select a random subset of the same viewers.
            // Selected viewers send a random number of extra gifts; the rest
            // keep only their first gift. The exact subset changes every run.
            for (int i = 0; i < simulatedViewers.Count && running; i++)
            {
                if (repeatChance <= 0 || UnityEngine.Random.Range(0, 100) >= repeatChance)
                    continue;

                string username = simulatedViewers[i];
                int extraCount = UnityEngine.Random.Range(minExtra, maxExtra + 1);
                repeatViewers++;

                Debug.Log(
                    $"GARDEN TEST | REPEAT VIEWER SELECTED | user=@{username} | " +
                    $"extraGifts={extraCount}",
                    this
                );

                for (int extra = 1; extra <= extraCount && running; extra++)
                {
                    if (SendGift(username, "REPEAT GIFT", extra, extraCount))
                        superGiftEvents++;

                    additionalGiftEvents++;
                    totalGiftEvents++;

                    if (effectiveGiftInterval > 0f)
                        yield return new WaitForSeconds(effectiveGiftInterval);
                }
            }
        }

        Debug.Log(
            $"GARDEN TEST | VIEWER BATCH COMPLETE | uniqueViewers={uniqueViewersProcessed} | " +
            $"repeatViewers={repeatViewers} | additionalGifts={additionalGiftEvents} | " +
            $"totalGiftEvents={totalGiftEvents} | superGiftEvents={superGiftEvents} | " +
            $"regularGiftEvents={totalGiftEvents - superGiftEvents}",
            this
        );

        Debug.Log("GARDEN TEST | COMPLETE", this);
    }

    private bool SendGift(string username, string scenario, int index, int total)
    {
        if (bridge == null)
        {
            Debug.LogError("GARDEN TEST: TikTokBridge is unavailable.", this);
            return false;
        }

        SimulatedGift gift = NextSimulatedGift();
        int threshold = Mathf.Max(50, simulatedSuperGiftThresholdCoins);
        bool isSuperGift = gift.Coins >= threshold;

        // Send only the event data. TikTokBridge owns all gift, coin, minute,
        // avatar and Live Garden processing. A count of 1 represents one
        // already-finalized gift event in this simulator.
        object simulatedSender = CreateSimulatedTikTokSender(username);

        bridge.ReceiveGift(
            username,
            gift.Name,
            gift.Coins,
            1,
            simulatedSender
        );

        string progressLabel = total > 0
            ? $"{index}/{total}"
            : $"event={index}";

        Debug.Log(
            $"QUEUE TEST GIFT | scenario={scenario} | {progressLabel} | " +
            $"user={GetViewerLabel(username)} | gift={gift.Name} | coins={gift.Coins} | " +
            $"superGift={isSuperGift} (threshold={threshold}) | " +
            $"avatar={GetAvatarSourceLabel(username, simulatedSender != null)}",
            this
        );

        return isSuperGift;
    }

    private object CreateSimulatedTikTokSender(string username)
    {
        if (!simulateProfileAvatars || string.IsNullOrWhiteSpace(username))
            return null;

        string avatarUrl;

        if (useRealTikTokProfilePhotos && realProfileUsernames.Contains(username))
        {
            // This endpoint returns image bytes directly, so the existing
            // GardenAvatarUrlResolver -> TikTokBridge -> GardenAvatarLoader
            // pipeline can download the real public TikTok profile photo.
            avatarUrl = "https://avatarsapi.com/tiktok/" +
                        Uri.EscapeDataString(username) +
                        "?size=1000";
        }
        else
        {
            // Extra viewers beyond the supplied real-profile list (or random
            // mode) keep deterministic generated avatars for load testing.
            avatarUrl = SimulatedAvatarUrlPrefix +
                        Uri.EscapeDataString(username) +
                        "&size=128";
        }

        return new SimulatedTikTokSender(avatarUrl);
    }

    private string GetViewerLabel(string username)
    {
        if (realProfileDisplayNames.TryGetValue(username, out string displayName))
            return displayName + " (@" + username + ")";

        return "@" + username;
    }

    private string GetAvatarSourceLabel(string username, bool avatarEnabled)
    {
        if (!avatarEnabled)
            return "DISABLED";

        return useRealTikTokProfilePhotos && realProfileUsernames.Contains(username)
            ? "REAL_TIKTOK_PROFILE"
            : "GENERATED_TEST_AVATAR";
    }

    private float GetEffectiveMixedTrafficInterval()
    {
        return mixedTrafficProfile == MixedTrafficProfile.Sustainable
            ? Mathf.Max(1f, sustainableTrafficInterval)
            : Mathf.Max(0.05f, mixedTrafficInterval);
    }

    private int GetEffectiveMixedTrafficSuperGiftChance()
    {
        int configuredChance =
            runMixedTrafficTest && mixedTrafficProfile == MixedTrafficProfile.Sustainable
                ? sustainableSuperGiftProbabilityPercent
                : superGiftProbabilityPercent;

        return Mathf.Clamp(configuredChance, 0, 100);
    }

    private SimulatedGift NextSimulatedGift()
    {
        int threshold = Mathf.Max(50, simulatedSuperGiftThresholdCoins);
        int superChance = GetEffectiveMixedTrafficSuperGiftChance();
        bool chooseSuperGift = UnityEngine.Random.Range(0, 100) < superChance;

        if (chooseSuperGift && SuperSimulatedGiftTemplates != null &&
            SuperSimulatedGiftTemplates.Length > 0)
        {
            SimulatedGift template = SuperSimulatedGiftTemplates[
                UnityEngine.Random.Range(0, SuperSimulatedGiftTemplates.Length)
            ];

            // Make the simulated coin value respect the configured HOF threshold,
            // even when the threshold is raised above the default 50 coins.
            int coins = Mathf.Max(template.Coins, threshold);
            giftSequenceIndex++;
            return new SimulatedGift(template.Name, coins);
        }

        if (RegularSimulatedGifts == null || RegularSimulatedGifts.Length == 0)
            return new SimulatedGift("Test Gift", 1);

        SimulatedGift regular = RegularSimulatedGifts[
            UnityEngine.Random.Range(0, RegularSimulatedGifts.Length)
        ];

        giftSequenceIndex++;
        return regular;
    }

    private float GetEffectiveGardenGiftInterval()
    {
        // The anonymous AvatarsAPI tier is limited to 50 fresh lookups/day and
        // 120 fresh lookups/minute. Use a conservative request spacing when
        // requesting the supplied real TikTok profiles.
        if (simulateProfileAvatars && useRealTikTokProfilePhotos)
            return Mathf.Max(0.6f, gardenGiftInterval);

        return gardenGiftInterval;
    }

    private int ResolveWordGuessCycle(int totalCycles)
    {
        if (wordGuessTestCycle >= 1)
            return Mathf.Clamp(wordGuessTestCycle, 1, totalCycles);

        return Mathf.Clamp(Mathf.CeilToInt(totalCycles / 2f), 1, totalCycles);
    }

    /// <summary>
    /// Sends the letter together with the same sender/avatar metadata used by
    /// the gift test. The two-argument bridge overload intentionally has no
    /// sender model, so using it here would lose the avatar before HangmanUI
    /// can associate the first submitter with the revealed letter.
    /// </summary>
    private void SendLetterWithAvatar(string username, char letter)
    {
        if (bridge == null)
            return;

        object simulatedSender = CreateSimulatedTikTokSender(username);
        bridge.ReceiveChatMessage(
            username,
            letter.ToString(),
            simulatedSender
        );

        Debug.Log(
            $"QUEUE TEST LETTER | {username} -> {letter} | " +
            $"avatar={GetAvatarSourceLabel(username, simulatedSender != null)}",
            this
        );
    }

    private IEnumerator LetterBurst(int count)
    {
        for (int i = 0; i < Mathf.Max(1, count) && running; i++)
        {
            string username = NextUser();
            char letter = NextLetter();

            SendLetterWithAvatar(username, letter);

            yield return new WaitForSeconds(letterInterval);
        }
    }

    private IEnumerator SocialPhase()
    {
        if (pauseBetweenPhases > 0f)
            yield return new WaitForSeconds(pauseBetweenPhases);

        for (int i = 1; i <= socialEventsPerPhase && running; i++)
        {
            string username = NextUser();

            if (commentsEvery > 0 && i % commentsEvery == 0)
                SendComment(username);
            else if (joinsEvery > 0 && i % joinsEvery == 0)
                SendJoin(username);
            else if (heartsEvery > 0 && i % heartsEvery == 0)
                SendHeart(username);
            else if (giftsEvery > 0 && i % giftsEvery == 0)
                SendGift(username, "SOCIAL MIX", i, socialEventsPerPhase);
            else
                SendComment(username);

            yield return new WaitForSeconds(socialInterval);
        }
    }

    private IEnumerator WordGuessTestPhase()
    {
        if (wordGame == null)
            yield break;

        string currentWord = wordGame.CurrentWord;

        if (string.IsNullOrWhiteSpace(currentWord))
        {
            Debug.LogWarning("QUEUE TEST WORD GUESS: no current word available.", this);
            yield break;
        }

        Debug.Log($"QUEUE TEST WORD GUESS | current=[{currentWord}]", this);

        int sentWrong = 0;

        for (int i = 0; i < wrongWordGuessesPerTest && running; i++)
        {
            string wrongGuess = GetWrongGuess(currentWord, i);
            SendWordGuess(NextUser(), wrongGuess, false);
            sentWrong++;

            yield return new WaitForSeconds(wordGuessInterval);
        }

        if (!running)
            yield break;

        if (pauseBeforeCorrectWord > 0f)
            yield return new WaitForSeconds(pauseBeforeCorrectWord);

        if (!running)
            yield break;

        currentWord = wordGame.CurrentWord;

        if (wordGame.State != HangmanGameState.Playing)
        {
            Debug.LogWarning(
                "QUEUE TEST WORD GUESS: round is no longer Playing; correct guess skipped.",
                this
            );
            yield break;
        }

        SendWordGuess(NextUser(), currentWord, true);

        Debug.Log(
            $"QUEUE TEST WORD GUESS SUMMARY | wrongSent={sentWrong} | correctSent=1 | word=[{currentWord}]",
            this
        );
    }

    private void SendWordGuess(string username, string guessedWord, bool expectedCorrect)
    {
        if (bridge == null)
            return;

        string command = $"!chute {guessedWord}";
        bridge.ReceiveChatMessage(username, command);

        Debug.Log(
            $"QUEUE TEST WORD GUESS | {username} -> {command} | " +
            $"expected={(expectedCorrect ? "CORRECT" : "WRONG")}",
            this
        );
    }

    private string GetWrongGuess(string currentWord, int wrongIndex)
    {
        string normalizedCurrent = NormalizeForComparison(currentWord);

        if (wrongWordGuesses != null && wrongWordGuesses.Length > 0)
        {
            for (int offset = 0; offset < wrongWordGuesses.Length; offset++)
            {
                string candidate = wrongWordGuesses[
                    (wrongIndex + offset) % wrongWordGuesses.Length
                ];

                if (string.IsNullOrWhiteSpace(candidate))
                    continue;

                if (NormalizeForComparison(candidate) != normalizedCurrent)
                    return candidate.Trim();
            }
        }

        string[] fallback = { "banana", "computador", "cachorro", "castelo", "montanha" };

        foreach (string candidate in fallback)
        {
            if (NormalizeForComparison(candidate) != normalizedCurrent)
                return candidate;
        }

        return "zzzzzz";
    }

    private string NormalizeForComparison(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        string normalized = value.Trim().Normalize(NormalizationForm.FormD);
        StringBuilder builder = new StringBuilder(normalized.Length);

        foreach (char character in normalized)
        {
            UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(character);

            if (category == UnicodeCategory.NonSpacingMark)
                continue;

            if (char.IsLetterOrDigit(character))
                builder.Append(char.ToUpperInvariant(character));
        }

        return builder.ToString();
    }

    private string GetNextSimulatedComment()
    {
        bool useCustom = useCustomCommentList &&
                         customComments != null &&
                         customComments.Length > 0;
        string[] pool = useCustom ? customComments : RealisticLiveComments;

        if (pool == null || pool.Length == 0)
            return "Oi, cheguei agora! Como funciona a live?";

        if (commentShuffleBagPoolSize != pool.Length ||
            commentShuffleBagUsesCustomList != useCustom ||
            commentShuffleBag.Count == 0)
        {
            RefillCommentShuffleBag(pool.Length, useCustom);
        }

        int selectedIndex = commentShuffleBag[0];
        commentShuffleBag.RemoveAt(0);
        lastCommentIndex = selectedIndex;
        return pool[selectedIndex];
    }

    private void RefillCommentShuffleBag(int poolLength, bool usesCustomList)
    {
        commentShuffleBag.Clear();
        for (int i = 0; i < poolLength; i++)
            commentShuffleBag.Add(i);

        // Fisher-Yates shuffle: each comment appears once per complete cycle.
        for (int i = commentShuffleBag.Count - 1; i > 0; i--)
        {
            int swapIndex = UnityEngine.Random.Range(0, i + 1);
            int temporary = commentShuffleBag[i];
            commentShuffleBag[i] = commentShuffleBag[swapIndex];
            commentShuffleBag[swapIndex] = temporary;
        }

        // Avoid repeating the final comment from the previous cycle as the
        // first comment of the next cycle whenever at least two entries exist.
        if (commentShuffleBag.Count > 1 &&
            lastCommentIndex >= 0 &&
            commentShuffleBag[0] == lastCommentIndex)
        {
            int temporary = commentShuffleBag[0];
            commentShuffleBag[0] = commentShuffleBag[1];
            commentShuffleBag[1] = temporary;
        }

        commentShuffleBagPoolSize = poolLength;
        commentShuffleBagUsesCustomList = usesCustomList;
    }

    private void SendIntentCoverageComment(string username)
    {
        if (bridge == null || IntentCoverageCases == null || IntentCoverageCases.Length == 0)
        {
            SendComment(username);
            return;
        }

        if (intentCoverageIndex >= IntentCoverageCases.Length)
        {
            if (!repeatIntentCoverage)
            {
                SendComment(username);
                return;
            }

            intentCoverageIndex = 0;
        }

        IntentCoverageCase testCase = IntentCoverageCases[intentCoverageIndex];
        intentCoverageIndex++;
        intentCoverageMessagesSent++;
        switch (testCase.Expected)
        {
            case "CHAT": intentCoverageChatSent++; break;
            case "LETTER_GUESS": intentCoverageLetterSent++; break;
            case "WORD_GUESS": intentCoverageWordSent++; break;
            case "UNCERTAIN_LLM": intentCoverageUncertainSent++; break;
        }

        object simulatedSender = CreateSimulatedTikTokSender(username);
        bridge.ReceiveChatMessage(username, testCase.Message, simulatedSender);

        Debug.Log(
            $"QUEUE TEST INTENT CASE | index={intentCoverageIndex}/{IntentCoverageCases.Length} | " +
            $"expected={testCase.Expected} | @{username} -> {testCase.Message} | " +
            $"avatar={GetAvatarSourceLabel(username, simulatedSender != null)}",
            this
        );

        if (intentCoverageIndex == IntentCoverageCases.Length)
        {
            Debug.Log(
                $"QUEUE TEST INTENT COVERAGE COMPLETE | sent={intentCoverageMessagesSent} | " +
                "next comment slots return to realistic live-chat messages",
                this
            );
        }
    }

    private IEnumerator NaturalWordGuessTestPhase()
    {
        if (bridge == null || wordGame == null || wordGame.State != HangmanGameState.Playing)
            yield break;

        string currentWord = wordGame.CurrentWord;
        if (string.IsNullOrWhiteSpace(currentWord))
            yield break;

        naturalWordGuessTestRounds++;
        Debug.Log(
            $"QUEUE TEST NATURAL WORD GUESS START | round={mixedRoundsObserved} | " +
            $"word=[{currentWord}] | wrongGuesses=2 then correctGuess=1",
            this
        );

        for (int i = 0; i < 2 && running; i++)
        {
            if (wordGame.State != HangmanGameState.Playing)
                yield break;

            string wrongGuess = GetWrongGuess(wordGame.CurrentWord, i);
            string message = i == 0
                ? $"Acho que é um {wrongGuess}"
                : $"A palavra é {wrongGuess}";
            SendNaturalWordGuess(NextMixedUser(), message, false);
            yield return new WaitForSeconds(Mathf.Max(0.25f, wordGuessInterval));
        }

        if (!running || wordGame.State != HangmanGameState.Playing)
            yield break;

        currentWord = wordGame.CurrentWord;
        SendNaturalWordGuess(
            NextMixedUser(),
            $"A palavra é {currentWord}",
            true
        );

        Debug.Log(
            $"QUEUE TEST NATURAL WORD GUESS COMPLETE | round={mixedRoundsObserved} | " +
            $"correctWord=[{currentWord}]",
            this
        );
    }

    private void SendNaturalWordGuess(string username, string message, bool expectedCorrect)
    {
        if (bridge == null)
            return;

        object simulatedSender = CreateSimulatedTikTokSender(username);
        bridge.ReceiveChatMessage(username, message, simulatedSender);

        Debug.Log(
            $"QUEUE TEST NATURAL WORD GUESS | @{username} -> {message} | " +
            $"expected={(expectedCorrect ? "CORRECT" : "WRONG")}",
            this
        );
    }

    private void SendComment(string username)
    {
        string message = GetNextSimulatedComment();

        // Pass a simulated TikTok sender with the same Avatar URL metadata
        // used by the existing letter/gift tests. TikTokBridge then registers
        // this URL against the exact username/comment pair for Tandus' caption.
        object simulatedSender = CreateSimulatedTikTokSender(username);
        bridge.ReceiveChatMessage(username, message, simulatedSender);

        Debug.Log(
            $"QUEUE TEST COMMENT | {username} | chars={message.Length} -> {message} | " +
            $"avatar={GetAvatarSourceLabel(username, simulatedSender != null)}",
            this
        );
    }

    private void SendJoin(string username)
    {
        bridge.ReceiveJoin(username);
        Debug.Log($"QUEUE TEST JOIN | {username}", this);
    }

    private void SendHeart(string username)
    {
        bridge.ReceiveHeart(username);
        Debug.Log($"QUEUE TEST HEART | {username}", this);
    }

    private char NextLetter()
    {
        if (string.IsNullOrWhiteSpace(letters))
            return 'A';

        char result = char.ToUpperInvariant(letters[letterIndex % letters.Length]);
        letterIndex++;
        return result;
    }

    private void GenerateRandomViewerNames()
    {
        simulatedViewers.Clear();
        realProfileUsernames.Clear();
        realProfileDisplayNames.Clear();

        int requested = Mathf.Clamp(differentViewerCount, 1, 1000);
        HashSet<string> uniqueUsernames =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Add a randomized subset of the supplied real TikTok profiles first.
        if (useRealTikTokProfilePhotos)
        {
            List<RealTikTokProfile> profiles =
                new List<RealTikTokProfile>(RealTikTokProfiles);

            for (int i = profiles.Count - 1; i > 0; i--)
            {
                int j = UnityEngine.Random.Range(0, i + 1);
                RealTikTokProfile temp = profiles[i];
                profiles[i] = profiles[j];
                profiles[j] = temp;
            }

            int realCount = Mathf.Min(requested, profiles.Count);
            for (int i = 0; i < realCount; i++)
            {
                RealTikTokProfile profile = profiles[i];
                if (!uniqueUsernames.Add(profile.Username))
                    continue;

                simulatedViewers.Add(profile.Username);
                realProfileUsernames.Add(profile.Username);
                realProfileDisplayNames[profile.Username] = profile.DisplayName;
            }

            if (requested > profiles.Count)
            {
                Debug.LogWarning(
                    $"QUEUE TEST USERS | requested={requested}, realTikTokProfiles={profiles.Count}. " +
                    $"The remaining {requested - profiles.Count} viewers will use generated test avatars.",
                    this
                );
            }
        }

        // Fill the requested count with unique generated names. This retains
        // the old 100/500/1000-viewer load test while using real photos for
        // every supplied TikTok handle.
        List<string> candidates =
            new List<string>(FirstNames.Length * LastNames.Length);

        for (int first = 0; first < FirstNames.Length; first++)
        {
            for (int last = 0; last < LastNames.Length; last++)
            {
                string fullName = FirstNames[first] + " " + LastNames[last];
                if (!uniqueUsernames.Contains(fullName))
                    candidates.Add(fullName);
            }
        }

        for (int i = candidates.Count - 1; i > 0; i--)
        {
            int j = UnityEngine.Random.Range(0, i + 1);
            string temp = candidates[i];
            candidates[i] = candidates[j];
            candidates[j] = temp;
        }

        int candidateIndex = 0;
        while (simulatedViewers.Count < requested &&
               candidateIndex < candidates.Count)
        {
            string username = candidates[candidateIndex++];
            if (uniqueUsernames.Add(username))
                simulatedViewers.Add(username);
        }

        Debug.Log(
            $"QUEUE TEST USERS GENERATED | total={simulatedViewers.Count} | " +
            $"realTikTokProfiles={realProfileUsernames.Count} | " +
            $"generatedProfiles={simulatedViewers.Count - realProfileUsernames.Count} | " +
            "unique=true | randomized=true",
            this
        );
    }

    private string NextUser()
    {
        if (simulatedViewers.Count == 0)
            GenerateRandomViewerNames();

        string result = simulatedViewers[userIndex % simulatedViewers.Count];
        userIndex++;
        return result;
    }

    private void OnDestroy()
    {
        StopSimulation();
    }
}

}
