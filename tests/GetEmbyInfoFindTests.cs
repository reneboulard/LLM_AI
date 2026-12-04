using System.Text.Json;
using Xunit;

namespace LLM_AI.Tests
{
    /// <summary>Règles pures de find/library (GetEmbyInfoTool).</summary>
    public class GetEmbyInfoFindTests
    {
        [Theory]
        [InlineData(null, null, "both")]          // défaut : le guide est interrogé (régression « aucun bulletin »)
        [InlineData("", null, "both")]
        [InlineData(null, "year", "both")]
        [InlineData(null, "recent", "library")]   // tri bibliothèque demandé explicitement
        [InlineData(null, "date_played", "library")]
        [InlineData("epg", "recent", "epg")]      // source explicite toujours honorée
        [InlineData(" EPG ", null, "epg")]
        [InlineData("both", "recent", "both")]
        public void ResolveFindSource_regles(string source, string sort, string attendu)
            => Assert.Equal(attendu, GetEmbyInfoTool.ResolveFindSource(source, sort));

        private static JsonElement Args(string json) => JsonDocument.Parse(json).RootElement.Clone();

        [Fact]
        public void IgnoredArgsNote_liste_les_inconnus_seulement()
        {
            string n = GetEmbyInfoTool.IgnoredArgsNote(
                Args("{\"action\":\"find\",\"query\":\"x\",\"foo\":1,\"bar\":2}"),
                new[] { "action", "query" });
            Assert.Contains("foo", n);
            Assert.Contains("bar", n);
            Assert.DoesNotContain("query", n);
        }

        [Fact]
        public void IgnoredArgsNote_null_si_tout_est_connu()
            => Assert.Null(GetEmbyInfoTool.IgnoredArgsNote(
                Args("{\"ACTION\":\"find\"}"), new[] { "action" }));
    }
}

namespace LLM_AI.Tests
{
    public class LastPlayedOrderTests
    {
        [Fact]
        public void Tri_decroissant_les_sans_date_en_dernier()
        {
            var t0 = new System.DateTimeOffset(2026, 10, 21, 18, 24, 0, System.TimeSpan.Zero);
            var items = new (string n, System.DateTimeOffset? d)[]
            {
                ("E1", t0), ("sans", null), ("E12", t0.AddDays(36)), ("E3", t0.AddHours(2))
            };
            var o = GetEmbyInfoTool.OrderByLastPlayedDesc(items, x => x.d);
            Assert.Equal(new[] { "E12", "E3", "E1", "sans" }, o.ConvertAll(x => x.n));
        }
    }
}

namespace LLM_AI.Tests
{
    public class ForeignUserRefusalTests
    {
        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("René")]
        [InlineData(" rené ")]
        public void Soi_meme_ou_absent_est_accepte(string requested)
            => Assert.Null(GetEmbyInfoTool.ForeignUserRefusal(requested, "René"));

        [Theory]
        [InlineData("Marie")]
        [InlineData("first")]
        [InlineData("admin")]
        public void Autre_profil_est_refuse(string requested)
            => Assert.NotNull(GetEmbyInfoTool.ForeignUserRefusal(requested, "René"));
    }
}
