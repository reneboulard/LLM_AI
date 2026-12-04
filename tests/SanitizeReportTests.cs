using Xunit;

namespace LLM_AI.Tests
{
    /// <summary>Filet de sortie du chat/audit (LlmRunner.SanitizeReport).</summary>
    public class SanitizeReportTests
    {
        [Fact]
        public void Unicode_double_echappe_est_decode()
            => Assert.Equal("Enquête — À vos affaires, télé",
                LlmRunner.SanitizeReport("Enqu\\u00EAte — \\u00C0 vos affaires, t\\u00E9l\\u00e9"));

        [Fact]
        public void Paire_de_substitution_recomposee()
            => Assert.Equal("\U0001F600", LlmRunner.SanitizeReport("\\uD83D\\uDE00"));

        [Fact]
        public void Controle_echappe_laisse_intact()
            => Assert.Equal("a\\u0007b", LlmRunner.SanitizeReport("a\\u0007b"));
    }
}

namespace LLM_AI.Tests
{
    public class UnescapeNonAsciiJsonTests
    {
        [Fact]
        public void Titres_echappes_sortent_en_clair_et_json_reste_valide()
        {
            string o = LlmAgentService.UnescapeNonAsciiJson("{\"title\":\"Enqu\\u00EAte \\u00C0 vos affaires\",\"id\":\"1\"}");
            Assert.Contains("Enquête À vos affaires", o);
            using var doc = System.Text.Json.JsonDocument.Parse(o);
            Assert.Equal("1", doc.RootElement.GetProperty("id").GetString());
        }

        [Fact]
        public void Json_sans_echappement_ou_invalide_est_inchange()
        {
            Assert.Equal("{\"a\":\"b\"}", LlmAgentService.UnescapeNonAsciiJson("{\"a\":\"b\"}"));
            Assert.Equal("pas du json \\u00E9", LlmAgentService.UnescapeNonAsciiJson("pas du json \\u00E9"));
        }
    }
}
