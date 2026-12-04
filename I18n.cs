using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Configuration;

namespace LLM_AI
{
    /// <summary>
    /// Centre de résolution de langue + ressources de chaînes localisées pour le
    /// plugin LLM_AI. Sans <c>.resx</c> ni <c>ILocalizationManager</c> (aucun
    /// utilisé dans le projet) : reprend le pattern « dictionnaires inline » de
    /// <c>i18n.js</c>, côté C#.
    /// </summary>
    /// <remarks>
    /// <para><b>Deux buckets de langue</b> (décision de conception) :</para>
    /// <list type="bullet">
    /// <item><b>Métadonnées</b> (scaffolding du <c>.nfo</c>, synopsis TMDB, prose
    /// du LLM) → suivent <see cref="PluginConfiguration.ResponseLanguage"/> ;
    /// « Auto » (vide) → langue d'affichage Emby ( <c>UICulture</c>), sinon
    /// <see cref="PluginConfiguration.TmdbLanguage"/> (legacy), sinon anglais.
    /// Résolu par <see cref="ResolveMetaLangKey"/>.</item>
    /// <item><b>Interface</b> (libellés web via <c>i18n.js</c>, nom/description
    /// des tâches planifiées) → suivent la langue d'affichage Emby. Résolu par
    /// <see cref="ResolveDisplayLangKey"/>.</item>
    /// </list>
    /// <para><b>Extensible par la donnée</b> : ajouter une langue = ajouter une
    /// entrée dans <see cref="s_res"/> (+ optionnellement un dictionnaire
    /// <c>i18n.js</c>). FR + EN fournis ; les langues sans dictionnaire retombent
    /// sur l'anglais (EN) pour les courts libellés de scaffolding — le synopsis
    /// TMDB et la prose LLM, eux, sont dans la langue de l'usager (cascade TMDB
    /// + traduction LLM en dernier recours).</para>
    /// <para><b>Clé de langue</b> : code 2 lettres minuscules
    /// (« fr », « en », « es », « de », « it », « pt »). L'anglais
    /// (<see cref="En"/>) est le repli universel.</para>
    /// </remarks>
    internal static class I18n
    {
        /// <summary>Clé de langue par défaut / repli universel : anglais.</summary>
        public const string En = "en";

        /// <summary>Clé de langue française (seule autre langue fournie).</summary>
        public const string Fr = "fr";

        // ------------------------------------------------------------------
        //  Résolution de la clé de langue
        // ------------------------------------------------------------------

        /// <summary>
        /// Mappe un nom de langue libre (<see cref="PluginConfiguration.ResponseLanguage"/>
        /// — ex. « English », « Français », « Español ») vers une clé 2 lettres.
        /// Tolérant : casse et accents ignorés. Retourne <c>null</c> si non reconnu
        /// (l'appelant retombe alors sur la langue d'affichage / legacy / anglais).
        /// </summary>
        internal static string ParseLangName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            string s = NoDiacritics(name.Trim()).ToLowerInvariant();

            // Correspondance exacte d'abord (valeurs du <select> de config).
            if (s_nameToKey.TryGetValue(s, out var key)) return key;

            // Repli par préfixe 2 lettres (ex. « en-us », « fr_ca »).
            if (s.Length >= 2 && s_prefixToKey.TryGetValue(s.Substring(0, 2), out key)) return key;

            return null;
        }

        /// <summary>
        /// Mappe une locale Emby (<c>UICulture</c> / <c>TmdbLanguage</c>, ex.
        /// « fr-CA », « en-US », « es-ES ») vers une clé 2 lettres, par préfixe.
        /// Retourne <c>null</c> si non reconnu.
        /// </summary>
        internal static string LocaleToKey(string locale)
        {
            if (string.IsNullOrWhiteSpace(locale)) return null;
            string s = NoDiacritics(locale.Trim()).ToLowerInvariant();
            int i = s.IndexOf('-');
            if (i > 0) s = s.Substring(0, i);
            return s_prefixToKey.TryGetValue(s, out var key) ? key : null;
        }

        /// <summary>
        /// Clé de langue des <b>métadonnées</b> (NFO + synopsis TMDB). Précédence :
        /// <list type="number">
        /// <item><see cref="PluginConfiguration.ResponseLanguage"/> si non vide
        /// (langue explicite choisie par l'usager) ;</item>
        /// <item>sinon langue d'affichage Emby via <see cref="ResolveDisplayLangKey"/>
        /// (si <paramref name="host"/> est fourni) — « Auto » = langue de l'interface ;</item>
        /// <item>sinon préfixe de <see cref="PluginConfiguration.TmdbLanguage"/>
        /// (legacy, tant que l'UI Emby n'est pas lisible) ;</item>
        /// <item>sinon anglais (<see cref="En"/>).</item>
        /// </list>
        /// </summary>
        internal static string ResolveMetaLangKey(PluginConfiguration cfg, IServerApplicationHost host)
        {
            if (cfg != null)
            {
                var key = ParseLangName(cfg.ResponseLanguage);
                if (!string.IsNullOrEmpty(key)) return key;
            }
            if (host != null)
            {
                var key = ResolveDisplayLangKey(host);
                if (!string.IsNullOrEmpty(key) && key != En) return key;
                // Si l'UI Emby résout en anglais, on laisse la chance au legacy
                // TmdbLanguage ci-dessous avant de retomber sur l'anglais.
            }
            if (cfg != null)
            {
                var key = LocaleToKey(cfg.TmdbLanguage);
                if (!string.IsNullOrEmpty(key)) return key;
            }
            return En;
        }

        // ------------------------------------------------------------------
        //  Détection de la langue d'un CONTENU (synopsis EPG / titre) pour
        //  les métadonnées S1/S2/S3 (OrphanResolver). Règle terrain
        //  2026-10-01 : Emby aligne les fiches sur la langue de la chaîne
        //  (chaîne FR → fiche FR, chaîne EN → fiche EN) ; le plugin suit —
        //  bibliothèque Emby d'abord (PreferredMetadataLanguage), puis
        //  cette détection, puis config. Déterministe, zéro LLM.
        // ------------------------------------------------------------------

        /// <summary>Sépare les mots : tout ce qui n'est pas une lettre coupe
        /// (apostrophes comprises : « l'homme » → « l », « homme »).</summary>
        private static readonly Regex s_langWordSplit = new Regex(@"[^\p{L}]+", RegexOptions.Compiled);

        /// <summary>Accents français (texte en minuscules).</summary>
        private const string s_frAccents = "àâäçéèêëîïôöùûüœæ";

        /// <summary>Mots-outils français — aucun n'existe comme mot en anglais.</summary>
        private static readonly HashSet<string> s_frStops = new HashSet<string>(StringComparer.Ordinal)
        {
            "le","la","les","des","du","une","un","de","et","à","au","aux","dans","pour","avec","sur",
            "son","sa","ses","est","qui","que","pas","plus","chez","sans","contre","où","grand","petit",
            "nouveau","nouvelle","histoire","vie","monde","guerre","amour","femme","homme","enfant",
            "nuit","jour","ville","mort","dernier","premier","cette","cet","mais","comme","tout","toute",
            "tous","leur","leurs","notre","votre"
        };

        /// <summary>Mots-outils anglais — aucun n'existe comme mot en français
        /// (« or » est exclu : c'est aussi un mot français).</summary>
        private static readonly HashSet<string> s_enStops = new HashSet<string>(StringComparer.Ordinal)
        {
            "the","of","and","to","in","with","for","is","who","that","his","her","its","an","from",
            "by","at","into","over","after","before","new","night","day","man","men","story","world",
            "war","love","city","girl","boy","dead","game","last","first","secret","time","house","home",
            "life","when","they","them","their","this","these","those","was","are"
        };

        /// <summary>
        /// Détecte la langue d'un texte : accents français = preuve forte (l'anglais
        /// n'en a pas) + mots-outils FR/EN comptés par mot entier. Retourne
        /// <see cref="Fr"/> / <see cref="En"/>, ou <c>null</c> si indéterminé
        /// (aucune preuve, ou ex æquo : « Le Man » — prudent par conception,
        /// l'appelant replie sur la config).
        /// </summary>
        internal static string DetectTextLangKey(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            string s = text.ToLowerInvariant();

            int frAcc = 0;
            foreach (char c in s)
            {
                if (s_frAccents.IndexOf(c) >= 0 && ++frAcc >= 6) break;
            }

            int fr = 0, en = 0;
            foreach (string w in s_langWordSplit.Split(s))
            {
                if (w.Length == 0) continue;
                if (s_frStops.Contains(w)) fr++;
                else if (s_enStops.Contains(w)) en++;
            }

            int frScore = fr * 2 + frAcc;
            int enScore = en * 2;
            if (frScore == 0 && enScore == 0) return null;
            if (frScore > enScore) return Fr;
            if (enScore > frScore) return En;
            return null; // ex æquo → indéterminé
        }

        /// <summary>
        /// Langue d'un CONTENU pour les métadonnées : synopsis EPG d'abord (la
        /// langue de l'entrée de guide — une chaîne FR y parle français même
        /// quand le titre de l'œuvre reste anglais, ex. « The Walking Dead »
        /// sur une chaîne française), titre en repli. Null si indéterminé.
        /// </summary>
        internal static string DetectContentLangKey(string title, string overview)
        {
            return DetectTextLangKey(overview) ?? DetectTextLangKey(title);
        }

        /// <summary>
        /// Clé de langue de l'<b>interface</b> (tâches planifiées) : lit la langue
        /// d'affichage Emby (<c>ServerConfiguration.UICulture</c>) via
        /// <see cref="IServerConfigurationManager"/> résolu depuis
        /// <paramref name="host"/> (même pattern que <c>SystemAuditTool</c>).
        /// Repli anglais si l'hôte est nul ou la locale illisible. Ne lève jamais.
        /// </summary>
        internal static string ResolveDisplayLangKey(IServerApplicationHost host)
        {
            if (host == null) return En;
            try
            {
                var mgr = host.TryResolve<IServerConfigurationManager>();
                var ui = mgr?.Configuration?.UICulture;
                var key = LocaleToKey(ui);
                if (!string.IsNullOrEmpty(key)) return key;
            }
            catch { /* repli anglais */ }
            return En;
        }

        // ------------------------------------------------------------------
        //  Prose du LLM (rapport d'audit, raisons des recommandations)
        // ------------------------------------------------------------------

        /// <summary>
        /// Nom de langue lisible par un LLM (ex. « French ») pour TOUTE la
        /// <b>prose</b> du LLM — pastilles AI-Tonight, raisons des
        /// recommandations, rapport d'audit, fiches mémoire, chat — injecté
        /// via <see cref="LlmAgentService.BuildLanguageDirective"/>.
        /// Règle usager (2026-10-01) :
        /// <list type="number">
        /// <item><see cref="PluginConfiguration.ResponseLanguage"/> TEL QUEL si
        /// non vide (langue explicite choisie par l'usager — une valeur libre,
        /// ex. « Nederlands », est comprise par le LLM même sans clé connue) ;</item>
        /// <item>sinon langue de configuration de l'interface Emby
        /// (<c>ServerConfiguration.UICulture</c> — « Auto » = langue de
        /// l'interface) ;</item>
        /// <item>sinon anglais (défaut Emby si la locale est illisible).</item>
        /// </list>
        /// Différence assumée avec les métadonnées (<see cref="ResolveMetaLangKey"/>) :
        /// PAS de saut legacy <see cref="PluginConfiguration.TmdbLanguage"/> pour
        /// la prose — l'interface est la seule source en Auto. Les infos EPG
        /// (titres, chaînes, horaires) ne se traduisent JAMAIS : la prose
        /// enrichit autour, dans la langue résolue ici.
        /// Historique : la prose passait <c>ResponseLanguage</c> brut à
        /// <c>BuildLanguageDirective</c> — vide = AUCUNE directive, et un
        /// modèle a dérivé en chinois (terrain 2026-10-01, glm-5.3-flash).
        /// </summary>
        internal static string ResolveProseLangName(PluginConfiguration cfg, IServerApplicationHost host)
        {
            if (cfg != null && !string.IsNullOrWhiteSpace(cfg.ResponseLanguage))
                return cfg.ResponseLanguage.Trim();
            return ToLangName(ResolveDisplayLangKey(host));
        }

        // ------------------------------------------------------------------
        //  Conversion clé -> code externe
        // ------------------------------------------------------------------

        /// <summary>
        /// Clé 2 lettres → code langue TMDB (ex. « fr »→« fr-FR »,
        /// « en »→« en-US », « es »→« es-ES »). Inconnu → « en-US ».
        /// </summary>
        internal static string ToTmdbLang(string key) => key switch
        {
            "fr" => "fr-FR",
            "es" => "es-ES",
            "de" => "de-DE",
            "it" => "it-IT",
            "pt" => "pt-PT",
            _ => "en-US"
        };

        /// <summary>
        /// Famille (préfixe avant « - », minuscules) d'un code langue TMDB :
        /// « fr-CA »→« fr », « en-US »→« en », « bg »→« bg ». Null si vide.
        /// Sert à ordonner la liste de priorité par famille de langue du
        /// contenu et à apparier les entrées de la table
        /// <c>translations</c> de TMDB.
        /// </summary>
        internal static string TmdbLangFamily(string code)
        {
            if (string.IsNullOrWhiteSpace(code)) return null;
            string s = code.Trim();
            int i = s.IndexOf('-');
            return (i > 0 ? s.Substring(0, i) : s).ToLowerInvariant();
        }

        /// <summary>
        /// Parse le champ <see cref="PluginConfiguration.TmdbLangPriority"/>
        /// (codes séparés par des virgules, ex. « fr-CA, fr-FR, en-US ») en
        /// liste ordonnée de codes TMDB : ordre préservé, dédoublonné
        /// (casse ignorée). Parsing doux : « fr » s'étend en « fr-FR » via
        /// <see cref="ToTmdbLang"/> (familles connues seulement — une famille
        /// inconnue comme « bg » reste telle quelle : code TMDB valide,
        /// l'étendre en en-US serait une corruption silencieuse) ; « xx-XX »
        /// est normalisé (séparateur « _ » accepté, région en majuscules) ;
        /// une entrée non valide est IGNORÉE et retournée dans
        /// <paramref name="rejected"/> (l'appelant la journalise — jamais de
        /// fail silencieux d'une config fautive). Liste vide si le champ est
        /// vide (feature off).
        /// </summary>
        internal static List<string> ParseTmdbLangPriority(string raw, out string[] rejected)
        {
            var parsed = new List<string>();
            var rej = new List<string>();
            if (!string.IsNullOrWhiteSpace(raw))
            {
                foreach (string tok in raw.Split(','))
                {
                    string t = tok?.Trim().Replace('_', '-');
                    if (string.IsNullOrEmpty(t)) continue;
                    // Région ? « fr-CA » : famille 2 lettres + région 2-3
                    // alphanumériques, sinon l'entrée est rejetée (pas de
                    // code inventé : ce qui part à TMDB doit être ce que
                    // l'usager a tapé ou son expansion canonique).
                    int i = t.IndexOf('-');
                    string code;
                    if (i > 0)
                    {
                        string fam = t.Substring(0, i).ToLowerInvariant();
                        string reg = t.Substring(i + 1).ToUpperInvariant();
                        // Région TMDB = ISO 3166 (lettres, 2 caractères,
                        // tolérance 3) : « fr-123 » est rejeté, pas envoyé.
                        code = (fam.Length == 2 && reg.Length >= 2 && reg.Length <= 3 && reg.All(char.IsLetter))
                            ? fam + "-" + reg
                            : null;
                    }
                    else
                    {
                        // Code nu « fr » : expansion canonique pour les
                        // familles connues de ToTmdbLang, tel quel sinon
                        // (TMDB accepte les codes ISO 639-1 bruts).
                        string fam = t.ToLowerInvariant();
                        if (fam.Length != 2) code = null;
                        else if (fam == "fr" || fam == "en" || fam == "es" || fam == "de" || fam == "it" || fam == "pt")
                            code = ToTmdbLang(fam);
                        else code = fam;
                    }
                    if (code == null) { rej.Add(tok.Trim()); continue; }
                    if (!parsed.Contains(code, StringComparer.OrdinalIgnoreCase)) parsed.Add(code);
                }
            }
            rejected = rej.ToArray();
            return parsed;
        }

        /// <summary>
        /// Clé 2 lettres → nom humain de la langue, pour la cible de traduction LLM
        /// (ex. « fr »→« French », « es »→« Spanish »). Inconnu → « English ».
        /// </summary>
        internal static string ToLangName(string key) => key switch
        {
            "fr" => "French",
            "es" => "Spanish",
            "de" => "German",
            "it" => "Italian",
            "pt" => "Portuguese",
            _ => "English"
        };

        // ------------------------------------------------------------------
        //  Ressources de chaînes localisées (FR + EN, repli EN)
        // ------------------------------------------------------------------

        /// <summary>
        /// Retourne le libellé localisé <paramref name="key"/> dans la langue
        /// <paramref name="langKey"/> (ex. « nfo.why », « task.llm.desc »). Repli
        /// sur l'anglais, puis sur la clé brute si absente partout. Les libellés à
        /// substituants ({0}, {1}…) sont renvoyés tels quels — l'appelant applique
        /// <c>string.Format</c>.
        /// </summary>
        /// <remarks>
        /// <para><b>Chaîne de rendu (v1.16.0, overlay communautaire)</b> :
        /// overlay du fichier <c>LLM_AI_i18n.json</c> pour <paramref name="langKey"/>
        /// → natif <paramref name="langKey"/> → overlay « en » (le fichier peut
        /// patcher le repli EN — feature documentée) → natif EN → clé brute.
        /// Sans le fichier, l'overlay est inactif et la chaîne native reste
        /// strictement identique (invariant : le chargeur est invisible sans
        /// donnée). Le re-scan du fichier est throttlé 30 s (piggyback —
        /// voir <see cref="I18nOverlay"/>) ; zéro call-site touché par
        /// l'ajout de l'étage.</para>
        /// <para>Le repli EN reste <b>per clé, au lookup</b> (décision
        /// 2026-10-03) — pas de matérialisation dans un fichier : une
        /// traduction partielle est un état de release légitime (Emby livre
        /// pire : clés fr-CA 16 % anglaises).</para>
        /// </remarks>
        internal static string S(string key, string langKey)
        {
            // Étage overlay : la donnée prime sur le natif (patch fr/en supporté).
            if (!string.IsNullOrEmpty(langKey)
                && I18nOverlay.TryLookup(langKey, key, out var ov))
                return ov;
            if (!string.IsNullOrEmpty(langKey)
                && s_res.TryGetValue(langKey, out var dict)
                && dict.TryGetValue(key, out var v))
                return v;
            // Repli EN : l'overlay peut patcher « en » avant le natif.
            if (I18nOverlay.TryLookup(En, key, out ov))
                return ov;
            if (s_res.TryGetValue(En, out var en) && en.TryGetValue(key, out var ev))
                return ev;
            return key;
        }

        // ------------------------------------------------------------------
        //  Accès de l'overlay à la base EN native (validation v1.16.0)
        // ------------------------------------------------------------------

        /// <summary>Chaîne EN native du dictionnaire serveur (s_res["en"]) —
        /// référence de la validation par clé de l'overlay (règles de
        /// validation : placeholders + balises HTML). False si la clé ne fait pas
        /// partie du dictionnaire (→ sautée, log « clé inconnue »).</summary>
        internal static bool TryEnServerString(string key, out string value)
        {
            value = null;
            return s_res.TryGetValue(En, out var en) && en.TryGetValue(key, out value);
        }

        /// <summary>Nombre de clés du dictionnaire serveur EN natif — le dénominateur
        /// « attendu » des lignes de log de l'overlay. Dérivé DYNAMIQUEMENT
        /// (jamais hardcodé : les chiffres figés se périment) ;
        /// croît à chaque ajout de chaînes serveur (ex. v1.17.0 : +27
        /// clés i18n.gen.* de l'atelier).</summary>
        internal static int EnServerKeyCount
            => s_res.TryGetValue(En, out var en) ? en.Count : 0;

        /// <summary>Dictionnaire serveur EN natif COMPLET (v1.16.0 — la
        /// moitié serveur du « ?base » translatable + pivot du « ?missing »).
        /// Lecture seule par convention : la table statique n'est jamais mutée
        /// après l'init.</summary>
        internal static IReadOnlyDictionary<string, string> EnServerDict
            => s_res.TryGetValue(En, out var en) ? en : null;

        /// <summary>Dictionnaire serveur natif d'une LANGUE donnée (ex. « fr »)
        /// — v1.17.0 : la moitié FR des paires EN+FR injectées dans chaque
        /// dose de génération (le FR = rédaction auteur = intention). Null si
        /// la langue n'a pas de natif serveur (seules fr et en en ont).</summary>
        internal static IReadOnlyDictionary<string, string> ServerDictFor(string langKey)
            => s_res.TryGetValue(langKey ?? string.Empty, out var d) ? d : null;

        // ------------------------------------------------------------------
        //  Accès à la base EN de la famille ext (validation overlay + ?base)
        // ------------------------------------------------------------------

        /// <summary>Chaîne EN native de la famille ext (s_ext["en"]) —
        /// référence de la validation {n}-seule de la section "ext" de
        /// l'overlay. False si la clé ne fait pas partie du dictionnaire
        /// (→ sautée, log « clé inconnue »).</summary>
        internal static bool TryEnExtString(string key, out string value)
        {
            value = null;
            return s_ext.TryGetValue(En, out var en) && en.TryGetValue(key, out value);
        }

        /// <summary>Nombre de clés ext EN natives (dénominateur des logs —
        /// 35 clés au 2026-10-03 : 27 ext.* + 8 srv.*).</summary>
        internal static int EnExtKeyCount
            => s_ext.TryGetValue(En, out var en) ? en.Count : 0;

        /// <summary>Dictionnaire ext EN natif COMPLET (v1.16.0 — la
        /// section « ext » du « ?base » + pivot du « ?missing »). Lecture
        /// seule par convention : jamais mutée après l'init.</summary>
        internal static IReadOnlyDictionary<string, string> EnExtDict
            => s_ext.TryGetValue(En, out var en) ? en : null;

        /// <summary>
        /// Libellé localisé <paramref name="key"/> dans la langue d'affichage
        /// résolue depuis <paramref name="host"/> — raccourci monolithe pour
        /// les endpoints/services à un ou deux sites d'erreur (chat, config,
        /// actions du chat). Même bucket que les noms de tâches.
        /// </summary>
        internal static string SDisplay(string key, IServerApplicationHost host)
            => S(key, ResolveDisplayLangKey(host));

        /// <summary>Libellé localisé <paramref name="key"/> dans la langue
        /// d'affichage + substitution des placeholders {n} (boucle de substitution :
        /// <see cref="Convert.ToString(object, IFormatProvider)"/> InvariantCulture
        /// — jamais string.Format, dont les accolades littérales de l'UI
        /// casseraient). Les jalons des runs DÉTACHÉS publient ainsi du texte
        /// prêt à afficher, localisé par l'appelant (endpoint) et non par le
        /// moteur (qui reste sans opinion de langue d'affichage).</summary>
        internal static string SFormatDisplay(string key, IServerApplicationHost host,
            params object[] args)
        {
            string s = S(key, ResolveDisplayLangKey(host));
            if (s == null) return null;
            for (int i = 0; i < args.Length; i++)
                s = s.Replace("{" + i + "}",
                    Convert.ToString(args[i], CultureInfo.InvariantCulture) ?? "");
            return s;
        }

        // --- tables de mapping nom/locale -> clé --------------------------

        private static readonly Dictionary<string, string> s_nameToKey =
            new(StringComparer.OrdinalIgnoreCase)
            {
                { "francais", "fr" }, { "fr", "fr" },
                { "english", "en" }, { "en", "en" },
                { "espanol", "es" }, { "es", "es" },
                { "deutsch", "de" }, { "de", "de" },
                { "italiano", "it" }, { "it", "it" },
                { "portugues", "pt" }, { "pt", "pt" },
            };

        private static readonly Dictionary<string, string> s_prefixToKey =
            new(StringComparer.Ordinal)
            {
                { "fr", "fr" }, { "en", "en" }, { "es", "es" },
                { "de", "de" }, { "it", "it" }, { "pt", "pt" },
                // Élargie (v1.17.0, atelier de langues : code libre supporté)
                // avec les langues attestées par les chaînes Emby de l'hôte
                // (dashboard-ui/strings/*) — une langue hors table ne
                // résoudrait jamais côté affichage même une fois générée. Le
                // repli natif reste EN (les dictionnaires fr/en seuls existent).
                { "ca", "ca" }, { "cs", "cs" }, { "da", "da" }, { "el", "el" },
                { "et", "et" }, { "fa", "fa" }, { "fi", "fi" }, { "he", "he" },
                { "hi", "hi" }, { "hr", "hr" }, { "hu", "hu" }, { "id", "id" },
                { "is", "is" }, { "ja", "ja" }, { "kk", "kk" }, { "ko", "ko" },
                { "lt", "lt" }, { "lv", "lv" }, { "mk", "mk" }, { "ms", "ms" },
                { "nb", "nb" }, { "nl", "nl" }, { "pl", "pl" }, { "ro", "ro" },
                { "ru", "ru" }, { "sk", "sk" }, { "sl", "sl" }, { "sq", "sq" },
                { "sv", "sv" }, { "th", "th" }, { "tr", "tr" }, { "uk", "uk" },
                { "vi", "vi" }, { "zh", "zh" }, { "ar", "ar" }, { "bg", "bg" },
            };

        // --- dictionnaires de ressources (FR + EN) -----------------------

        private static readonly Dictionary<string, Dictionary<string, string>> s_res =
            new(StringComparer.Ordinal)
            {
                ["fr"] = new(StringComparer.Ordinal)
                {
                    // --- NFO scaffolding ---
                    ["nfo.rating"] = "note {0}/10",
                    ["nfo.genres"] = "genres : {0}",
                    // (plus de « nfo.why » : les NFO .strm portent l'emoji 🤖 seul —
                    // le libellé « Pourquoi ce soir / Why tonight » est côté client,
                    // clé i18n.js « rec.tonight.why », section À regarder ce soir)
                    ["nfo.airs.prefix"] = "Diffusion à venir",
                    ["nfo.airs.chan"] = " sur {0}",
                    ["nfo.airs.date"] = " le {0}",
                    ["nfo.airs.suffix"] = " — lire cette carte programme l'enregistrement.",
                    ["nfo.epglink"] = "🔗 Fiche du guide : ",
                    ["nfo.seriesSuffix"] = " (série)",
                    // --- Tâches planifiées ---
                    ["task.llm.name"] = "Recommandations d'enregistrement (EPG)",
                    ["task.llm.desc"] = "Analyse le programme TV et recommande séries et films à enregistrer selon vos filtres ; les résultats alimentent la page Recommandations et les enregistrements automatiques.",
                    ["task.cleanup.name"] = "Nettoyage « AI Tonight »",
                    ["task.cleanup.desc"] = "Retire chaque nuit l'étiquette « AI Tonight » des items et vide la collection du même nom ; les exécutions « À regarder ce soir » suivantes la reconstruisent.",
                    ["task.preproduce.name"] = "Production anticipée « AI Tonight »",
                    ["task.preproduce.desc"] = "Produit en avance (défaut 17 h, réglable dans le planificateur Emby) les recommandations « À regarder ce soir » de chaque usager : au login, le toast devient immédiat et l'auto-programmation gagne du lead-time. Cloche persistante envoyée à l'heure du pré-run. No-op si « À regarder ce soir » est désactivé ; les comptes ignorés sont sautés ; le cache du jour n'est pas re-produit.",
                    ["task.orphan.name"] = "Identification des enregistrements orphelins",
                    ["task.orphan.desc"] = "Identifie les enregistrements restés sans fiche — dossier homonyme de la bibliothèque, recherche TMDB/TVDB, id IMDb proposé par le LLM et validé — sans jamais toucher au titre du guide.",
                    ["task.analysis.name"] = "Analyse des recommandations",
                    ["task.analysis.desc"] = "Croise chaque semaine les recommandations avec les visionnages réels de chaque usager et fait produire au LLM une directive réinjectée dans les prompts des exécutions suivantes.",
                    ["task.memory.name"] = "Mémoire réflexive",
                    ["task.memory.desc"] = "Fait réécrire chaque semaine par le LLM sa fiche mémoire (~250 mots) à partir des événements de la semaine : décisions, visionnages, télémétrie.",
                    ["task.libreview.name"] = "Gestion bibliothèque (évaluation des suppressions)",
                    ["task.libreview.desc"] = "Évalue la bibliothèque avec le LLM (films vus, séries partiellement vues) et propose des suppressions dans l'onglet « Gestion bibliothèque » de la configuration — affichées sous forme de cartes « Effacer / Conserver ». Le plugin ne supprime jamais lui-même : « Effacer » délègue à Emby sur clic admin.",
                    // --- Gestion bibliothèque (v2.10.0) ---
                    ["librev.running"] = "Évaluation de la bibliothèque en cours en arrière-plan…",
                    ["librev.cancelled"] = "Évaluation annulée.",
                    ["librev.disabled"] = "« Gestion bibliothèque » est désactivée : cochez « Activer la tâche planifiée » ci-dessus puis cliquez « Enregistrer » en bas de page.",
                    ["librev.progress.collect"] = "Rassemblement des candidats (films vus, séries vues)…",
                    ["librev.progress.movies"] = "Évaluation des films ({0} candidats)…",
                    ["librev.progress.series"] = "Évaluation des séries ({0} candidats)…",
                    ["librev.err.noid"] = "Aucun id fourni.",
                    ["librev.notif.title"] = "LLM AI — Gestion bibliothèque",
                    ["librev.notif.desc"] = "{0} suppression(s) proposée(s), {1} supprimable(s), {2} à conserver sur {3} candidat(s) — onglet « Gestion bibliothèque » de la configuration LLM AI.",
                    ["disktag.notif.title"] = "LLM AI — Disque des enregistrements presque plein",
                    ["disktag.notif.desc"] = "{0} enregistrement(s) visionné(s) étiqueté(s) « {1} » (~{2:0.#} Go récupérables). Le seuil disque est franchi. Pour libérer de l'espace : filtrez la bibliothèque des enregistrements par l'étiquette « {1} », multi-sélectionnez puis supprimez (l'extension ne supprime jamais rien lui-même).",
                    ["disktag.notif.desc.uncovered"] = "{0} enregistrement(s) visionné(s) étiqueté(s) « {1} » (~{2:0.#} Go récupérables) — insuffisant pour ramener le disque au-dessus du seuil. Supprimez-les, puis d'autres enregistrements (ou réduisez les timers) manuellement. L'extension ne supprime jamais rien lui-même.",
                    // Notification « fiche croisée » (v1.13.28, condensée et
                    // rendue nominative v2.4.3) — œuvre identifiée sous le
                    // type opposé à l'item (film sur série, ou l'inverse).
                    // Description courte : l'œuvre en cause est nommée ; le
                    // lien de la cloche pointe sur sa fiche Emby (item
                    // unique) ou sur la file « cross-kind » de la page de
                    // configuration (plusieurs), section dépliée.
                    ["crosskind.notif.title"] = "LLM AI — Œuvre(s) enregistrée(s) sous le mauvais type Emby",
                    ["crosskind.notif.desc.one"] = "« {0} » : fiche {1} sur un item {2} — étiqueté « {3} ». Le type de l'item Emby n'est jamais modifié ; régularisez-le depuis la file « cross-kind » de la page de configuration LLM AI.",
                    ["crosskind.notif.desc.many"] = "{0} œuvre(s) enregistrée(s) sous le mauvais type Emby : {1} — étiqueté(s) « {2} ». Le type des items Emby n'est jamais modifié ; régularisez-les depuis la file « cross-kind » de la page de configuration LLM AI.",
                    ["crosskind.notif.more"] = ", + {0} autre(s)",
                    // Validation des liens de fiches (validate_links / links_check,
                    // v2.22.0) — verdicts serveur, lecture seule. Le rapport est
                    // construit en C# (indépendant du modèle) : le LLM ne fait que
                    // le relayer.
                    ["links.class.corroborated"] = "corroboré",
                    ["links.class.variant"] = "variante",
                    ["links.class.internalepg"] = "interne-EPG (ignoré)",
                    ["links.class.nonverifiable"] = "non vérifiable",
                    ["links.class.review"] = "à réviser",
                    ["links.class.divergent"] = "divergent",
                    ["links.reason.corroborated"] = "titre et ids corroborés",
                    ["links.reason.ids"] = "fiche muette mais ids corroborés",
                    ["links.reason.mute"] = "fiche muette — aucun titre ni id externe à croiser",
                    ["links.reason.notfound"] = "fiche introuvable côté TMDB (id non mappé ou retiré)",
                    ["links.reason.conflict"] = "id contradictoire ({0})",
                    ["links.reason.crosskind"] = "l'id pointe vers une fiche de l'autre type (film↔série) — jamais validé automatiquement (doctrine cross-kind)",
                    ["links.reason.sequel"] = "numéro de suite divergent (item : {0}, fiche : {1})",
                    ["links.reason.homonym"] = "titre exact mais année incompatible — probable homonyme, à trancher à la main",
                    ["links.reason.variant"] = "variante de titre (traduction/régionale), ids corroborés",
                    ["links.reason.unrelatedids"] = "ids corroborés mais titre sans rapport — l'id a pu être copié d'une autre œuvre",
                    ["links.reason.mismatch"] = "titre sans rapport ET année incompatible — la fiche désigne une autre œuvre",
                    ["links.reason.containment"] = "titre inclus dans le titre de la fiche sans AUCUN id indépendant — classe du faux positif historique, à trancher à la main",
                    ["links.reason.unrelatedyear"] = "titre sans rapport, année compatible, aucun id indépendant — indéterminé",
                    ["links.reason.noid"] = "aucun id provider sur l'item",
                    ["links.reason.internalepg"] = "ids internes EPG uniquement (zap2it/gracenote/trakt) — liens cosmétiques",
                    ["links.report.header"] = "validate_links — {0} item(s) : corroboré={1}, variante={2}, interne-EPG={3}, non vérifiable={4}, à réviser={5}, divergent={6}",
                    ["links.report.line"] = "« {0} » ({1}, {2}) item={3} — {4}",
                    ["links.report.fiche"] = " — fiche TMDB {0} : « {1} » ({2})",
                    ["links.report.link"] = "fiche Emby : {0}",
                    ["links.report.more"] = "(+ {0} autre(s) — détail au journal du serveur)",
                    ["links.report.cursor"] = "curseur avancé : prochains passages reprennent après le {0} (item {1})",
                    ["links.report.statefail"] = "⚠ Persistance du curseur ÉCHOUÉE — ce lot sera revalidé au prochain passage.",
                    ["links.report.drained"] = "Aucun item à valider : tout le périmètre est déjà traité (re-scan complet via le chat, validate_links full=true).",
                    ["links.kind.movie"] = "film",
                    ["links.kind.series"] = "série",
                    ["links.err.admin"] = "Réservé aux administrateurs.",
                    ["links.err.nokey"] = "TMDB n'est pas configuré (clé API absente) — validation des fiches impossible.",
                    ["links.err.selector"] = "Sélection manquante : passe items (ids d'items), library (nom de bibliothèque), since (date aaaa-mm-jj) ou full=true.",
                    ["links.err.library"] = "Bibliothèque introuvable : {0}",
                    ["links.err.date"] = "Date « since » illisible — format attendu aaaa-mm-jj.",
                    ["links.err.noitems"] = "Aucun item éligible dans la sélection (films/séries avec au moins un id provider).",
                    ["links.notif.title"] = "LLM AI — Fiches divergentes détectées",
                    ["links.notif.desc"] = "{0} item(s) divergent(s) sur {1} validé(s) : {2}. Ouvrez la fiche Emby des items concernés et retirez l'id fautif dans l'éditeur — le plugin ne modifie jamais les ids lui-même.",
                    ["links.notif.more"] = ", + {0} autre(s)",
                    // Toasts d'activation d'une carte .strm (v1.12) — {0} = titre du programme.
                    ["activate.toast.programmed"] = "Enregistrement programmé : {0}",
                    ["activate.toast.duplicate"] = "Déjà programmé : {0}",
                    ["activate.toast.failed"] = "Échec de l'enregistrement : {0}",
                    ["activate.toast.diskgate"] = "Disque d'enregistrements plein — programmation suspendue : {0}",
                    ["activate.toast.unauthorized"] = "Enregistrement non autorisé pour ce compte : {0}",
                    // --- Enregistrements à la voix (chat externe, v1.13.23) ---
                    // Circuit human-in-the-loop à PIN : notices + toasts +
                    // lignes d'état. Le code lui-même ne passe JAMAIS ici
                    // (canal hors bande).
                    ["rec.toast.pending"] = "🤖 À confirmer : « {0} » (code affiché dans l'app)",
                    ["rec.toast.created"] = "🤖 Enregistrement prévu : « {0} »",
                    ["rec.locked"] = "Trop d'essais de code erronés — outil d'enregistrement verrouillé pour {0} pendant {1} minute(s).",
                    ["rec.notice.none"] = "⚠️ Aucun code en attente (ou expiré) — AUCUN enregistrement créé.",
                    ["rec.notice.locked"] = "⚠️ 3 codes erronés — outil verrouillé, AUCUN enregistrement créé.",
                    ["rec.notice.wrong"] = "⚠️ Code incorrect ({0}/{1}) — AUCUN enregistrement créé.",
                    ["rec.notice.wrong.hint"] = "Demandez-le à l'usager ; ne devinez, n'inventez et ne réessayez pas d'autres codes.",
                    ["rec.pending.none"] = "Aucun enregistrement en attente (ou code expiré) — demandez-le de nouveau.",
                    ["rec.quota"] = "Limite de {0} enregistrement(s) par jour atteinte pour cet usager.",
                    ["rec.quota.notice"] = "⚠️ Quota du jour atteint — AUCUN enregistrement créé.",
                    ["rec.failed"] = "⚠️ Enregistrement non programmé — AUCUN enregistrement créé. Re-demandez l'enregistrement (un nouveau code s'affichera).",
                    ["rec.failed.duplicate"] = "✅ « {0} » est déjà programmé — aucun nouvel enregistrement nécessaire.",
                    ["rec.ok"] = "✅ Enregistrement programmé : « {0} ».",
                    ["rec.pendingline"] = "⏳ À confirmer : « {0} » ({1}) — code affiché à l'écran, expire à {2}.",
                    ["rec.kind.series"] = "série",
                    ["rec.kind.movie"] = "film",
                    ["rec.status.none"] = "Aucun enregistrement en attente de confirmation (réservation en attente ≠ enregistrement créé).",
                    ["rec.status.locked"] = "Outil d'enregistrement verrouillé (trop de codes erronés) — réessayez dans {0} minute(s). Rapporte-le tel quel ; ne suggère pas d'autres essais.",
                    ["rec.status.pendingnote"] = "Réservation EN ATTENTE du code (≠ enregistrement créé) : le code s'affiche à l'écran de l'app ; l'usager doit le fournir dans son message, jamais toi.",
                    // --- Chat admin + page config : erreurs des endpoints
                    // (v1.15.0.2) — résolues via la langue d'affichage
                    // (ResolveDisplayLangKey), même bucket que les noms de
                    // tâches. Avant : chaînes codées en dur FR.
                    ["err.admin"] = "Réservé aux administrateurs.",
                    ["err.noconfig"] = "Configuration de l'extension indisponible.",
                    ["err.emptymsg"] = "Message vide.",
                    ["err.chatext.disabled"] = "Chat externe désactivé.",
                    ["err.chatext.user"] = "Usager non autorisé pour le chat externe.",
                    ["err.chatext.toolong"] = "Message trop long ({0} caractères maximum).",
                    ["err.chatext.turnbusy"] = "Une réponse est déjà en cours pour cet usager — patientez un instant.",
                    ["err.chatext.notfound"] = "Item introuvable.",
                    ["err.chatext.parental"] = "Cet item n'est pas autorisé pour cet usager.",
                    ["err.chatext.nosession"] = "Aucune session Emby active pour cet usager (ouvrir l'app Emby sur l'appareil).",
                    ["err.chatext.cmdfail"] = "Commande non livrée au client : {0}",
                    ["err.chatext.gateorigin"] = "Requête non locale rejetée.",
                    ["err.chatext.gatetoken"] = "Jeton invalide.",
                    ["chatext.rate.invaliduser"] = "Usager invalide.",
                    ["chatext.rate.turn"] = "Trop de messages — patientez {0} s (limite : {1} par minute).",
                    ["chatext.rate.quota"] = "Quota du jour atteint ({0} messages) — réessayez plus tard.",
                    ["chatext.rate.show"] = "Trop de demandes de projection — patientez {0} s.",
                    ["err.i18n.badlang"] = "Langue non reconnue : « {0} ».",
                    ["err.llmtimeout"] = "Le LLM n'a pas répondu à temps (délai dépassé). Réessayez.",
                    ["err.chatfail"] = "Échec du chat : ",
                    ["err.chatnobackend"] = "Aucun serveur LLM configuré/activé — impossible de discuter.",
                    ["err.pending.expired.save"] = "Action introuvable ou expirée (attente valable 10 minutes) — demandez à nouveau la sauvegarde dans la conversation.",
                    ["err.pending.expired.action"] = "Action introuvable ou expirée (attente valable 10 minutes) — demandez à nouveau l'action dans la conversation.",
                    ["err.proposal.invalid"] = "Proposition invalide — rien n'a été écrit.",
                    ["err.actionlayer.disabled"] = "Les actions du chat sont désactivées (budget 0) — rien n'a été exécuté.",
                    ["err.tool.unknown"] = "Outil d'action indisponible ou inconnu — proposition invalide.",
                    ["err.exec.cancelled"] = "Exécution annulée.",
                    ["detail.executed"] = "Action exécutée.",
                    ["err.exec.failed"] = "Échec de l'exécution — consultez le journal du serveur.",
                    // --- Fenêtre d'audit (page config) : jalons de progression
                    // + échecs du run détaché (v1.15.0.5) — résolus via la
                    // langue d'affichage, même bucket que err.* ci-dessus.
                    // Le rapport LUI-MÊME suit la règle de prose
                    // (ResolveProseLangName), pas ces clés. ---
                    ["audit.progress.collect"] = "Collecte des données du serveur…",
                    ["audit.progress.dose"] = "Lot {0}/{1} — {2}",
                    ["audit.progress.assembly"] = "Assemblage final du rapport ({0} blocs + faits établis)…",
                    ["audit.err.nobackend"] = "Aucun serveur LLM configuré/activé — impossible d'exécuter l'audit.",
                    ["audit.err.fail"] = "Échec de l'audit : {0}",
                    ["audit.err.noreport"] = "aucun rapport produit",
                    ["audit.err.timeout"] = "exécution annulée (délai dépassé)",
                    // --- Chat admin : carte de diff (libellé du champ,
                    // bandeau de divergence, indice de test) ---
                    ["chat.field.rag_directives"] = "Prompt système",
                    ["chat.field.schedule_task"] = "Tâche séries",
                    ["chat.field.schedule_task_movies"] = "Tâche films",
                    ["chat.field.tonight_prompt"] = "Analyse « ce soir »",
                    ["chat.field.audit_prompt"] = "Prompt d'audit",
                    ["chat.field.libreview_task"] = "Gestion bibliothèque — films",
                    ["chat.field.libreview_task_series"] = "Gestion bibliothèque — séries",
                    ["chat.warn.divergence"] = "⚠ Ce texte diffère fortement du texte actuel du champ (recouvrement {0}%) — vérifiez qu'il s'agit bien d'une révision de « {1} » et non d'un autre prompt.",
                    ["chat.hint.tonight_prompt"] = "Test réel : demandez dans cette conversation « lance l'analyse ce soir » (case « déclenchement par le chat » en config) : il exécute le vrai module « À regarder ce soir » avec la nouvelle directive ; le résultat apparaît sur la page Recommandations (badge « générée via chat »).",
                    ["chat.hint.schedule_task"] = "Test : (a) simulation conversationnelle — demandez « applique la directive aux données epg_series et montre le tableau JSON » (vérifie le format et les champs) ; (b) exécution réelle — déclenchez la tâche « Enregistrements séries » (tableau de bord Emby, ou system_audit action=trigger_task si la remédiation est activée) et vérifiez les recommandations produites.",
                    ["chat.hint.schedule_task_movies"] = "Test : (a) simulation conversationnelle — demandez « applique la directive aux données epg_movies et montre le tableau JSON » ; (b) exécution réelle — déclenchez la tâche « Enregistrements films » et vérifiez les recommandations.",
                    ["chat.hint.audit_prompt"] = "Test réel : le bouton « Lancer l'audit santé » de la page de configuration (le chat, lui, exécute system_audit avec son workflow interne, pas ce prompt).",
                    ["chat.hint.rag_directives"] = "Test : le « Prompt système » s'applique à toutes les exécutions — le meilleur indicateur est une analyse « ce soir » (ou la simulation conversationnelle d'une directive de tâche) : les garde-fous (jamais un titre possédé, jamais une donnée devinée) doivent y être visibles.",
                    ["chat.hint.libreview_task"] = "Test réel : bouton « Lancer l'évaluation » de l'onglet « Gestion bibliothèque » (page de configuration), ou déclenchez la tâche planifiée « Gestion bibliothèque » (tableau de bord Emby) — vérifiez les propositions de films produites (contrat [{id, reason}], max 20).",
                    ["chat.hint.libreview_task_series"] = "Test réel : bouton « Lancer l'évaluation » de l'onglet « Gestion bibliothèque », ou tâche planifiée « Gestion bibliothèque » — vérifiez les séries proposées (max 10, ids de SÉRIE, et aucune série à enregistrer : exclusion timers côté serveur).",
                    // --- Chat admin : actions Emby (libellés des cartes de
                    // proposition, toasts « Actions du tour », détails
                    // d'exécution affichés sur la carte + poussés au LLM) ---
                    ["act.label.record"] = "Enregistrement « {0} » (TV en direct, {1})",
                    ["act.label.card"] = "Carte .strm « {0} »{1}",
                    ["act.label.tag"] = "Étiquette « AI Tonight » : {0} item(s)",
                    ["act.label.colladd"] = "Ajout à la collection « AI Tonight » : {0} item(s)",
                    ["act.label.collremove"] = "Retrait de la collection « AI Tonight » : {0} item(s)",
                    ["act.label.pladd"] = "Ajout à la playlist privée de l'admin : {0} item(s)",
                    ["act.label.plremove"] = "Retrait de la playlist privée de l'admin : {0} item(s)",
                    ["act.label.run"] = "Lancement de l'analyse « À regarder ce soir »",
                    ["act.label.run.dir"] = " (directives : {0})",
                    ["act.label.stop.playing"] = "Arrêt de la lecture de {0} — « {1} »",
                    ["act.label.stop.idle"] = "Arrêt de la session de {0} (aucune lecture en cours)",
                    ["act.label.task"] = "Déclenchement de la tâche « {0} »",
                    ["act.label.msg"] = "Message Emby à {0} ({1}) : {2} — {3}",
                    ["act.label.identify"] = "Identifier « {0} » → {1} (tmdb={2})",
                    ["act.label.identify.undo"] = "Annuler l'identification de « {0} »",
                    ["act.user.fallback"] = "un usager",
                    ["act.toast.record"] = "Chat : timer programmé pour « {0} »",
                    ["act.toast.card"] = "Chat : carte .strm « {0} » créée",
                    ["act.toast.tag"] = "Chat : {0} item(s) étiqueté(s) « {1} »",
                    ["act.toast.colladd"] = "Chat : {0} item(s) ajouté(s) à la collection « {1} »",
                    ["act.toast.collremove"] = "Chat : {0} item(s) retiré(s) de la collection « {1} »",
                    ["act.toast.pladd"] = "Chat : {0} item(s) ajouté(s) à la playlist « {1} »",
                    ["act.toast.plremove"] = "Chat : {0} item(s) retiré(s) de la playlist « {1} »",
                    ["act.toast.run"] = "Chat : analyse « ce soir » lancée ({0} recommandation(s))",
                    ["act.toast.stop.idle"] = "Chat : rien à arrêter pour {0} (aucune lecture en cours)",
                    ["act.toast.stop"] = "Chat : lecture arrêtée pour {0} (« {1} »)",
                    ["act.toast.task"] = "Chat : tâche « {0} » déclenchée",
                    ["act.toast.msg"] = "Chat : message ({0}) envoyé à {1}",
                    ["act.toast.identify"] = "Chat : « {0} » identifié (tmdb={1})",
                    ["act.toast.identify.undo"] = "Chat : identification annulée pour « {0} »",
                    ["act.ok.record"] = "Enregistrement programmé : {0}",
                    ["act.ok.card"] = "Carte créée dans la bibliothèque « AI Suggestions » : {0}",
                    ["act.ok.tag"] = "{0} item(s) étiqueté(s) « {1} ».",
                    ["act.ok.colladd"] = "{0} item(s) ajouté(s) à la collection « {1} ».",
                    ["act.ok.collremove"] = "{0} item(s) retiré(s) de la collection.",
                    ["act.ok.pladd"] = "{0} item(s) ajouté(s) à la playlist « {1} » (privée, compte admin).",
                    ["act.ok.plremove"] = "{0} item(s) retiré(s) de la playlist privée du compte admin.",
                    ["act.ok.run"] = "{0} recommandation(s) générée(s) et livrée(s) via les surfaces habituelles (page Recommandations, genre/collection/playlist selon la config) : {1}",
                    ["act.ok.stop.idle"] = "Aucune lecture en cours pour {0} — rien à arrêter.",
                    ["act.ok.stop"] = "Lecture arrêtée pour {0} (« {1} »).",
                    ["act.ok.stop.gohome"] = "Lecture arrêtée pour {0} (« {1} ») — par retour à l'accueil du client (ce modèle ignore l'arrêt direct).",
                    ["act.ok.stop.unconfirmed"] = "Arrêt envoyé pour {0} (« {1} ») mais le client ne confirme PAS l'arrêt — la lecture poursuit probablement sur cet appareil.",
                    ["act.ok.task"] = "Tâche « {0} » mise en file d'exécution.",
                    ["act.ok.msg.osd"] = "Message à l'écran : {0} session(s) atteinte(s) sur {1} destinataire(s).{2}",
                    ["act.ok.msg.notif"] = "Notification envoyée à {0} ({1}/{2}).",
                    ["act.ok.identify"] = "« {0} » identifié → « {1} » (tmdb={2}), verrous et tag llmai-identified posés.",
                    ["act.ok.identify.undo"] = "Identification retirée sur « {0} » ({1}).",
                    ["act.ok.refresh_meta"] = "Actualisation des métadonnées manquantes (sans images) mise en file pour « {0} ».",
                    ["act.ref.refresh.notfound"] = "Item introuvable pour l'actualisation.",
                    ["act.ref.refresh.crosskind"] = "Actualisation Emby ignorée sur fiche croisée (Emby lirait le mauvais catalogue).",
                    ["act.ref.refresh.unavailable"] = "Service d'actualisation des métadonnées indisponible.",
                    ["act.ref.identify.invalid"] = "Paramètres d'identification invalides.",
                    ["act.ref.identify.notfound"] = "Item introuvable ({0}).",
                    ["act.ref.identify.changed"] = "L'item « {0} » a été modifié depuis la proposition — relancez identify_resolve.",
                    ["act.ref.identify.tmdbfail"] = "Impossible de relire la fiche TMDB tmdb={0}.",
                    // Refus ATTEIGNABLES à l'approbation (le détail s'affiche
                    // sur la carte en erreur) — les refus défensifs de
                    // re-validation (doublons de la phase de dépôt, lus par
                    // le LLM) restent en français.
                    ["act.ref.record"] = "Enregistrement non programmé ({0}). Rapportez le motif à l'admin, ne réessayez pas à l'identique.",
                    ["act.ref.card"] = "Écriture de la carte impossible (bibliothèque .strm absente ou erreur).",
                    ["act.ref.noids"] = "aucun id résolvable dans la bibliothèque.",
                    ["act.ref.colladd"] = "ajout impossible (API collection).",
                    ["act.ref.notadded"] = "Aucun de ces ids n'a été ajouté par vous dans cette conversation — retrait refusé.",
                    ["act.ref.nopluser"] = "aucun usager admin résolvable pour la playlist.",
                    ["act.ref.noadd"] = "aucun ajout effectué (items déjà présents dans la playlist, ou échec API).",
                    ["act.ref.plremove.noop"] = "Le retrait n'a PAS été appliqué : le retrait natif de playlist est inopérant sur ce build Emby (RemoveFromPlaylist). Ne réessayez pas — la prochaine analyse « ce soir » recrée la playlist de toute façon.",
                    ["act.ref.tonight.off"] = "Le module « À regarder ce soir » est désactivé dans la config.",
                    ["act.ref.tonight.running"] = "Une analyse « ce soir » déclenchée par le chat est déjà en cours — réessayez plus tard.",
                    ["act.ref.tonight.limit"] = "Limite de 2 lancements par conversation atteinte.",
                    ["act.ref.nouser"] = "aucun usager résolvable pour l'analyse.",
                    ["act.ref.cancelled"] = "annulé",
                    ["act.ref.budget.turn"] = "Budget d'actions atteint pour ce tour ({0}). Finissez votre proposition ou réformez-la — n'insistez pas.",
                    ["act.ref.budget.conv"] = "Budget d'actions de la conversation épuisé ({0}). Poursuivez en lecture seule.",
                    // --- Run « ce soir » : erreurs TonightResult (carte du
                    // chat via run_tonight_run + page Recommandations) ---
                    ["tonight.err.nouser"] = "Utilisateur non résolu.",
                    ["tonight.err.noreco"] = "L'analyse LLM n'a pas produit de recommandation.",
                    ["tonight.err.noitems"] = "Toutes les recommandations pointaient vers des items introuvables (programme disparu du guide ou items supprimés).",
                    // --- v2.7.5 : raison de repli pour reco auto-contradictoire
                    // (filet serveur, la reco est gardée, seule la raison change) ---
                    ["tonight.reason.fallback"] = "Complément pour atteindre le nombre minimum demandé — à voir ce soir si le reste de la sélection ne convient pas.",
                    // --- Atelier de langues (v1.17.0) : jalons + rapport
                    // de génération — en langue d'AFFICHAGE, jamais la cible.
                    ["i18n.gen.progress.collect"] = "Collecte de la base native et du glossaire…",
                    ["i18n.gen.progress.dose"] = "Lot {0}/{1} — {2} ({3} clés)",
                    ["i18n.gen.progress.repair"] = "Réparation ciblée — {0} clé(s)",
                    ["i18n.gen.progress.write"] = "Assemblage et écriture du fichier…",
                    ["i18n.gen.mode.full"] = "refaire la langue complète",
                    ["i18n.gen.mode.missing"] = "compléter les clés manquantes et sautées",
                    ["i18n.gen.mode.skipped"] = "re-traduire les clés sautées",
                    ["i18n.gen.nokeys"] = "Aucune clé à traiter — la langue est déjà complète.",
                    ["i18n.gen.title"] = "Génération de la langue « {0} » — {1}.",
                    ["i18n.gen.doses"] = "{0} lot(s) pour {1} clés (cap {2} par lot) — campagne par lots obligatoire (la passe unique échoue : attention étirée, faux conforme « copie EN »).",
                    ["i18n.gen.calls"] = "Appels LLM : {0} — serveurs : {1}.",
                    ["i18n.gen.repair"] = "Réparation ciblée : {0} clé(s) re-traitée(s), {1} rattrapée(s).",
                    ["i18n.gen.coverage"] = "Couverture après écriture — web {0}/{1}, server {2}/{3}, ext {4}/{5} (présentes / total natif).",
                    ["i18n.gen.skipped"] = "Clés restées au repli natif ({0}) : {1}",
                    ["i18n.gen.skipped.none"] = "Aucune clé au repli natif.",
                    ["i18n.gen.suspects"] = "Valeurs identiques à l'anglais, à RELIRE ({0}) — souvent légitimes (marques, icônes) : {1}",
                    ["i18n.gen.suspects.none"] = "Aucune valeur suspecte identique à l'anglais.",
                    ["i18n.gen.glossary"] = "Glossaire : {0} terme(s) officiels Emby attestés ({1}).",
                    ["i18n.gen.glossary.empty"] = "Glossaire vide — les chaînes officielles Emby pour « {0}.json » sont introuvables sur ce serveur : terminologie non ancrée.",
                    ["i18n.gen.written"] = "Fichier écrit — {0} (précédent conservé en « .bak » ; effectif au prochain accès, sans restart).",
                    ["i18n.gen.dosefail"] = "Lots en échec définitif ({0}) : {1}.",
                    ["i18n.gen.err.nolang"] = "Code de langue « {0} » non reconnu — 2-3 lettres attendues (ex. es).",
                    ["i18n.gen.err.novalue"] = "Aucune valeur exploitable dans les réponses LLM (réponses non parsables, lots morts, ou serveurs tous indisponibles).",
                    ["i18n.gen.err.backend"] = "Aucun serveur LLM disponible (tous les serveurs activés ont échoué).",
                    ["i18n.gen.err.write"] = "Écriture du fichier de langue impossible : {0}.",
                    ["i18n.gen.err.timeout"] = "Génération annulée — délai de {0} minutes dépassé ou arrêt du serveur ; le fichier de langue précédent reste en place.",
                    ["i18n.gen.err.fail"] = "Échec de la génération : {0}",
                    ["task.category"] = "LLM AI",
                },
                ["en"] = new(StringComparer.Ordinal)
                {
                    // --- NFO scaffolding ---
                    ["nfo.rating"] = "rating {0}/10",
                    ["nfo.genres"] = "genres: {0}",
                    // (no more "nfo.why": .strm NFOs carry the 🤖 emoji alone —
                    // the "Why tonight" label is client-side, i18n.js key
                    // "rec.tonight.why", Watch-tonight section)
                    ["nfo.airs.prefix"] = "Airs",
                    ["nfo.airs.chan"] = " on {0}",
                    ["nfo.airs.date"] = ", {0}",
                    ["nfo.airs.suffix"] = " — play this card to schedule the recording.",
                    ["nfo.epglink"] = "🔗 TV guide page: ",
                    ["nfo.seriesSuffix"] = " (series)",
                    // --- Scheduled tasks ---
                    ["task.llm.name"] = "Recording recommendations (EPG)",
                    ["task.llm.desc"] = "Scans the TV guide and recommends series and movies worth recording according to your filters; results feed the Recommendations page and automatic recordings.",
                    ["task.cleanup.name"] = "\"AI Tonight\" cleanup",
                    ["task.cleanup.desc"] = "Nightly removal of the \"AI Tonight\" tag from items and emptying of the collection of the same name; later \"Watch tonight\" runs rebuild them.",
                    ["task.preproduce.name"] = "Early \"AI Tonight\" production",
                    ["task.preproduce.desc"] = "Produces ahead of time (default 5 PM, adjustable in the Emby scheduler) every user's \"Watch tonight\" recommendations: at login the toast becomes instant and auto-programming gains lead time. A persistent notification is sent at pre-run time. No-op when \"Watch tonight\" is disabled; ignored accounts are skipped; an up-to-date cache is not re-produced.",
                    ["task.orphan.name"] = "Orphan recording identification",
                    ["task.orphan.desc"] = "Identifies recordings that never got a metadata card — same-named library folder, TMDB/TVDB search, LLM-proposed and validated IMDb id — without ever touching the guide title.",
                    ["task.analysis.name"] = "Recommendation analysis",
                    ["task.analysis.desc"] = "Weekly correlates recommendations with each user's actual viewing and has the LLM produce a directive re-injected into subsequent run prompts.",
                    ["task.memory.name"] = "Reflective memory",
                    ["task.memory.desc"] = "Has the LLM rewrite its memory card (~250 words) each week from the week's events: decisions, playback, telemetry.",
                    ["task.libreview.name"] = "Library management (deletion review)",
                    ["task.libreview.desc"] = "Evaluates the library with the LLM (watched movies, partially watched series) and proposes deletions in the \"Library management\" tab of the configuration — shown as \"Delete / Keep\" cards. The plugin never deletes by itself: \"Delete\" delegates to Emby on an admin click.",
                    // --- Library management (v2.10.0) ---
                    ["librev.running"] = "Library evaluation running in the background…",
                    ["librev.cancelled"] = "Evaluation cancelled.",
                    ["librev.disabled"] = "\"Library management\" is disabled: tick \"Enable the scheduled task\" above, then click \"Save\" at the bottom of the page.",
                    ["librev.progress.collect"] = "Collecting candidates (watched movies, watched series)…",
                    ["librev.progress.movies"] = "Evaluating movies ({0} candidates)…",
                    ["librev.progress.series"] = "Evaluating series ({0} candidates)…",
                    ["librev.err.noid"] = "No id provided.",
                    ["librev.notif.title"] = "LLM AI — Library management",
                    ["librev.notif.desc"] = "{0} deletion(s) proposed, {1} deletable, {2} to keep out of {3} candidate(s) — \"Library management\" tab of the LLM AI configuration.",
                    ["disktag.notif.title"] = "LLM AI — Recording disk almost full",
                    ["disktag.notif.desc"] = "{0} watched recording(s) tagged \"{1}\" (~{2:0.#} GB reclaimable). The disk threshold is crossed. To free space: filter the recordings library by the tag \"{1}\", multi-select and delete (the plugin never deletes anything itself).",
                    ["disktag.notif.desc.uncovered"] = "{0} watched recording(s) tagged \"{1}\" (~{2:0.#} GB reclaimable) — not enough to bring the disk back above the threshold. Delete them, then other recordings (or reduce timers) manually. The plugin never deletes anything itself.",
                    // Cross-kind notification (v1.13.28, condensed and made
                    // nominative in v2.4.3) — work identified under the
                    // opposite kind of the item (movie on a series, or
                    // reverse). Short description: the work is named; the
                    // notification link opens its Emby page (single item)
                    // or the configuration page's "cross-kind" queue
                    // (several), section expanded.
                    ["crosskind.notif.title"] = "LLM AI — Recording(s) typed under the wrong Emby kind",
                    ["crosskind.notif.desc.one"] = "\"{0}\": {1} fiche on a {2} item — tagged \"{3}\". The Emby item kind is never changed; regularize it from the \"cross-kind\" queue on the LLM AI configuration page.",
                    ["crosskind.notif.desc.many"] = "{0} work(s) typed under the wrong Emby kind: {1} — tagged \"{2}\". The Emby item kind is never changed; regularize them from the \"cross-kind\" queue on the LLM AI configuration page.",
                    ["crosskind.notif.more"] = ", + {0} more",
                    // Link-sheet validation (validate_links / links_check,
                    // v2.22.0) — server-side verdicts, read-only. The report
                    // is built in C# (model-independent): the LLM only relays it.
                    ["links.class.corroborated"] = "corroborated",
                    ["links.class.variant"] = "variant",
                    ["links.class.internalepg"] = "internal-EPG (skipped)",
                    ["links.class.nonverifiable"] = "not verifiable",
                    ["links.class.review"] = "to review",
                    ["links.class.divergent"] = "divergent",
                    ["links.reason.corroborated"] = "title and ids corroborated",
                    ["links.reason.ids"] = "blank sheet but ids corroborated",
                    ["links.reason.mute"] = "blank sheet — no title or external id to cross-check",
                    ["links.reason.notfound"] = "sheet not found on TMDB (id unmapped or removed)",
                    ["links.reason.conflict"] = "contradictory id ({0})",
                    ["links.reason.crosskind"] = "the id points to a sheet of the other type (movie↔series) — never auto-validated (cross-kind doctrine)",
                    ["links.reason.sequel"] = "sequel number mismatch (item: {0}, sheet: {1})",
                    ["links.reason.homonym"] = "exact title but incompatible year — likely a namesake, decide manually",
                    ["links.reason.variant"] = "title variant (translation/regional), ids corroborated",
                    ["links.reason.unrelatedids"] = "ids corroborated but unrelated title — the id may have been copied from another work",
                    ["links.reason.mismatch"] = "unrelated title AND incompatible year — the sheet refers to another work",
                    ["links.reason.containment"] = "item title contained in the sheet title with NO independent id — the historical false-positive class, decide manually",
                    ["links.reason.unrelatedyear"] = "unrelated title, compatible year, no independent id — undetermined",
                    ["links.reason.noid"] = "no provider id on the item",
                    ["links.reason.internalepg"] = "internal EPG ids only (zap2it/gracenote/trakt) — cosmetic links",
                    ["links.report.header"] = "validate_links — {0} item(s): corroborated={1}, variant={2}, internal-EPG={3}, not verifiable={4}, to review={5}, divergent={6}",
                    ["links.report.line"] = "\"{0}\" ({1}, {2}) item={3} — {4}",
                    ["links.report.fiche"] = " — TMDB sheet {0}: \"{1}\" ({2})",
                    ["links.report.link"] = "Emby sheet: {0}",
                    ["links.report.more"] = "(+ {0} more — details in the server log)",
                    ["links.report.cursor"] = "cursor advanced: next passes resume after {0} (item {1})",
                    ["links.report.statefail"] = "⚠ Cursor persistence FAILED — this batch will be revalidated on the next pass.",
                    ["links.report.drained"] = "No items to validate: the whole scope is already covered (full re-scan via chat, validate_links full=true).",
                    ["links.kind.movie"] = "movie",
                    ["links.kind.series"] = "series",
                    ["links.err.admin"] = "Administrators only.",
                    ["links.err.nokey"] = "TMDB is not configured (API key missing) — sheet validation unavailable.",
                    ["links.err.selector"] = "Missing selection: pass items (item ids), library (library name), since (yyyy-mm-dd date) or full=true.",
                    ["links.err.library"] = "Library not found: {0}",
                    ["links.err.date"] = "Unreadable \"since\" date — expected format yyyy-mm-dd.",
                    ["links.err.noitems"] = "No eligible item in the selection (movies/series with at least one provider id).",
                    ["links.notif.title"] = "LLM AI — Divergent sheets detected",
                    ["links.notif.desc"] = "{0} divergent item(s) out of {1} validated: {2}. Open the Emby sheet of the affected items and remove the faulty id in the editor — the plugin never modifies ids itself.",
                    ["links.notif.more"] = ", + {0} more",
                    // .strm card activation toasts (v1.12) — {0} = program title.
                    ["activate.toast.programmed"] = "Recording scheduled: {0}",
                    ["activate.toast.duplicate"] = "Already scheduled: {0}",
                    ["activate.toast.failed"] = "Recording failed: {0}",
                    ["activate.toast.diskgate"] = "Recordings disk full — scheduling suspended: {0}",
                    ["activate.toast.unauthorized"] = "Recording not allowed for this account: {0}",
                    // --- Voice recordings (external chat, v1.13.23) ---
                    // PIN human-in-the-loop circuit: notices + toasts + state
                    // lines. The PIN itself NEVER goes through here
                    // (out-of-band channel).
                    ["rec.toast.pending"] = "🤖 To confirm: \"{0}\" (code shown in the app)",
                    ["rec.toast.created"] = "🤖 Recording scheduled: \"{0}\"",
                    ["rec.locked"] = "Too many wrong codes — the recording tool is locked for {0} for {1} minute(s).",
                    ["rec.notice.none"] = "⚠️ No pending code (or expired) — NO recording created.",
                    ["rec.notice.locked"] = "⚠️ 3 wrong codes — tool locked, NO recording created.",
                    ["rec.notice.wrong"] = "⚠️ Wrong code ({0}/{1}) — NO recording created.",
                    ["rec.notice.wrong.hint"] = "Ask the user for it; never guess, invent or try other codes.",
                    ["rec.pending.none"] = "No recording awaiting confirmation (or code expired) — ask for it again.",
                    ["rec.quota"] = "Per-day limit of {0} recording(s) reached for this user.",
                    ["rec.quota.notice"] = "⚠️ Daily quota reached — NO recording created.",
                    ["rec.failed"] = "⚠️ Recording not scheduled — NO recording created. Ask for the recording again (a new code will appear).",
                    ["rec.failed.duplicate"] = "✅ \"{0}\" is already scheduled — no new recording needed.",
                    ["rec.ok"] = "✅ Recording scheduled: \"{0}\".",
                    ["rec.pendingline"] = "⏳ Awaiting confirmation: \"{0}\" ({1}) — code shown on screen, expires at {2}.",
                    ["rec.kind.series"] = "series",
                    ["rec.kind.movie"] = "movie",
                    ["rec.status.none"] = "No recording awaiting confirmation (a pending reservation is not a created recording).",
                    ["rec.status.locked"] = "The recording tool is locked (too many wrong codes) — try again in {0} minute(s). Report it as-is; do not suggest further attempts.",
                    ["rec.status.pendingnote"] = "Reservation AWAITING the code (not a created recording): the code is shown on the app's screen; the user must provide it in their message, never you.",
                    // --- Admin chat + config page: endpoint errors (v1.15.0.2)
                    // — resolved through the display language
                    // (ResolveDisplayLangKey), same bucket as task names.
                    // Previously: hardcoded FR strings.
                    ["err.admin"] = "Administrators only.",
                    ["err.noconfig"] = "Plugin configuration unavailable.",
                    ["err.emptymsg"] = "Empty message.",
                    ["err.chatext.disabled"] = "External chat disabled.",
                    ["err.chatext.user"] = "User not authorized for the external chat.",
                    ["err.chatext.toolong"] = "Message too long ({0} characters maximum).",
                    ["err.chatext.turnbusy"] = "A reply is already in progress for this user — wait a moment.",
                    ["err.chatext.notfound"] = "Item not found.",
                    ["err.chatext.parental"] = "This item is not allowed for this user.",
                    ["err.chatext.nosession"] = "No active Emby session for this user (open the Emby app on the device).",
                    ["err.chatext.cmdfail"] = "Command not delivered to the client: {0}",
                    ["err.chatext.gateorigin"] = "Non-local request rejected.",
                    ["err.chatext.gatetoken"] = "Invalid token.",
                    ["chatext.rate.invaliduser"] = "Invalid user.",
                    ["chatext.rate.turn"] = "Too many messages — wait {0} s (limit: {1} per minute).",
                    ["chatext.rate.quota"] = "Daily quota reached ({0} messages) — try again later.",
                    ["chatext.rate.show"] = "Too many projection requests — wait {0} s.",
                    ["err.i18n.badlang"] = "Unrecognized language: \"{0}\".",
                    ["err.llmtimeout"] = "The LLM did not respond in time (timeout exceeded). Try again.",
                    ["err.chatfail"] = "Chat failed: ",
                    ["err.chatnobackend"] = "No LLM server configured/enabled — chat is unavailable.",
                    ["err.pending.expired.save"] = "Proposal not found or expired (valid for 10 minutes) — request the save again in the conversation.",
                    ["err.pending.expired.action"] = "Action not found or expired (valid for 10 minutes) — request the action again in the conversation.",
                    ["err.proposal.invalid"] = "Invalid proposal — nothing was written.",
                    ["err.actionlayer.disabled"] = "The chat action layer is disabled (budget 0) — nothing was executed.",
                    ["err.tool.unknown"] = "Action tool unavailable or unknown — invalid proposal.",
                    ["err.exec.cancelled"] = "Execution cancelled.",
                    ["detail.executed"] = "Action executed.",
                    ["err.exec.failed"] = "Execution failed — check the server log.",
                    // --- Audit window (config page): detached-run progress
                    // milestones + failures (v1.15.0.5) — resolved through
                    // the display language, same bucket as err.* above.
                    // The report ITSELF follows the prose rule
                    // (ResolveProseLangName), not these keys. ---
                    ["audit.progress.collect"] = "Collecting server data…",
                    ["audit.progress.dose"] = "Step {0}/{1} — {2}",
                    ["audit.progress.assembly"] = "Assembling the final report ({0} blocks + established facts)…",
                    ["audit.err.nobackend"] = "No LLM server configured/enabled — cannot run the audit.",
                    ["audit.err.fail"] = "Audit failed: {0}",
                    ["audit.err.noreport"] = "no report produced",
                    ["audit.err.timeout"] = "run cancelled (timeout)",
                    // --- Admin chat: diff card (field label, divergence
                    // banner, test hint) ---
                    ["chat.field.rag_directives"] = "System prompt",
                    ["chat.field.schedule_task"] = "Series task",
                    ["chat.field.schedule_task_movies"] = "Movies task",
                    ["chat.field.tonight_prompt"] = "\"Watch tonight\" analysis",
                    ["chat.field.audit_prompt"] = "Audit prompt",
                    ["chat.field.libreview_task"] = "Library management — movies",
                    ["chat.field.libreview_task_series"] = "Library management — series",
                    ["chat.warn.divergence"] = "⚠ This text differs strongly from the field's current text ({0}% overlap) — make sure it really is a revision of \"{1}\" and not another prompt.",
                    ["chat.hint.tonight_prompt"] = "Real test: ask in this conversation \"run tonight's analysis\" (the \"chat triggering\" option in config): it executes the real \"Watch tonight\" module with the new directive; the result appears on the Recommendations page (\"generated via chat\" badge).",
                    ["chat.hint.schedule_task"] = "Test: (a) conversational simulation — ask \"apply the directive to the epg_series data and show the JSON table\" (checks the format and fields); (b) real run — trigger the series-recordings task (Emby dashboard, or system_audit action=trigger_task if remediation is enabled) and check the recommendations produced.",
                    ["chat.hint.schedule_task_movies"] = "Test: (a) conversational simulation — ask \"apply the directive to the epg_movies data and show the JSON table\"; (b) real run — trigger the movies-recordings task and check the recommendations.",
                    ["chat.hint.audit_prompt"] = "Real test: the \"Run health audit\" button on the configuration page (the chat itself runs system_audit with its own internal workflow, not this prompt).",
                    ["chat.hint.rag_directives"] = "Test: the \"System prompt\" applies to every run — the best indicator is a \"tonight\" run (or the conversational simulation of a task directive): the guardrails (never an owned title, never a guessed fact) must be visible there.",
                    ["chat.hint.libreview_task"] = "Real test: the \"Run evaluation\" button on the \"Library management\" tab (config page), or trigger the scheduled \"Library management\" task (Emby dashboard) — check the movie proposals produced ([{id, reason}] contract, max 20).",
                    ["chat.hint.libreview_task_series"] = "Real test: the \"Run evaluation\" button on the \"Library management\" tab, or the scheduled \"Library management\" task — check the series proposals (max 10, SERIES ids, and no to-be-recorded series: server-side timer exclusion).",
                    // --- Admin chat: Emby actions (proposal card labels,
                    // "Actions this turn" toasts, execution details shown
                    // on the card + pushed to the LLM) ---
                    ["act.label.record"] = "Recording \"{0}\" (live TV, {1})",
                    ["act.label.card"] = ".strm card \"{0}\"{1}",
                    ["act.label.tag"] = "\"AI Tonight\" tag: {0} item(s)",
                    ["act.label.colladd"] = "Add to the \"AI Tonight\" collection: {0} item(s)",
                    ["act.label.collremove"] = "Remove from the \"AI Tonight\" collection: {0} item(s)",
                    ["act.label.pladd"] = "Add to the admin's private playlist: {0} item(s)",
                    ["act.label.plremove"] = "Remove from the admin's private playlist: {0} item(s)",
                    ["act.label.run"] = "Trigger the \"Watch tonight\" analysis",
                    ["act.label.run.dir"] = " (directives: {0})",
                    ["act.label.stop.playing"] = "Stop playback of {0} — \"{1}\"",
                    ["act.label.stop.idle"] = "Stop {0}'s session (nothing playing)",
                    ["act.label.task"] = "Trigger the task \"{0}\"",
                    ["act.label.msg"] = "Emby message to {0} ({1}): {2} — {3}",
                    ["act.label.identify"] = "Identify \"{0}\" → {1} (tmdb={2})",
                    ["act.label.identify.undo"] = "Undo identification for \"{0}\"",
                    ["act.user.fallback"] = "a user",
                    ["act.toast.record"] = "Chat: timer scheduled for \"{0}\"",
                    ["act.toast.card"] = "Chat: .strm card \"{0}\" created",
                    ["act.toast.tag"] = "Chat: {0} item(s) tagged \"{1}\"",
                    ["act.toast.colladd"] = "Chat: {0} item(s) added to the \"{1}\" collection",
                    ["act.toast.collremove"] = "Chat: {0} item(s) removed from the \"{1}\" collection",
                    ["act.toast.pladd"] = "Chat: {0} item(s) added to the \"{1}\" playlist",
                    ["act.toast.plremove"] = "Chat: {0} item(s) removed from the \"{1}\" playlist",
                    ["act.toast.run"] = "Chat: \"tonight\" analysis started ({0} recommendation(s))",
                    ["act.toast.stop.idle"] = "Chat: nothing to stop for {0} (nothing playing)",
                    ["act.toast.stop"] = "Chat: playback stopped for {0} (\"{1}\")",
                    ["act.toast.task"] = "Chat: task \"{0}\" triggered",
                    ["act.toast.msg"] = "Chat: message ({0}) sent to {1}",
                    ["act.toast.identify"] = "Chat: \"{0}\" identified (tmdb={1})",
                    ["act.toast.identify.undo"] = "Chat: identification undone for \"{0}\"",
                    ["act.ok.record"] = "Recording scheduled: {0}",
                    ["act.ok.card"] = "Card created in the \"AI Suggestions\" library: {0}",
                    ["act.ok.tag"] = "{0} item(s) tagged \"{1}\".",
                    ["act.ok.colladd"] = "{0} item(s) added to the \"{1}\" collection.",
                    ["act.ok.collremove"] = "{0} item(s) removed from the collection.",
                    ["act.ok.pladd"] = "{0} item(s) added to the playlist \"{1}\" (private, admin account).",
                    ["act.ok.plremove"] = "{0} item(s) removed from the admin account's private playlist.",
                    ["act.ok.run"] = "{0} recommendation(s) generated and delivered through the usual surfaces (Recommendations page, genre/collection/playlist per config): {1}",
                    ["act.ok.stop.idle"] = "Nothing playing for {0} — nothing to stop.",
                    ["act.ok.stop"] = "Playback stopped for {0} (\"{1}\").",
                    ["act.ok.stop.gohome"] = "Playback stopped for {0} (\"{1}\") — through the client's home navigation (this model ignores the direct stop).",
                    ["act.ok.stop.unconfirmed"] = "Stop sent for {0} (\"{1}\") but the client does NOT confirm it — playback is probably still running on that device.",
                    ["act.ok.task"] = "Task \"{0}\" queued for execution.",
                    ["act.ok.msg.osd"] = "On-screen message: {0} session(s) reached out of {1} recipient(s).{2}",
                    ["act.ok.msg.notif"] = "Notification sent to {0} ({1}/{2}).",
                    ["act.ok.identify"] = "\"{0}\" identified → \"{1}\" (tmdb={2}), locks and llmai-identified tag applied.",
                    ["act.ok.identify.undo"] = "Identification removed from \"{0}\" ({1}).",
                    ["act.ok.refresh_meta"] = "Missing-metadata refresh (excluding images) queued for \"{0}\".",
                    ["act.ref.refresh.notfound"] = "Item not found for refresh.",
                    ["act.ref.refresh.crosskind"] = "Emby refresh skipped on cross-kind item (Emby would query the wrong catalog).",
                    ["act.ref.refresh.unavailable"] = "Metadata refresh service unavailable.",
                    ["act.ref.identify.invalid"] = "Invalid identification parameters.",
                    ["act.ref.identify.notfound"] = "Item not found ({0}).",
                    ["act.ref.identify.changed"] = "Item \"{0}\" was modified since the proposal — run identify_resolve again.",
                    ["act.ref.identify.tmdbfail"] = "Could not re-fetch TMDB entry tmdb={0}.",
                    // Refusals REACHABLE at approval (the detail is shown on
                    // the card as an error) — defensive re-validation
                    // refusals (twins of the deposit phase, read by the LLM)
                    // stay in French.
                    ["act.ref.record"] = "Recording not scheduled ({0}). Report the reason to the admin; do not retry the same way.",
                    ["act.ref.card"] = "Card could not be written (.strm library missing or error).",
                    ["act.ref.noids"] = "no resolvable id in the library.",
                    ["act.ref.colladd"] = "add failed (collection API).",
                    ["act.ref.notadded"] = "None of these ids were added by you in this conversation — removal refused.",
                    ["act.ref.nopluser"] = "no resolvable admin user for the playlist.",
                    ["act.ref.noadd"] = "nothing added (items already in the playlist, or API failure).",
                    ["act.ref.plremove.noop"] = "The removal was NOT applied: RemoveFromPlaylist is a no-op on this Emby build. Do not retry — the next Tonight run rebuilds the playlist anyway.",
                    ["act.ref.tonight.off"] = "The \"Watch tonight\" module is disabled in the config.",
                    ["act.ref.tonight.running"] = "A chat-triggered \"tonight\" analysis is already in progress — try again later.",
                    ["act.ref.tonight.limit"] = "Limit of 2 launches per conversation reached.",
                    ["act.ref.nouser"] = "no resolvable user for the analysis.",
                    ["act.ref.cancelled"] = "cancelled",
                    ["act.ref.budget.turn"] = "Action budget reached for this turn ({0}). Finish your proposal or rephrase it — do not insist.",
                    ["act.ref.budget.conv"] = "Conversation action budget exhausted ({0}). Continue read-only.",
                    // --- "Watch tonight" run: TonightResult errors (chat card
                    // via run_tonight_run + Recommendations page) ---
                    ["tonight.err.nouser"] = "Could not resolve the user.",
                    ["tonight.err.noreco"] = "The LLM run produced no recommendation.",
                    ["tonight.err.noitems"] = "All recommendations pointed to items that could not be found (expired guide or deleted items).",
                    // --- v2.7.5: fallback reason for a self-contradictory reco
                    // (server-side net, the reco is kept, only the reason changes) ---
                    ["tonight.reason.fallback"] = "Filler to reach the requested minimum — watch tonight if the rest of the selection doesn't suit you.",
                    // --- Language workshop (v1.17.0): milestones + report
                    // — in the DISPLAY language, never the target language ---
                    ["i18n.gen.progress.collect"] = "Gathering the native base and glossary…",
                    ["i18n.gen.progress.dose"] = "Batch {0}/{1} — {2} ({3} keys)",
                    ["i18n.gen.progress.repair"] = "Targeted repair — {0} key(s)",
                    ["i18n.gen.progress.write"] = "Assembling and writing the file…",
                    ["i18n.gen.mode.full"] = "redo the complete language",
                    ["i18n.gen.mode.missing"] = "complete missing and skipped keys",
                    ["i18n.gen.mode.skipped"] = "re-translate skipped keys",
                    ["i18n.gen.nokeys"] = "Nothing to do — the language is already complete.",
                    ["i18n.gen.title"] = "Language generation for “{0}” — {1}.",
                    ["i18n.gen.doses"] = "{0} batch(es) for {1} keys (cap {2} per batch) — a split campaign is mandatory (the single pass fails: stretched attention, “EN copy” fake-compliance).",
                    ["i18n.gen.calls"] = "LLM calls: {0} — servers: {1}.",
                    ["i18n.gen.repair"] = "Targeted repair: {0} key(s) re-processed, {1} recovered.",
                    ["i18n.gen.coverage"] = "Coverage after writing — web {0}/{1}, server {2}/{3}, ext {4}/{5} (present / native total).",
                    ["i18n.gen.skipped"] = "Keys left on the native fallback ({0}): {1}",
                    ["i18n.gen.skipped.none"] = "No key on the native fallback.",
                    ["i18n.gen.suspects"] = "Values identical to English, worth REVIEWING ({0}) — often legitimate (brands, icons): {1}",
                    ["i18n.gen.suspects.none"] = "No suspicious value identical to English.",
                    ["i18n.gen.glossary"] = "Glossary: {0} attested official Emby term(s) ({1}).",
                    ["i18n.gen.glossary.empty"] = "Empty glossary — the official Emby strings for “{0}.json” cannot be found on this server: terminology not anchored.",
                    ["i18n.gen.written"] = "File written — {0} (previous one kept as “.bak”; effective at the next access, no restart).",
                    ["i18n.gen.dosefail"] = "Definitely failed batches ({0}): {1}.",
                    ["i18n.gen.err.nolang"] = "Language code “{0}” not recognized — expected 2-3 letters (e.g. es).",
                    ["i18n.gen.err.novalue"] = "No usable value in the LLM responses (unparsable answers, dead batches, or every server down).",
                    ["i18n.gen.err.backend"] = "No LLM server available (every enabled server failed).",
                    ["i18n.gen.err.write"] = "Cannot write the language file: {0}.",
                    ["i18n.gen.err.timeout"] = "Generation cancelled — {0}-minute timeout or server shutdown; the previous language file remains in place.",
                    ["i18n.gen.err.fail"] = "Generation failed: {0}",
                    ["task.category"] = "LLM AI",
                },
            };

        // --- ressources EN de la famille "ext" (chat externe) -------------
        //
        // Natives EN seulement (pas de FR ici) : le repli FR vit dans
        // chat_external.py (littéraux embarqués de la page et messages
        // serveur), pivot EN déclaré ici pour le « ?base » des traducteurs
        // (même pattern de maintenance que i18n.js + I18n.cs). Les clés
        // ext.* = chrome de la page ; srv.* = messages JSON produits par le
        // serveur Python. Chaînes = TEXTE BRUT (textContent / str.format —
        // pas de HTML : seules les règles {0} s'appliquent à la validation).

        private static readonly Dictionary<string, Dictionary<string, string>> s_ext =
            new(StringComparer.Ordinal)
            {
                ["en"] = new(StringComparer.Ordinal)
                {
                    // --- chrome de la page (ext.*) ---
                    ["ext.title"] = "🤖 Emby Chat",
                    ["ext.login.user.ph"] = "Emby username",
                    ["ext.login.pwd.ph"] = "Emby password",
                    ["ext.login.submit"] = "Sign in",
                    ["ext.autotts.title"] = "Auto-read replies",
                    ["ext.autotts.label"] = "🔊 Auto",
                    ["ext.new"] = "➕ New",
                    ["ext.quit"] = "Exit",
                    ["ext.msg.ph"] = "Your message…",
                    ["ext.mic.title"] = "Voice input",
                    ["ext.send"] = "Send",
                    ["ext.weblink"] = "↗ web page",
                    ["ext.speak.title"] = "Read aloud",
                    ["ext.err.required"] = "Username and password required.",
                    ["ext.err.connrefused"] = "Sign-in rejected.",
                    ["ext.hello"] = "Hello {0}! Ask me about your media library, what's on tonight, or request a suggestion. 🎬",
                    ["ext.newsession"] = "New conversation. How can I help? 🎬",
                    ["ext.reply.empty"] = "(empty reply)",
                    ["ext.thinking"] = "The AI is thinking…",
                    ["ext.err.srvdown"] = "Server unreachable.",
                    ["ext.tts.none"] = "⚠️ Nothing to read in this reply.",
                    ["ext.tts.auto.on"] = "🔊 Auto-read enabled.",
                    ["ext.tts.auto.off"] = "Auto-read disabled.",
                    ["ext.show.ok"] = "📺 Now playing on \"{0}\" ({1})",
                    ["ext.confirm.code"] = "🔑 Confirmation code: {0}",
                    ["ext.mic.denied"] = "🎤 Microphone denied — allow it in the address bar.",
                    ["ext.mic.fail"] = "🎤 Voice input unavailable ({0}).",
                    ["ext.mic.https"] = "🎤 Voice input unavailable here (HTTPS required for the mic).",
                    // --- messages serveur Python (srv.*) ---
                    ["srv.err.badrequest"] = "Invalid request.",
                    ["srv.err.creds"] = "Username and password required.",
                    ["srv.err.auth"] = "Sign-in rejected (invalid Emby credentials).",
                    ["srv.err.empty"] = "Empty message.",
                    ["srv.err.toolong"] = "Message too long ({0} characters maximum).",
                    ["srv.err.embydown"] = "Emby unreachable ({0}).",
                    ["srv.err.embybadresp"] = "Unexpected Emby response.",
                    ["srv.err.noitem"] = "Missing item.",
                },
            };

        // ------------------------------------------------------------------
        //  Utilitaire : retire les accents (Normalize FormD + filtre NonSpacingMark)
        // ------------------------------------------------------------------

        private static string NoDiacritics(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            var sb = new StringBuilder(s.Length);
            foreach (var c in s.Normalize(NormalizationForm.FormD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                    sb.Append(c);
            }
            return sb.ToString();
        }
    }
}