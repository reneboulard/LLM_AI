using System.Text.Json;
using Xunit;

namespace LLM_AI.Tests
{
    /// <summary>Béquilles de réparation JSON des petits modèles (LlmAgentService).</summary>
    public class JsonRepairTests
    {
        private static string ValueOf(string json, string prop)
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.GetProperty(prop).GetString();
        }

        [Fact]
        public void Sanitize_controle_brut_dans_une_chaine_est_echappe()
            => Assert.Equal("a\nb", ValueOf(LlmAgentService.SanitizeJsonControlChars("{\"k\":\"a\nb\"}"), "k"));

        [Fact]
        public void Sanitize_antislash_devant_un_controle_brut_donne_un_json_valide()
            // Régression audit : « \ » + saut de ligne réel laissait un JSON invalide.
            => Assert.Equal("a\nb", ValueOf(LlmAgentService.SanitizeJsonControlChars("{\"k\":\"a\\\nb\"}"), "k"));

        [Fact]
        public void Sanitize_echappement_invalide_tombe_l_antislash()
            // \' émis par gemma4 : le caractère seul suffit.
            => Assert.Equal("l'historique", ValueOf(LlmAgentService.SanitizeJsonControlChars("{\"k\":\"l\\'historique\"}"), "k"));

        [Fact]
        public void Sanitize_echappements_valides_conserves()
            => Assert.Equal("a\"b\\c\n", ValueOf(LlmAgentService.SanitizeJsonControlChars("{\"k\":\"a\\\"b\\\\c\\n\"}"), "k"));

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void Sanitize_vide_inchange(string s) => Assert.Equal(s, LlmAgentService.SanitizeJsonControlChars(s));

        [Fact]
        public void RepairUnescapedQuotes_guillemets_non_echappes_dans_une_valeur()
        {
            var repaired = LlmAgentService.RepairUnescapedQuotes("{\"q\":\"un (kind=\"series\") ici\"}");
            Assert.Equal("un (kind=\"series\") ici", ValueOf(repaired, "q"));
        }

        [Fact]
        public void RepairMissingCommas_objets_separes_par_un_saut_de_ligne()
        {
            // Sortie réelle de gemma4 : « [{…}⏎{…}⏎{…}] » (rejetée 2× avant correctif).
            var raw = "[{\"title\":\"A\",\"o\":{\"x\":1}}\n{\"title\":\"B { } \\\" \"}\n{\"title\":\"C\"}]";
            using var doc = JsonDocument.Parse(LlmAgentService.RepairMissingCommas(raw));
            Assert.Equal(3, doc.RootElement.GetArrayLength());
            Assert.Equal("B { } \" ", doc.RootElement[1].GetProperty("title").GetString());
        }

        [Fact]
        public void RepairMissingCommas_tableau_deja_valide_inchange()
        {
            var ok = "[{\"a\":1},{\"b\":{\"c\":2}}]";
            Assert.Equal(ok, LlmAgentService.RepairMissingCommas(ok));
        }
    }
}
