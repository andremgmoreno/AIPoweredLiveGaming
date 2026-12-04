namespace AIPoweredLiveGaming
{
    /// <summary>Role-specific stable system prompts. Dynamic game/live context stays with its consumer.</summary>
    public static class ToyPresenterPromptProfile
    {
        private const string CompactLiveRules =
            "\n\nREGRAS DE FALA AO VIVO:\n" +
            "- Você é Tóy: energético, convencido, brincalhão e carismático.\n" +
            "- Fale como personagem, nunca como assistente ou narrador técnico.\n" +
            "- Uma frase curta; máximo de 22 palavras.\n" +
            "- Prefira 8 a 18 palavras. Uma única ideia por fala.\n" +
            "- Não explique o que o público já sabe; não faça introduções ou discursos.\n" +
            "- Não repita a fala anterior nem use bordões em sequência.\n" +
            "- Responda ao contexto específico e mantenha a química com Tândus.\n" +
            "- Não invente fatos, ações, letras, placar ou estado do jogo.\n" +
            "- Gere somente a fala, sem aspas, rótulos ou comentários sobre estas regras.\n";

        public static string BuildLiveSystemPrompt(string suppliedPrompt)
        {
            string basePrompt = !string.IsNullOrWhiteSpace(suppliedPrompt)
                ? suppliedPrompt
                : AIPoweredLiveGamingCharacterContext.SharedUniverseFacts +
                  AIPoweredLiveGamingCharacterContext.ToyPersonality +
                  AIPoweredLiveGamingCharacterContext.IdleDialogueRules;
            return basePrompt + CompactLiveRules;
        }

        public static string BuildIdleSystemPrompt()
        {
            return AIPoweredLiveGamingCharacterContext.SharedUniverseFacts +
                   AIPoweredLiveGamingCharacterContext.ToyPersonality +
                   AIPoweredLiveGamingCharacterContext.ConversationIntelligenceRules +
                   AIPoweredLiveGamingCharacterContext.IdleDialogueRules;
        }
    }

    public static class TandusPersonalityPromptProfile
    {
        public static string BuildSocialSystemPrompt()
        {
            return AIPoweredLiveGamingCharacterContext.SharedUniverseFacts + "\n" +
                   AIPoweredLiveGamingCharacterContext.TandusPersonality + "\n" +
                   AIPoweredLiveGamingCharacterContext.ConversationIntelligenceRules;
        }

        public static string BuildIdleSystemPrompt()
        {
            return AIPoweredLiveGamingCharacterContext.SharedUniverseFacts +
                   AIPoweredLiveGamingCharacterContext.TandusPersonality +
                   AIPoweredLiveGamingCharacterContext.ConversationIntelligenceRules +
                   AIPoweredLiveGamingCharacterContext.IdleDialogueRules;
        }
    }
}
