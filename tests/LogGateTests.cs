using Xunit;

namespace LLM_AI.Tests
{
    /// <summary>Niveau de journal effectif : global, surcharges par domaine, ancienne case.</summary>
    public class LogGateTests
    {
        [Theory]
        [InlineData("normal", "Normal")]
        [InlineData("DEBUG", "Debug")]
        [InlineData(" Trace ", "Trace")]
        public void Parse_valide(string v, string attendu)
            => Assert.Equal(attendu, LogGate.Parse(v, PluginLogLevel.Normal).ToString());

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("verbeux")]
        [InlineData("7")]     // un entier hors énumération ne doit pas passer
        public void Parse_invalide_ou_vide_retombe_sur_le_repli(string v)
            => Assert.Equal(PluginLogLevel.Debug, LogGate.Parse(v, PluginLogLevel.Debug));

        [Fact]
        public void Config_neuve_est_normale_partout()
        {
            var cfg = new PluginConfiguration();
            foreach (LogDomain d in System.Enum.GetValues(typeof(LogDomain)))
                Assert.Equal(PluginLogLevel.Normal, LogGate.Effective(cfg, d));
        }

        [Fact]
        public void Ancienne_case_sans_niveau_vaut_trace_partout()
        {
            var cfg = new PluginConfiguration { DebugVerbose = true };
            foreach (LogDomain d in System.Enum.GetValues(typeof(LogDomain)))
                Assert.Equal(PluginLogLevel.Trace, LogGate.Effective(cfg, d));
        }

        [Fact]
        public void Niveau_explicite_l_emporte_sur_l_ancienne_case()
        {
            var cfg = new PluginConfiguration { DebugVerbose = true, LogLevel = "normal" };
            Assert.Equal(PluginLogLevel.Normal, LogGate.Effective(cfg, LogDomain.Llm));
        }

        [Fact]
        public void Surcharge_de_domaine_ne_touche_que_son_domaine()
        {
            var cfg = new PluginConfiguration { LogLevel = "normal", LogLevelLlm = "trace" };
            Assert.Equal(PluginLogLevel.Trace, LogGate.Effective(cfg, LogDomain.Llm));
            Assert.Equal(PluginLogLevel.Normal, LogGate.Effective(cfg, LogDomain.Orphan));
            Assert.Equal(PluginLogLevel.Normal, LogGate.Effective(cfg, LogDomain.Epg));
            Assert.Equal(PluginLogLevel.Normal, LogGate.Effective(cfg, LogDomain.General));
        }

        [Fact]
        public void Surcharge_peut_etre_plus_basse_que_le_global()
        {
            var cfg = new PluginConfiguration { LogLevel = "trace", LogLevelOrphan = "normal" };
            Assert.Equal(PluginLogLevel.Normal, LogGate.Effective(cfg, LogDomain.Orphan));
            Assert.Equal(PluginLogLevel.Trace, LogGate.Effective(cfg, LogDomain.Llm));
        }

        [Fact]
        public void Surcharge_invalide_hérite_du_global()
        {
            var cfg = new PluginConfiguration { LogLevel = "debug", LogLevelEpg = "n'importe quoi" };
            Assert.Equal(PluginLogLevel.Debug, LogGate.Effective(cfg, LogDomain.Epg));
        }

        [Fact]
        public void Config_nulle_est_normale()
            => Assert.Equal(PluginLogLevel.Normal, LogGate.Effective(null, LogDomain.Llm));

        [Fact]
        public void Seuils_debug_et_trace()
        {
            var debug = new PluginConfiguration { LogLevel = "debug" };
            Assert.True(LogGate.IsDebug(debug, LogDomain.Llm));
            Assert.False(LogGate.IsTrace(debug, LogDomain.Llm));

            var trace = new PluginConfiguration { LogLevel = "trace" };
            Assert.True(LogGate.IsDebug(trace, LogDomain.Llm));
            Assert.True(LogGate.IsTrace(trace, LogDomain.Llm));

            var normal = new PluginConfiguration();
            Assert.False(LogGate.IsDebug(normal, LogDomain.Llm));
        }
    }
}
