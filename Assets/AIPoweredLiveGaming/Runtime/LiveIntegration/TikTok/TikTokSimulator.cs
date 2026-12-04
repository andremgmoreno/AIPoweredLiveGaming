namespace AIPoweredLiveGaming
{
using System.Collections;
using UnityEngine;

public class TikTokSimulator : MonoBehaviour
{
    [Header("Simulation")]
    [SerializeField] private bool simulateOnStart = false;

    [Tooltip("Se verdadeiro, a simulação continua indefinidamente.")]
    [SerializeField] private bool loopSimulation = true;

    [Tooltip("Começa com esta pausa entre eventos.")]
    [SerializeField] private float startDelay = 3.0f;

    [Tooltip("Vai chegando até esta pausa conforme a carga aumenta.")]
    [SerializeField] private float minimumDelay = 0.15f;

    [Tooltip("Tempo total aproximado para chegar da carga inicial até a carga máxima.")]
    [SerializeField] private float rampUpDuration = 90f;

    [Header("Event Mix")]
    [Range(0f, 1f)]
    [SerializeField] private float letterChance = 0.30f;

    [Range(0f, 1f)]
    [SerializeField] private float commentChance = 0.35f;

    [Range(0f, 1f)]
    [SerializeField] private float wordGuessChance = 0.10f;

    [Range(0f, 1f)]
    [SerializeField] private float heartChance = 0.15f;

    [Range(0f, 1f)]
    [SerializeField] private float giftChance = 0.15f;

    [Header("Burst")]
    [Tooltip("Permite mandar pequenos bursts quando o chat fica rápido.")]
    [SerializeField] private bool allowBursts = true;

    [Tooltip("Chance de ocorrer um burst.")]
    [Range(0f, 1f)]
    [SerializeField] private float burstChance = 0.20f;

    [SerializeField] private int minimumBurstEvents = 2;
    [SerializeField] private int maximumBurstEvents = 5;

    private TikTokBridge bridge;
    private Coroutine simulationCoroutine;

    private float simulationTime;
    private int totalEvents;

    // =========================================================
    // TEST DATA
    // =========================================================

    private readonly string[] usernames =
    {
        "Ana",
        "Joao",
        "Carmen",
        "Pedro",
        "Anitta",
        "Rita",
        "Lucas",
        "Maria",
        "Bruno",
        "Julia",
        "Carlos",
        "Fernanda",
        "Gabi",
        "Rafael",
        "Bia",
        "Leo",
        "Marina",
        "Diego",
        "Nina",
        "Caio"
    };

    private readonly string[] letters =
    {
        "A",
        "B",
        "C",
        "D",
        "E",
        "F",
        "G",
        "H",
        "I",
        "J",
        "K",
        "L",
        "M",
        "N",
        "O",
        "P",
        "R",
        "S",
        "T",
        "U",
        "V",
        "W",
        "X",
        "Y",
        "Z"
    };

    private readonly string[] comments =
    {
        // --- Chat / game ---
        "Oi AI-Powered Live Gaming!",
        "Bom dia!",
        "Boa tarde, pessoal!",
        "Boa noite!",
        "Vamos!",
        "Bora!",
        "Essa eu sei!",
        "Qual sera a palavra?",
        "Essa ta facil!",
        "Essa ta dificil!",
        "Tem certeza?",
        "Manda outra!",
        "Quero ver essa!",
        "Vai Toy!",
        "Vai Tandus!",
        "Kkkkk",
        "Boa!",
        "Aeee!",
        "Nao acredito!",
        "Essa foi boa!",
        "Opa!",
        "Cheguei agora!",
        "Quem vai ganhar hoje?",
        "Tandus, ajuda a gente!",
        "Toy, escolhe uma boa!",

        // --- Perguntas sobre os personagens ---
        "Quem sao voces?",
        "Quem sao os personagens da AI-Powered Live Gaming?",
        "Quem e o Toy?",
        "Quem e o Tandus?",
        "O que e a AI-Powered Live Gaming?",
        "Qual e a historia da AI-Powered Live Gaming?",
        "Voces sao robos de verdade?",
        "Voces sao irmaos?",
        "Toy e amigo do Tandus?",
        "Tandus e um robo ou um gato?",
        "Quem criou voces?",
        "Quem fez a AI-Powered Live Gaming?",
        "Quem e o pai do Toy?",
        "Quem e o pai do Tandus?",
        "Voces tem familia?",
        "Voces moram onde?",
        "De onde voces vem?",
        "De onde voces sao?",
        "Vocês vivem juntos?",
        "Quem e o mais velho?",
        "Quem manda nessa dupla?",
        "Quem e mais inteligente?",
        "Quem e mais engraçado?",
        "Quem ganha uma briga entre voces?",
        "Qual personagem e o favorito de voces?",

        // --- Perguntas sobre a live ---
        "O que voces fazem quando nao estao jogando?",
        "Vocês jogam isso todo dia?",
        "Quanto tempo voces ficam ao vivo?",
        "Quem escolhe as palavras?",
        "Como voces sabem a resposta?",
        "Como voces aprendem as palavras?",
        "Tem outras brincadeiras alem da forca?",
        "Vai ter mais jogos da AI-Powered Live Gaming?",
        "Vai ter outros personagens?",
        "Posso mandar uma pergunta pro Tandus?",
        "Tandus, voce responde todo mundo?",
        "Toy, voce fica com vergonha?",
        "Tandus, voce sempre foi assim?",
        "Qual e a comida favorita de voces?",
        "Qual e o jogo favorito de voces?",
        "Qual personagem voces mais gostam?",
        "Quem teria mais chance de trapacear?",
        "Qual foi a palavra mais dificil?",
        "Qual foi a palavra mais facil?",
        "Vocês conseguem lembrar de quem falou com vocês?"
    };

    private readonly string[] wordGuesses =
    {
        "amor",
        "casa",
        "carro",
        "banana",
        "cachorro",
        "computador",
        "robot",
        "jogo",
        "castelo",
        "flor",
        "pizza",
        "banana",
        "gato",
        "passaro"
    };

    private readonly string[] gifts =
    {
        "Rose",
        "TikTok",
        "Heart",
        "Rose",
        "Rose"
    };

    // =========================================================
    // UNITY
    // =========================================================

    private void Awake()
    {
        FindBridge();
    }

    private void Start()
    {
        if (simulateOnStart)
            StartSimulation();
    }

    // =========================================================
    // BRIDGE
    // =========================================================

    private bool FindBridge()
    {
        if (bridge != null)
            return true;

        bridge = FindObjectOfType<TikTokBridge>();

        if (bridge == null)
        {
            Debug.LogWarning(
                "TikTokSimulator: TikTokBridge nao encontrado."
            );

            return false;
        }

        return true;
    }

    // =========================================================
    // MAIN SIMULATION
    // =========================================================

    private IEnumerator RunSimulation()
    {
        simulationTime = 0f;
        totalEvents = 0;

        Debug.Log("========================================");
        Debug.Log("TikTokSimulator: SIMULATION STARTED");
        Debug.Log("========================================");

        yield return new WaitForSecondsRealtime(1f);

        // -----------------------------------------------------
        // Inicialmente colocamos algumas pessoas entrando.
        // -----------------------------------------------------

        SendJoin("Ana");
        yield return new WaitForSecondsRealtime(1f);

        SendJoin("Joao");
        yield return new WaitForSecondsRealtime(1f);

        SendJoin("Carmen");

        // -----------------------------------------------------
        // CHAT PROGRESSIVO
        // -----------------------------------------------------

        while (loopSimulation || simulationTime < rampUpDuration)
        {
            float normalizedTime =
                Mathf.Clamp01(simulationTime / rampUpDuration);

            // Comeca lento e vai acelerando.
            float currentDelay = Mathf.Lerp(
                startDelay,
                minimumDelay,
                normalizedTime
            );

            // -------------------------------------------------
            // Event
            // -------------------------------------------------

            GenerateRandomEvent();

            // -------------------------------------------------
            // Burst
            // -------------------------------------------------

            if (allowBursts &&
                normalizedTime > 0.35f &&
                Random.value < burstChance)
            {
                int burstCount = Random.Range(
                    minimumBurstEvents,
                    maximumBurstEvents + 1
                );

                Debug.Log(
                    $"TikTokSimulator: BURST x{burstCount}"
                );

                for (int i = 0; i < burstCount; i++)
                {
                    GenerateRandomEvent();

                    yield return new WaitForSecondsRealtime(
                        Mathf.Max(0.05f, currentDelay * 0.25f)
                    );

                    simulationTime += currentDelay * 0.25f;
                }
            }

            // -------------------------------------------------
            // Wait
            // -------------------------------------------------

            yield return new WaitForSecondsRealtime(currentDelay);

            simulationTime += currentDelay;

            PrintSimulationStatus(currentDelay, normalizedTime);
        }

        Debug.Log("========================================");
        Debug.Log("TikTokSimulator: SIMULATION FINISHED");
        Debug.Log($"Total events: {totalEvents}");
        Debug.Log("========================================");

        simulationCoroutine = null;
    }

    // =========================================================
    // RANDOM EVENT
    // =========================================================

    private void GenerateRandomEvent()
    {
        float roll = Random.value;

        float accumulated = 0f;

        accumulated += letterChance;

        if (roll < accumulated)
        {
            SendRandomLetter();
            return;
        }

        accumulated += commentChance;

        if (roll < accumulated)
        {
            SendRandomComment();
            return;
        }

        accumulated += wordGuessChance;

        if (roll < accumulated)
        {
            SendRandomWordGuess();
            return;
        }

        accumulated += heartChance;

        if (roll < accumulated)
        {
            SendRandomHeart();
            return;
        }

        SendRandomGift();
    }

    // =========================================================
    // RANDOM EVENTS
    // =========================================================

    private void SendRandomLetter()
    {
        string username = RandomUsername();
        string letter = RandomLetter();

        SendChat(username, letter);
    }

    private void SendRandomComment()
    {
        string username = RandomUsername();

        string message =
            comments[Random.Range(0, comments.Length)];

        SendChat(username, message);
    }

    private void SendRandomWordGuess()
    {
        string username = RandomUsername();

        string word =
            wordGuesses[Random.Range(0, wordGuesses.Length)];

        SendChat(username, $"!chute {word}");
    }

    private void SendRandomHeart()
    {
        SendHeart(RandomUsername());
    }

    private void SendRandomGift()
    {
        string username = RandomUsername();

        string gift =
            gifts[Random.Range(0, gifts.Length)];

        SendGift(username, gift);
    }

    // =========================================================
    // PUBLIC SEND METHODS
    // =========================================================

    public void SendChat(string username, string message)
    {
        if (!FindBridge())
            return;

        bridge.ReceiveChatMessage(username, message);

        totalEvents++;

        Debug.Log(
            $"<color=cyan>TikTokSimulator CHAT:</color> " +
            $"{username} -> {message}"
        );
    }

    public void SendJoin(string username)
    {
        if (!FindBridge())
            return;

        bridge.ReceiveJoin(username);

        totalEvents++;

        Debug.Log(
            $"<color=green>TikTokSimulator JOIN:</color> " +
            $"{username}"
        );
    }

    public void SendHeart(string username)
    {
        if (!FindBridge())
            return;

        bridge.ReceiveHeart(username);

        totalEvents++;

        Debug.Log(
            $"<color=pink>TikTokSimulator HEART:</color> " +
            $"{username}"
        );
    }

    public void SendGift(string username, string giftName)
    {
        if (!FindBridge())
            return;

        bridge.ReceiveGift(username, giftName);

        totalEvents++;

        Debug.Log(
            $"<color=yellow>TikTokSimulator GIFT:</color> " +
            $"{username} -> {giftName}"
        );
    }

    // =========================================================
    // HELPERS
    // =========================================================

    private string RandomUsername()
    {
        return usernames[
            Random.Range(0, usernames.Length)
        ];
    }

    private string RandomLetter()
    {
        return letters[
            Random.Range(0, letters.Length)
        ];
    }

    // =========================================================
    // STATUS
    // =========================================================

    private void PrintSimulationStatus(
        float currentDelay,
        float normalizedTime)
    {
        if (totalEvents % 10 != 0)
            return;

        Debug.Log(
            $"TikTokSimulator STATUS | " +
            $"Time: {simulationTime:0.0}s | " +
            $"Events: {totalEvents} | " +
            $"Delay: {currentDelay:0.00}s | " +
            $"Load: {(normalizedTime * 100f):0}%"
        );
    }

    // =========================================================
    // CONTROLS
    // =========================================================

    public void StartSimulation()
    {
        StopSimulation();

        if (!FindBridge())
            return;

        simulationCoroutine = StartCoroutine(
            RunSimulation()
        );
    }

    public void StopSimulation()
    {
        if (simulationCoroutine != null)
        {
            StopCoroutine(simulationCoroutine);
            simulationCoroutine = null;
        }

        Debug.Log("TikTokSimulator: simulation stopped.");
    }

    public void RestartSimulation()
    {
        StopSimulation();
        StartSimulation();
    }

    // =========================================================
    // INSPECTOR
    // =========================================================

    [ContextMenu("Start Simulation")]
    private void StartSimulationFromInspector()
    {
        StartSimulation();
    }

    [ContextMenu("Stop Simulation")]
    private void StopSimulationFromInspector()
    {
        StopSimulation();
    }

    [ContextMenu("Restart Simulation")]
    private void RestartSimulationFromInspector()
    {
        RestartSimulation();
    }

    [ContextMenu("Send A From Ana")]
    private void TestA()
    {
        SendChat("Ana", "A");
    }

    [ContextMenu("Send B From Pedro")]
    private void TestB()
    {
        SendChat("Pedro", "B");
    }

    [ContextMenu("Send Word Guess")]
    private void TestWordGuess()
    {
        SendChat("Ananda", "!chute amor");
    }

    [ContextMenu("Send Comment")]
    private void TestComment()
    {
        SendChat("Anitta", "Oi AI-Powered Live Gaming!");
    }

    [ContextMenu("Send Heart")]
    private void TestHeart()
    {
        SendHeart("Rita");
    }

    [ContextMenu("Send Gift")]
    private void TestGift()
    {
        SendGift("Lucas", "Rose");
    }
}

}
