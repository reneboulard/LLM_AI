using System;
using System.Collections.Generic;
using System.Linq;
using MediaBrowser.Model.Plugins;

namespace LLM_AI
{
    /// <summary>
    /// Un backend LLM (serveur Ollama + modèle) avec sa priorité de tentative.
    /// La tâche planifiée essaye les backends <see cref="Enabled"/> par
    /// <see cref="Priority"/> croissante (1 = le plus prioritaire, essayé en
    /// premier) et bascule sur le suivant si le serveur est indisponible.
    /// </summary>
    public class LlmBackend
    {
        /// <summary>
        /// Type de provider : <c>"ollama_local"</c> (serveur Ollama local,
        /// <see cref="Url"/> = hôte:port), <c>"ollama_cloud"</c> (Ollama cloud
        /// ollama.com, clé <see cref="PluginConfiguration.OllamaApiKey"/>) ou
        /// <c>"gemini"</c> (Google Gemini, clé
        /// <see cref="PluginConfiguration.GeminiApiKey"/>) ou
        /// <c>"openai_compat"</c> (tout serveur compatible OpenAI :
        /// llama.cpp, LM Studio, vLLM… ; clé optionnelle =
        /// <see cref="ApiKey"/>). Défaut <c>"ollama_local"</c>.
        /// </summary>
        public string Provider { get; set; } = "ollama_local";

        /// <summary>
        /// URL de base : Ollama local (ex. http://localhost:11434),
        /// Ollama cloud (https://ollama.com), Gemini
        /// (https://generativelanguage.googleapis.com/v1beta). Vide = défaut
        /// selon <see cref="Provider"/>.
        /// </summary>
        public string Url { get; set; } = "";

        /// <summary>
        /// Nom du modèle. Pour ollama_local/ollama_cloud : ex. gemma4:26b.
        /// Pour gemini : ex. gemini-2.0-flash.
        /// </summary>
        public string Model { get; set; } = "";

        /// <summary>
        /// Clé Bearer propre à ce backend — utilisée seulement par
        /// <c>openai_compat</c> (la plupart des serveurs LAN n'en exigent pas :
        /// vide = pas d'en-tête Authorization). Les autres providers gardent
        /// leur clé globale de <see cref="PluginConfiguration"/>.
        /// </summary>
        public string ApiKey { get; set; } = "";

        /// <summary>
        /// true = ce backend participe au repli. false = ignoré (serveur
        /// temporairement désactivé sans perdre la config).
        /// </summary>
        public bool Enabled { get; set; } = true;

        /// <summary>
        /// Priorité de tentative : 1 = la plus haute (essayée en premier),
        /// 2, 3… en ordre croissant. Tri ascendant, puis ordre de liste.
        /// </summary>
        public int Priority { get; set; } = 1;

        /// <summary>
        /// Type de provider normalisé (enum) parsé depuis <see cref="Provider"/>
        /// (tolérant casse/préfixe). Valeur inconnue → <see cref="LlmProvider.OllamaLocal"/>.
        /// </summary>
        public LlmProvider ProviderType =>
            LlmProviderHelper.Parse(Provider);
    }

    /// <summary>
    /// Type de backend LLM (4 providers).
    /// </summary>
    public enum LlmProvider { OllamaLocal, OllamaCloud, Gemini, OpenAiCompat }

    public static class LlmProviderHelper
    {
        public static LlmProvider Parse(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return LlmProvider.OllamaLocal;
            switch (s.Trim().ToLowerInvariant())
            {
                case "ollama_cloud":
                case "cloud":
                    return LlmProvider.OllamaCloud;
                case "gemini":
                    return LlmProvider.Gemini;
                case "openai_compat":
                case "openai":
                    return LlmProvider.OpenAiCompat;
                default:
                    return LlmProvider.OllamaLocal;
            }
        }

        /// <summary>true = pas de serveur « officiel » : l'URL doit être saisie
        /// (Ollama local, serveur OpenAI-compatible du LAN).</summary>
        public static bool RequiresUrl(LlmProvider p) =>
            p == LlmProvider.OllamaLocal || p == LlmProvider.OpenAiCompat;

        /// <summary>URL de base par défaut selon le provider.</summary>
        public static string DefaultUrl(LlmProvider p)
        {
            switch (p)
            {
                case LlmProvider.OllamaCloud: return "https://ollama.com";
                case LlmProvider.Gemini:       return "https://generativelanguage.googleapis.com/v1beta";
                case LlmProvider.OpenAiCompat: return "http://localhost:8080"; // llama.cpp ; LM Studio = :1234
                default:                       return "http://localhost:11434";
            }
        }
    }

    /// <summary>
    /// Configuration sérialisée du plugin LLM_AI (XML, gérée par l'hôte Emby).
    /// Éditable via la page de configuration du plugin dans le dashboard Emby.
    /// </summary>
    public class PluginConfiguration : BasePluginConfiguration
    {
        /// <summary>
        /// Liste des backends LLM configurés, essayés par ordre de priorité avec
        /// repli si un serveur est indisponible. Éditée par la page de config.
        /// </summary>
        public List<LlmBackend> LlmBackends { get; set; } = new List<LlmBackend>();

        /// <summary>
        /// Nombre maximal de tâches planifiées LLM (agent EPG, analyse de
        /// rétroaction, mémoire réflexive) autorisées à tourner en même
        /// temps — capacité de la porte <see cref="LlmTaskGate"/>. Défaut 1 :
        /// un Ollama local traite une conversation à la fois, des runs
        /// empilés s'étouffent sur le timeout par appel et épuisent
        /// la cascade de replis. Monter à 2+ pour un setup cloud ou un
        /// Ollama à slots parallèles. Les surfaces interactives (chat,
        /// Tonight) ne passent pas par la porte.
        /// </summary>
        public int LlmMaxConcurrentTasks { get; set; } = 1;

        /// <summary>
        /// URL de l'API Ollama (legacy, mono-serveur). Conservée pour migrer
        /// les configs existantes : si <see cref="LlmBackends"/> est vide, la
        /// tâche planifiée construit un backend unique depuis ce champ. La
        /// page de config ne l'édite plus (elle gère <see cref="LlmBackends"/>).
        /// </summary>
        public string LlmUrl { get; set; } = "http://localhost:11434";

        /// <summary>
        /// URL publique d'Emby (ex. http://localhost:8096) utilisée pour
        /// construire les <c>image_url</c> retournés au LLM (affichage uniquement).
        /// </summary>
        public string EmbyPublicUrl { get; set; } = "http://localhost:8096";

        /// <summary>
        /// Nom du modèle Ollama (legacy, mono-serveur). Conservé pour la
        /// migration au même titre que <see cref="LlmUrl"/>.
        /// </summary>
        public string ModelName { get; set; } = "gemma4:26b";

        /// <summary>
        /// Clé API TMDB (themoviedb.org) utilisée par l'outil <c>tmdb_lookup</c>
        /// pour enrichir les synopsis/statuts quand l'EPG est vide. Laisser vide
        /// pour désactiver l'outil (il ne sera pas exposé au LLM).
        /// </summary>
        public string TmdbApiKey { get; set; } = "";

        /// <summary>Langue TMDB (ex. fr-FR, en-US). Défaut fr-FR.</summary>
        public string TmdbLanguage { get; set; } = "fr-FR";

        /// <summary>
        /// Priorité des langues du <b>synopsis</b> des fiches TMDB (identification
        /// d'orphelins + audit des enregistrements) : codes séparés par des
        /// virgules, ex. « fr-CA, fr-FR, en-US ». <b>Vide (défaut) = comportement
        /// historique inchangé</b> (aucune lecture <c>translations</c>, ordre
        /// bibliothèque→contenu, cascade historique). Non vide = le
        /// <b>contenu d'abord</b> : la langue du synopsis EPG figé met SA famille
        /// en tête de la liste, la fiche est lue UNE fois avec
        /// <c>append_to_response=translations</c> et le synopsis est pris dans la
        /// première langue disponible de la liste (fr-CA avant fr-FR — TMDB ne
        /// fait aucun repli croisé fr-FR↔fr-CA) ; le TITRE reste lu dans la
        /// langue du contenu ; le dernier rang de la liste = repli final.
        /// Codes à deux lettres acceptés (fr → fr-FR, en → en-US…), familles
        /// inconnues gardées telles quelles (bg, nl…), entrée invalide
        /// ignorée (loguée). Config vivante, sans restart.
        /// </summary>
        public string TmdbLangPriority { get; set; } = "";

        /// <summary>
        /// Plafond d'items par passage de l'audit incrémental des liens de
        /// fiches (<c>system_audit action=links_check</c> + tool chat
        /// <c>validate_links</c>, v2.22.0) : chaque passage valide au plus
        /// ce nombre de films/séries AJOUTÉS depuis le dernier passage
        /// (curseur <c>validate_links_state.json</c> ; re-scan complet via
        /// <c>full=true</c> du chat). Défaut 300 ≈ 90-100 s par passage
        /// (throttle fixe 300 ms/appel TMDB : c'est la rafale qui est
        /// protégée). Clampé au plafond dur 1000 à l'exécution.
        /// </summary>
        public int ValidateLinksMaxItems { get; set; } = 300;

        /// <summary>
        /// Clé API TheTVDB.com (v4) pour l'outil <c>tvdb_search</c> (enrichissement
        /// synopsis/statut des séries). Repli sur la variable d'environnement <c>TVDB_API_KEY</c> si
        /// vide. Laisser les deux vides pour désactiver l'outil. À renseigner via
        /// la page de configuration (persisté dans le fichier XML), pas en dur.
        /// </summary>
        public string TvdbApiKey { get; set; } = "";

        /// <summary>
        /// Clé pour l'API cloud Ollama (web_search / web_fetch). Repli sur la
        /// variable d'environnement <c>OLLAMA_API_KEY</c> si vide. Laisser les
        /// deux vides pour désactiver ces outils. À renseigner via la page de
        /// configuration du plugin (persisté dans le fichier XML de config),
        /// pas en dur dans le source.
        /// </summary>
        public string OllamaApiKey { get; set; } = "";

        /// <summary>
        /// URL de base d'une instance SearXNG auto-hébergée (ex.
        /// <c>http://localhost:8888</c> ou <c>http://searxng.local:8888</c>),
        /// utilisée comme backend alternatif pour l'outil <c>web_search</c>.
        /// L'outil interroge <c>{url}/search?q=…&amp;format=json</c>. Si renseigné,
        /// SearXNG est privilégié (gratuit, sans quota, résultats JSON) ; sinon
        /// repli sur l'API cloud Ollama (<see cref="OllamaApiKey"/>). Optionnel :
        /// l'utilisateur de la communauté n'a pas besoin d'installer SearXNG —
        /// il lui suffit d'une clé Ollama. Laisser vide pour désactiver SearXNG.
        /// </summary>
        public string SearXngUrl { get; set; } = "";

        /// <summary>
        /// Moteurs de recherche SearXNG imposés : noms exacts séparés par des
        /// virgules (ex. <c>braveapi,bing</c> — liste sur <c>/config</c> de
        /// l'instance). Vide = aucun paramètre <c>engines</c> envoyé, l'instance
        /// garde la surface générale de ses réglages. Un nom inconnu ou
        /// <c>inactive</c> fait retomber SearXNG <b>silencieusement</b> sur sa
        /// surface générale (le dénoncer : sonde TestSearxng, qui liste les
        /// moteurs ayant répondu). Sans effet sans <see cref="SearXngUrl"/>.
        /// </summary>
        public string SearXngEngines { get; set; } = "";

        /// <summary>
        /// Active le backend <b>direct auto-hébergé</b> pour l'outil
        /// <c>web_fetch</c> : récupération de la page par <c>HttpClient</c> côté
        /// plugin + extraction locale (titre, métadonnées og:/twitter,
        /// JSON-LD schema.org, texte, titres, tableaux) plutôt que le simple
        /// relai du contenu brut d'Ollama cloud. Aucune clé requise — fonctionne
        /// pour tout utilisateur de la communauté dès l'installation. Si la
        /// récupération directe échoue (anti-bot, 403, page trop courte) et
        /// qu'une clé Ollama cloud est présente, l'outil repli
        /// automatiquement sur <c>https://ollama.com/api/web_fetch</c>. Défaut
        /// <c>true</c> (communauté). <c>false</c> = utiliser uniquement Ollama
        /// cloud (nécessite <see cref="OllamaApiKey"/>).
        /// </summary>
        public bool WebFetchDirect { get; set; } = true;

        /// <summary>
        /// Clé pour l'API Google Gemini (provider <c>gemini</c> des backends
        /// LLM). Repli sur la variable d'environnement <c>GEMINI_API_KEY</c>
        /// si vide. Laisser les deux vides pour désactiver le provider Gemini.
        /// </summary>
        public string GeminiApiKey { get; set; } = "";

        /// <summary>
        /// [Legacy — migré vers <see cref="NewReleaseSources"/>] URL de la page
        /// « nouveautés » de Showbizz.net de l'ancien outil
        /// <c>showbizz_new_releases</c>. Plus éditée par la page de config ;
        /// lue seulement par la migration de <see cref="NewReleaseSources"/>.
        /// </summary>
        public string ShowbizzUrl { get; set; } = "";

        /// <summary>
        /// [Legacy — migré vers <see cref="NewReleaseSources"/>] Regex .NET de
        /// l'ancienne extraction globale, appliquée à toutes les sources.
        /// </summary>
        public string ShowbizzPattern { get; set; } = "";

        private string _newReleaseSources;

        /// <summary>
        /// Sources de l'outil <c>new_releases</c> — une par ligne :
        /// <list type="bullet">
        /// <item>« URL » : flux RSS/Atom auto-détecté ;</item>
        /// <item>« URL :: @showbizz » : extracteur intégré (blocs
        /// <c>/emissions/</c> + « Saison 1 ») ;</item>
        /// <item>« URL :: regex .NET » : extraction personnalisée (groupe nommé
        /// « title » requis, « url »/« date » optionnels), p. ex.
        /// <c>https://…/Category:2026_Canadian_television_series_debuts :: &lt;li&gt;&lt;a href="(?&lt;url&gt;/wiki/[^:"]+)"[^&gt;]*&gt;(?&lt;title&gt;[^&lt;]+)&lt;/a&gt;</c>.</item>
        /// </list>
        /// Vide = outil désactivé. Migration transparente : tant que cette
        /// valeur n'a jamais été sauvegardée (backing field null) et que
        /// l'ancienne paire <see cref="ShowbizzUrl"/>/<see cref="ShowbizzPattern"/>
        /// existe, le getter retourne la liste migrée (sources Showbizz.net
        /// par défaut + ancienne URL, toutes avec l'ancien comportement :
        /// regex globale si elle était définie, sinon « @showbizz »).
        /// </summary>
        public string NewReleaseSources
        {
            get
            {
                if (_newReleaseSources != null) return _newReleaseSources;
                if (string.IsNullOrWhiteSpace(ShowbizzUrl)) return "";

                // Migration fidèle : l'ancien outil scrapait toujours les 2
                // sources par défaut + l'URL config, et la regex (si définie)
                // remplaçait l'extraction pour TOUTES les sources.
                var urls = new List<string>(NewReleasesTool.LegacyDefaultSources);
                string legacyUrl = ShowbizzUrl.Trim();
                if (!urls.Contains(legacyUrl, StringComparer.OrdinalIgnoreCase))
                    urls.Add(legacyUrl);
                string pattern = (ShowbizzPattern ?? "").Trim();

                var lines = new List<string>(urls.Count);
                foreach (var u in urls)
                    lines.Add(pattern.Length == 0 ? u + " :: @showbizz" : u + " :: " + pattern);
                return string.Join("\n", lines);
            }
            set { _newReleaseSources = value ?? ""; }
        }

        /// <summary>
        /// Prompt système : directives de l'agent envoyées au LLM (role: system)
        /// à chaque appel de la tâche planifiée. Réinitialisable en page de
        /// config vers la version « propre » localisée
        /// (<see cref="DefaultPrompts"/>).
        /// </summary>
        public string RagDirectives { get; set; } = DefaultPrompts.Fr.RagDirectives;

        /// <summary>
        /// Langue de sortie du LLM pour le texte en langage naturel (pastilles
        /// AI-Tonight, raisons des recommandations, rapport d'audit, fiches
        /// mémoire, chat). Toute valeur non vide (ex. « English », « Français »,
        /// « Español ») injecte une directive forçant le LLM à répondre dans cette
        /// langue — une valeur libre non reconnue des métadonnées (ex.
        /// « Nederlands ») reste comprise ici. Vide = « Auto » : la langue est
        /// résolue via <see cref="I18n.ResolveProseLangName"/> — langue de
        /// configuration de l'interface Emby (UICulture), sinon anglais — et la
        /// directive est TOUJOURS injectée (sans directive, le modèle peut
        /// dériver vers une autre langue). Les infos EPG
        /// (titres de films/séries, noms de chaînes, horaires) ne se traduisent
        /// JAMAIS : le LLM enrichit autour, dans la langue résolue ; les noms
        /// de champs JSON techniques restent inchangés.
        /// </summary>
        public string ResponseLanguage { get; set; } = "";

        /// <summary>
        /// Tâche planifiée combinée : « &lt;planification&gt; | &lt;prompt de tâche&gt; ».
        /// Ex. « 10 3 * * * | Recommande des enregistrements de SÉRIES : … »
        /// (crontab restreint v2.15.0 ; l'ancienne forme « Daily 03:00 »
        /// reste acceptée par le parseur).
        /// La planification (gauche du '|') fixe les triggers par défaut ;
        /// le prompt (droite du '|') est envoyé au LLM comme message utilisateur.
        /// </summary>
        public string ScheduleTask { get; set; } = DefaultPrompts.Fr.ScheduleTask;

        /// <summary>
        /// Prompt de la tâche FILMS (sans partie planification — la
        /// planification vient de <see cref="ScheduleTask"/>). Exécuté comme un
        /// second run agent indépendant (contexte séparé du run séries) puis
        /// fusionné avec celui-ci. Vide = pas de run films (séries seulement).
        /// </summary>
        public string ScheduleTaskMovies { get; set; } = DefaultPrompts.Fr.ScheduleTaskMovies;

        /// <summary>
        /// Nombre max de séries soumises au LLM par appel epg_series (plafond
        /// dur côté serveur, appliqué APRÈS filtrage et PRÉ-TRI par pertinence :
        /// on garde les <see cref="MaxSeriesBatch"/> meilleures, pas les
        /// premières par date). Protège le contexte du modèle local.
        /// </summary>
        public int MaxSeriesBatch { get; set; } = 40;

        /// <summary>
        /// Nombre max de films soumis au LLM par appel epg_movies (plafond dur
        /// côté serveur, APRÈS filtrage et pré-tri par pertinence).
        /// </summary>
        public int MaxMovieBatch { get; set; } = 30;

        /// <summary>
        /// Ancienne case de verbosité, conservée pour relire les configurations existantes :
        /// sans <see cref="LogLevel"/>, <c>true</c> équivaut à « trace » partout
        /// (<see cref="LogGate.Effective"/>).
        /// </summary>
        public bool DebugVerbose { get; set; } = false;

        /// <summary>
        /// Niveau de détail du journal du plugin : « normal », « debug » ou « trace ».
        /// Vide = non défini (retombe sur <see cref="DebugVerbose"/>). « trace » écrit les prompts
        /// et réponses complets du LLM ; à activer ponctuellement (journal volumineux, contenu sensible).
        /// </summary>
        public string LogLevel { get; set; } = "";

        /// <summary>Surcharge du niveau pour l'agent LLM ; vide = hériter de <see cref="LogLevel"/>.</summary>
        public string LogLevelLlm { get; set; } = "";

        /// <summary>Surcharge du niveau pour l'identification et l'audit des enregistrements ; vide = hériter.</summary>
        public string LogLevelOrphan { get; set; } = "";

        /// <summary>Surcharge du niveau pour les filtres du guide TV ; vide = hériter.</summary>
        public string LogLevelEpg { get; set; } = "";

        /// <summary>
        /// Dernière liste de recommandations produite par l'agent (JSON tel que
        /// renvoyé par le LLM, p. ex. <c>[{title,kind,reason,channel,start,showbizz_match}]</c>).
        /// Persistance <b>plugin-side</b> (pas éditable dans la page de config) :
        /// la tâche planifiée y écrit la réponse finale via
        /// <see cref="MediaBrowser.Common.Plugins.BasePlugin.SaveConfiguration"/>,
        /// et la page dashboard « Recommandations LLM AI » la relit via
        /// <c>getPluginConfiguration</c> pour l'afficher. Vide tant que la tâche
        /// n'a pas produit de réponse.
        /// </summary>
        public string Recommendations { get; set; } = "";

        /// <summary>
        /// Date/heure (UTC, format ISO 8601) à laquelle <see cref="Recommendations"/>
        /// a été produite — affichée en en-tête de la page de recommandations.
        /// </summary>
        public string RecommendationsDate { get; set; } = "";

        /// <summary>
        /// Drop list persistante : tableau JSON de titres (ex.
        /// <c>["Star Trek","Castle"]</c>) à **exclure des recommandations**. Lu par
        /// <c>get_emby_info</c> (epg_series/epg_movies) qui retire ces titres de la
        /// liste envoyée au LLM (épuration en amont) — le LLM ne les recommande
        /// donc plus. Alimenté par le bouton « Oublier » de la page de
        /// recommandations ET éditable manuellement dans la page de config
        /// (textarea, un titre par ligne ; le JS convertit array↔multiligne).
        /// </summary>
        public string DroppedTitles { get; set; } = "";

        /// <summary>
        /// Mappages de genres écrits par l'outil « Traduction des genres (IA) »
        /// de la page de config dans <c>GenreCleaner.xml</c> — tableau JSON
        /// <c>[{"name":"Sitcom","value":"Comédie","section":"series"}]</c>.
        /// Source de vérité pour l'auto-réparation : si une sauvegarde de la
        /// page de config de GenreCleaner réécrit le fichier XML depuis sa
        /// copie mémoire (Emby charge le plugin une fois au démarrage), les
        /// mappages manquants sont ré-ajoutés au run suivant (voir
        /// <see cref="GenreCleanerMap.HealApplied"/>). Après un redémarrage du
        /// serveur, la copie mémoire inclut nos entrées et les sauvegardes
        /// les préservent. Vide = aucun mappage appliqué par l'IA.
        /// </summary>
        public string GenreAliasApplied { get; set; } = "";

        /// <summary>
        /// Whitelist de chaînes (tableau JSON de noms, ex.
        /// <c>["TF1","Arte"]</c>) : seuls les programmes EPG diffusés sur ces
        /// chaînes sont renvoyés à l'agent par <c>get_emby_info</c>
        /// (epg_series/epg_movies). Vide = toutes les chaînes (pas de filtre).
        /// Spécifique à la tâche de recommandation. Peuplée par la page de
        /// config (cases à cocher depuis <c>LiveTv/Channels</c>).
        /// </summary>
        public string ChannelWhitelist { get; set; } = "";

        /// <summary>
        /// Whitelist de genres (tableau JSON, ex. <c>["Drama","Crime"]</c>) :
        /// seuls les programmes dont au moins un genre figure dans la liste
        /// sont renvoyés à l'agent. Vide = tous les genres. Peuplée par la
        /// page de config (cases depuis l'API <c>Genres</c>).
        /// </summary>
        public string GenreWhitelist { get; set; } = "";

        /// <summary>
        /// Flags orthogonaux à INCLURE pour les SÉRIES, en plus de la fiction :
        /// tableau JSON subset de <c>["kids","news","sports"]</c>. Vide = séries
        /// de fiction seulement (les programmes <c>IsKids</c>/<c>IsNews</c>/
        /// <c>IsSports</c> sont exclus). Cocher un flag l'ajoute (modèle opt-in,
        /// fiction par défaut). <c>series</c>/<c>films</c> ne figurent pas ici :
        /// la catégorie est garantie par l'appel outil (<c>epg_series</c> vs
        /// <c>epg_movies</c>), pas par un flag. Voir <see cref="MovieFlags"/>.
        /// </summary>
        public string SeriesFlags { get; set; } = "";

        /// <summary>
        /// Flags orthogonaux à INCLURE pour les FILMS, en plus de la fiction :
        /// tableau JSON subset de <c>["kids","news","sports"]</c>. Vide = films
        /// de fiction seulement. Même sémantique opt-in que
        /// <see cref="SeriesFlags"/>.
        /// </summary>
        public string MovieFlags { get; set; } = "";

        // ------------------------------------------------------------------
        //  Section « À regarder ce soir » (recommandation personnalisée par
        //  usager, à la demande — endpoint TonightApiService). Indépendante de
        //  la tâche planifiée globale (admin) : croise l'historique de
        //  visionnage de l'usager avec les programmes EPG de la soirée.
        // ------------------------------------------------------------------

        /// <summary>
        /// Active la section « À regarder ce soir » (page Recommandations) et
        /// l'endpoint <c>/Plugins/LLMAI/Tonight</c>. <c>false</c> = la section
        /// n'est pas rendue et l'endpoint renvoie une réponse désactivée (pas
        /// de run LLM). Défaut <c>true</c>.
        /// </summary>
        public bool TonightEnabled { get; set; } = true;

        /// <summary>
        /// Borne de début de la fenêtre temporelle « ce soir » pour l'action
        /// <c>epg_tonight</c> (format <c>HH:mm</c>, ex. <c>"18:00"</c>). Vide =
        /// « maintenant » (l'EPG est interrogé à partir de l'heure courante).
        /// </summary>
        public string TonightWindowStart { get; set; } = "";

        /// <summary>
        /// Borne de fin de la fenêtre temporelle « ce soir » (format <c>HH:mm</c>,
        /// ex. <c>"23:59"</c>). Vide = <c>"23:59"</c> (fin de la journée). Un
        /// programme est retenu si son <c>StartDate</c> tombe dans
        /// [<c>TonightWindowStart</c> ; <c>TonightWindowEnd</c>].
        /// </summary>
        public string TonightWindowEnd { get; set; } = "23:59";

        /// <summary>
        /// Template du prompt envoyé au LLM pour la section « ce soir ». Le
        /// profil de goût (historique récent de l'usager) et la consigne
        /// d'appel à <c>epg_tonight</c> sont injectés à l'exécution par
        /// <c>TonightApiService</c> ; ce champ porte le squelette /
        /// l'orientation éditoriale (ex. « privilégie la fiction, croise avec
        /// mes goûts, recommande à regarder en direct ou à enregistrer »).
        /// </summary>
        public string TonightPrompt { get; set; } = DefaultPrompts.Fr.TonightPrompt;

        /// <summary>
        /// Nombre max de programmes soumis au LLM par appel <c>epg_tonight</c>
        /// (plafond dur côté serveur, APRÈS filtrage whitelists/flags/drop et
        /// pré-tri par pertinence). Protège le contexte du modèle. Défaut 10
        /// (sélection courte pour « ce soir »).
        /// </summary>
        public int MaxTonightBatch { get; set; } = 10;

        /// <summary>
        /// Durée de validité (heures) du cache par usager de la section « ce
        /// soir » : un second appel dans cette fenêtre renvoie le résultat
        /// précédent sans relancer le LLM. <c>0</c> = pas de cache (run à
        /// chaque ouverture). Défaut 4. Le bouton « Rafraîchir » de la page
        /// bypass le cache (force un nouveau run).
        /// </summary>
        public int TonightCacheHours { get; set; } = 4;

        /// <summary>
        /// Période de grande écoute (v2.3.0) : fenêtre horaire pendant laquelle
        /// le run « ce soir » peut être produit par un déclencheur AUTOMATIQUE
        /// (login). Format <c>"HH:mm-HH:mm"</c>, ex. <c>"17:00-02:00"</c> — une
        /// borne de fin antérieure au début franchit minuit (17 h → 2 h).
        /// Hors fenêtre : le login ne déclenche ni run ni toast, et la page
        /// Recommandations sert le dernier résultat en lecture seule (sans
        /// relancer le LLM). Les demandes explicites — bouton « Rafraîchir »
        /// de la page et tool chat <c>run_tonight_run</c> — produisent
        /// toujours, 24 h/24. Vide = toujours actif (défaut, fail-open) ;
        /// valeur invalide (hors format, bornes égales) = ignorée avec un
        /// avertissement.
        /// </summary>
        public string TonightProductionWindow { get; set; } = "";

        /// <summary>
        /// Fenêtre de recherche (en jours) pour les enregistrements récents NON
        /// visionnés injectés dans le prompt « ce soir » : l'usager peut avoir
        /// fait enregistrer un film/épisode ces N derniers jours sans l'avoir
        /// regardé — ces enregistrements disponibles sont des candidats de choix
        /// immédiat (« à regarder ce soir »), au même titre que l'EPG live. Croisé
        /// avec le profil de goût, ça permet de remonter un nouvel épisode enregistré
        /// d'une série que l'usager suit. Défaut 7.
        /// </summary>
        public int TonightRecordingsDays { get; set; } = 7;

        /// <summary>
        /// Nombre minimal de recommandations attendu pour la section « ce soir ».
        /// Si l'EPG du soir + les enregistrements récents non visionnés produisent
        /// moins de <c>TonightMinRecommendations</c> pistes, le LLM complète avec
        /// des titres de la bibliothèque de l'usager non encore visionnés (réserve
        /// pré-fetchée et injectée dans le prompt, <c>source="library"</c>).
        /// Garantit une sélection exploitable même quand l'EPG est vide. Défaut 3.
        /// </summary>
        public int TonightMinRecommendations { get; set; } = 3;

        /// <summary>
        /// <b>Opt-in explicite (défaut <c>false</c>)</b> : si coché, le run « À
        /// regarder ce soir » détecte les <b>séries prêtes à dévorer</b>
        /// (<i>binge-ready</i>) : séries dont l'usager accumule des épisodes
        /// non visionnés pendant l'enregistrement (il attend d'en avoir
        /// plusieurs avant de commencer) et dont <b>au moins un épisode est
        /// arrivé récemment</b> (<see cref="TonightBingeActiveDays"/>) — le
        /// signal « toujours en cours d'enregistrement » qui distingue une
        /// accumulation active d'une série dormante jamais commencée.
        /// Une série qui franchit <see cref="TonightBingeThreshold"/>
        /// épisodes non visionnés est proposée UNE SEULE fois au LLM
        /// (« temps de commencer X, N épisodes en attente ») — la
        /// recommandation ne se répète pas tant que le compte ne repasse
        /// pas sous le seuil (anti-spam, voir <see cref="BingeNotified"/>).
        /// </summary>
        public bool TonightBingeEnabled { get; set; } = false;

        /// <summary>
        /// Seuil d'épisodes non visionnés pour qu'une série soit « prête à
        /// dévorer » (<see cref="TonightBingeEnabled"/>). Défaut 4.
        /// </summary>
        public int TonightBingeThreshold { get; set; } = 4;

        /// <summary>
        /// Fenêtre d'activité (en jours) pour la détection « prête à dévorer » :
        /// au moins un épisode non visionné de la série doit avoir été ajouté à
        /// la bibliothèque dans ces N derniers jours (<c>DateCreated</c>).
        /// C'est le signal « l'enregistrement est actif » — une série dormante
        /// (jamais commencée, conservée « pour un jour de pluie ») n'a pas de
        /// nouvel épisode et ne déclenche donc <b>jamais</b> la suggestion.
        /// Défaut 14 (tolère un rythme bi-mensuel).
        /// </summary>
        public int TonightBingeActiveDays { get; set; } = 14;

        /// <summary>
        /// État anti-spam de la détection « prête à dévorer » : tableau JSON
        /// <c>[{"key":"userId|serie","count":N}]</c> — une entrée par série
        /// déjà signalée à cet usager (le compte non visionné au moment du
        /// signalement). Une série présente dans cette liste n'est
        /// <b>plus proposée</b> ; l'entrée est retirée quand son compte non
        /// visionné repasse sous <see cref="TonightBingeThreshold"/> (l'usager
        /// a commencé à regarder), ce qui ré-arme la suggestion pour le cycle
        /// d'accumulation suivant. Un seul signalement par cycle — jamais de
        /// recommandation répétée. Maintenance interne : ne pas éditer.
        /// </summary>
        public string BingeNotified { get; set; } = "";

        /// <summary>
        /// <b>Opt-in explicite (défaut <c>false</c>)</b> : boucle de
        /// rétroaction des recommandations. Si coché : (1) chaque reco
        /// (« À regarder ce soir », tâche planifiée d'enregistrement) et
        /// chaque rejet (bouton « Oublier ») est journalisé dans
        /// <see cref="RecoLog"/> ; (2) la tâche planifiée hebdomadaire
        /// <c>RecoAnalysisTask</c> rapproche ce journal des visionnages réels
        /// de chaque usager (regardé / ignoré / rejeté / vu sans reco) et
        /// fait produire au LLM une directive concise persistée dans
        /// <see cref="PromptDirectives"/> ; (3) cette directive est réinjectée
        /// dans le prompt des runs suivants. Fail-open : sans directive, les
        /// prompts sont inchangés ; un échec d'analyse ne casse jamais un run.
        /// </summary>
        public bool RecoFeedbackEnabled { get; set; } = false;

        /// <summary>
        /// Active la cloche « N nouvelles recommandations » envoyée à tous
        /// les usagers à la fin de chaque run réussi de la tâche planifiée
        /// (<c>LlmScheduledTask.SendRecommendationNotification</c>).
        /// <para>Seule cloche « générale » du plugin : Emby ne peut pas la
        /// filtrer par usager côté livraison (tout-ou-rien par usager — le
        /// type d'événement <c>external.externalnotification</c> est unique
        /// pour toutes les cloches de tous les plugins), la granularité vit
        /// donc ici. Défaut <c>true</c> (comportement historique) ; décoché
        /// = plus aucune cloche reco, pour tout le monde. La cloche d'échec
        /// (<c>SendFailureNotification</c>) reste inconditionnelle :
        /// opérationnelle, admins uniquement.</para>
        /// </summary>
        public bool NotifyRecommendationsEnabled { get; set; } = true;

        /// <summary>
        /// Journal roulant des recommandations pour la boucle de
        /// rétroaction : tableau JSON
        /// <c>[{"u":"userId","k":"tonight|record|drop","d":"ISO","t":"Titre","s":"source","i":"id"}]</c>.
        /// Prune automatique > 30 jours (plafond 500 entrées), maintenance
        /// interne : ne pas éditer.
        /// </summary>
        public string RecoLog { get; set; } = "";

        /// <summary>
        /// Directives de recommandation persistées (une par usager, écrasées
        /// à chaque analyse hebdo) : tableau JSON
        /// <c>[{"u":"userId","n":"nom","d":"yyyy-MM-dd","text":"directive"}]</c>.
        /// Réinjectées dans le prompt des runs « À regarder ce soir » (par
        /// usager) et de la tâche planifiée d'enregistrement (fusionnées).
        /// Affichées et <b>éditables/effaçables</b> dans la page de config —
        /// l'admin garde le contrôle de ce que le LLM a conclu.
        /// </summary>
        public string PromptDirectives { get; set; } = "";

        /// <summary>
        /// <b>Opt-in explicite (défaut <c>false</c>)</b> : si coché, après chaque
        /// run <b>frais</b> de « À regarder ce soir », le plugin ajoute le tag
        /// <c>AI Tonight</c> aux items Emby du <b>watch bucket</b> recommandés
        /// (enregistrements non visionnés + items possédés) — l'usager les
        /// retrouve en filtrant sur ce <b>tag</b> dans n'importe quel client
        /// Emby (ex-genre, migré en tag en v1.13.3 : c'est un marqueur d'admin,
        /// pas un genre de contenu).
        /// <para>Une tâche planifiée (« Nettoyage de l'étiquette AI Tonight », 3 h du
        /// matin) retire le tag de tous les items chaque jour (et migre
        /// l'éventuel genre hérité) ; les runs Tonight suivants le réajoutent
        /// sur les recos toujours pertinentes.
        /// Cette tâche de nettoyage tourne <b>même si ce flag est décoché</b>
        /// (pour nettoyer les tags restants après désactivation).</para>
        /// <para><b>Scope isolé</b> du genre <c>AI Suggestion</c> utilisé par la
        /// bibliothèque <c>.strm</c> (<see cref="StrmLibraryEnabled"/>) — les
        /// deux nettoyages sont indépendants. <b>Attention</b> : modifie les
        /// métadonnées réelles des items (tableau <c>Tags</c>) ; un refresh
        /// métadonnées peut annuler le tag (réajouté au prochain run).</para>
        /// </summary>
        public bool TonightGenreTagEnabled { get; set; } = false;

        /// <summary>
        /// <b>Opt-in explicite (défaut <c>false</c>)</b> : si coché, après chaque
        /// run <b>frais</b> de « À regarder ce soir », le plugin maintient une
        /// <b>collection Emby</b> nommée <c>AI Tonight</c> regroupant les items du
        /// <b>watch bucket</b> recommandés (enregistrements non visionnés + items
        /// possédés) — l'usager la parcourt comme n'importe quelle collection dans
        /// n'importe quel client Emby. Même principe que l'étiquetage par tag
        /// (<see cref="TonightGenreTagEnabled"/>) mais présenté comme une
        /// collection navigable plutôt qu'un filtre ; les deux flags sont
        /// indépendants (peuvent cohabiter).
        /// <para>Contrairement au tag (qui <b>modifie</b> les métadonnées des
        /// items), la collection est <b>non destructive</b> : les items sont
        /// référencés (regroupés), jamais copiés ni déplacés — lire un membre
        /// joue le vrai item (enregistrement ou fichier possédé). La collection
        /// agrège des items <i>inter-bibliothèques</i> (enregistrements + films/
        /// séries possédés), ce qu'un filtre de tags ne permet pas aussi
        /// directement.</para>
        /// <para>Une tâche planifiée (« Nettoyage de l'étiquette AI Tonight », 3 h du
        /// matin) <b>vide</b> aussi la collection chaque jour (retire tous les
        /// membres, la coquille BoxSet reste pour être re-remplie au prochain
        /// run) ; cette tâche tourne <b>même si ce flag est décoché</b> (nettoie
        /// les membres restants après désactivation). Le rapprochement se fait par
        /// « tout retirer puis tout réajouter » sur chaque run frais (volume
        /// faible, ~10 items).</para>
        /// </summary>
        public bool TonightCollectionEnabled { get; set; } = false;

        /// <summary>
        /// <b>Opt-in explicite (défaut <c>false</c>)</b> : si coché, après chaque
        /// run <b>frais</b> de « À regarder ce soir », le plugin maintient une
        /// <b>playlist Emby</b> nommée <c>AI Tonight</c> remplie avec les recos du
        /// <b>watch bucket</b> (enregistrements non visionnés + items possédés) —
        /// lecture enchaînée directement depuis n'importe quel client Emby.
        /// <para><b>Reset à chaque run</b> : la playlist est vidée puis remplie
        /// avec les recos courantes (elle reflète exactement les recommandations
        /// du jour, pas un historique). Publique (visible par le foyer), liée à
        /// l'usager <see cref="TonightUserName"/>. Indépendante du tag
        /// (<see cref="TonightGenreTagEnabled"/>) et de la collection
        /// (<see cref="TonightCollectionEnabled"/>).</para>
        /// <para>La tâche planifiée 3 h du matin <b>vide</b> aussi la playlist
        /// (les entrées sont retirées, la coquille reste) — elle tourne
        /// <b>même si ce flag est décoché</b>.</para>
        /// </summary>
        public bool TonightPlaylistEnabled { get; set; } = false;

        /// <summary>
        /// <b>Opt-in explicite (défaut <c>false</c>)</b> : si coché, après chaque
        /// run <b>frais</b> de « À regarder ce soir », les recos du
        /// <b>watch bucket</b> sont mises en <b>favori</b> (dans « Ma liste »)
        /// pour l'usager <see cref="TonightUserName"/> — favoris ÉPHÉMÈRES : la
        /// tâche planifiée 3 h du matin les retire, <b>en ne touchant que ceux
        /// posés par le plugin</b> (traçés dans un fichier d'état) — jamais les
        /// favoris préexistants de l'usager (un item déjà favori avant le run
        /// n'est pas modifié, ni suivi par le nettoyage).
        /// </summary>
        public bool TonightFavoritesEnabled { get; set; } = false;

        /// <summary>
        /// Usager propriétaire des surfaces Tonight « personnelles » (favoris ;
        /// usager de la playlist). Vide (défaut) : le premier usager admin est
        /// utilisé, sinon le premier usager du serveur. Doit correspondre au nom
        /// exact d'un usager Emby existant.
        /// </summary>
        public string TonightUserName { get; set; } = string.Empty;

        /// <summary>
        /// <b>Comptes ignorés des mécanismes foyer</b> (v2.2.0) : liste libre,
        /// <b>un nom d'usager Emby par ligne</b> — résolution tolérante
        /// (casse et accents : « elodie » = « Élodie »). Trois usages
        /// <b>exclusivement</b> :
        /// <para>1) <b>Résolution foyer</b> de la playlist publique « AI
        /// Tonight » : la position de visionnage d'un compte ignoré ne
        /// compte pas dans le « next-up le plus avancé » (le porteur
        /// lui-même peut y figurer) ;</para>
        /// <para>2) <b>Repli du porteur</b> (champ <see cref="TonightUserName"/>
        /// vide) : le repli « premier admin » <b>saute les comptes ignorés</b>
        /// — il ne retombe pas sur un compte technique sans
        /// historique ;</para>
        /// <para>3) <b>Déclencheur login</b> (<c>TonightLoginService</c>) : le
        /// login d'un compte ignoré ne déclenche <b>plus</b> de run « À
        /// regarder ce soir » (évite runs LLM au profil vide et favoris
        /// parasites).</para>
        /// <para><b>Jamais appliquée</b> à : l'<b>intersection parentale</b>
        /// de la playlist publique (tous les comptes restreints actifs
        /// comptent toujours — un compte ignoré ne doit pas pouvoir rouvrir
        /// une brèche), ni aux <b>surfaces par usager</b> (recos, playlist
        /// privée : un compte ignoré garde ses surfaces en rafraîchissement
        /// manuel). Vide (défaut) : aucun changement de comportement. Les
        /// noms ne correspondant à aucun compte existant sont journalisés
        /// (warn) sans bloquer la sauvegarde.</para>
        /// </summary>
        public string TonightIgnoredUsers { get; set; } = string.Empty;

        // ------------------------------------------------------------------
        //  Mémoire réflexive : les données qui alimenteront la
        //  réflexion du LLM. Trois stores fichiers dans le répertoire de
        //  configuration du plugin (rétention 30 jours, plafonnés) :
        //  decisions.json (chaque reco émise avec sa raison + version de la
        //  fiche), run_pool.json (le « menu » soumis au LLM à chaque run),
        //  playback.json (chaque lecture terminée, avec % lu). La fiche
        //  mémoire elle-même (rédigée par le LLM, injectée dans les prompts)
        //  est gérée séparément (MemoryCard).
        // ------------------------------------------------------------------

        /// <summary>
        /// <b>Opt-in explicite (défaut <c>false</c>)</b> : si coché, chaque reco
        /// émise (« À regarder ce soir », enregistrements, rejet « Oublier »)
        /// est journalisée dans <c>decisions.json</c> avec la <b>raison</b> du
        /// LLM (l'argument de la reco) et le <b>menu de candidats</b> soumis au
        /// run (<c>run_pool.json</c>) — la matière première de l'auto-évaluation
        /// (réviser une croyance, pas un titre ; distinguer une mauvaise reco
        /// d'une erreur de classement). Écritures locales, aucune donnée
        /// envoyée à l'extérieur ; en double écriture du journal RecoLog
        /// existant (que l'analyse hebdo lit encore).
        /// </summary>
        public bool DecisionLogEnabled { get; set; } = false;

        /// <summary>
        /// <b>Opt-in explicite (défaut <c>false</c>)</b> : si coché, chaque
        /// lecture terminée est journalisée dans <c>playback.json</c> (item,
        /// usager, durée réelle, fraction lue, source bibliothèque/.strm/
        /// direct, chaîne, client, appareil, titre + série figés ; v2.14.0 :
        /// genres et classification normalisés, année, type, position dans
        /// la série, début de lecture, méthode, langues audio/sous-titres,
        /// ids de session — tout figé au moment de la lecture). C'est le
        /// signal comportemental central de la réflexion : rejet immédiat
        /// (&lt; 5 %), abandon en cours (5–50 %), contenu validé (&gt; 80 %).
        /// Aucun effet sur la lecture elle-même (best-effort) ; le
        /// pourcentage du direct reste à dériver via le snapshot EPG
        ///.
        /// </summary>
        public bool PlaybackTelemetryEnabled { get; set; } = false;

        /// <summary>
        /// <b>Opt-in explicite (défaut <c>false</c>)</b> : si coché, la tâche
        /// hebdomadaire « Mémoire réflexive » (dimanche 4 h 40) fait réécrire
        /// par le LLM sa <b>fiche mémoire</b> (~250 mots, Markdown) à partir
        /// des événements bruts de la semaine (décisions × télémétrie ×
        /// candidats écartés × snapshot EPG) — <c>memory_card.json</c>,
        /// versionnée, 4 versions précédentes conservées, échec LLM = fiche
        /// précédente conservée. La fiche est ensuite réinjectée dans les
        /// prompts (recommandations, enregistrement, chat), où elle REMPLACE
        /// les directives de la boucle de rétroaction classique. Requiert
        /// <see cref="DecisionLogEnabled"/> et <see cref="PlaybackTelemetryEnabled"/>
        /// (sans données, pas de révision).
        /// </summary>
        public bool MemoryCardEnabled { get; set; } = false;

        // ------------------------------------------------------------------
        //  Auto-programmation + popup au login (visibilité native TV).
        //  Les recommandations LLM_AI ne s'affichent que sur la page web ; les
        //  clients natifs (Android / Android TV) ne rendent pas les pages
        //  plugin HTML. L'auto-programmation crée les timers Emby des recos à
        //  enregistrer → elles ressortent dans le guide EPG natif (badge
        //  d'enregistrement) sur tous les clients. Le popup au login signale
        //  ce soir ce que l'usager peut regarder depuis sa bibliothèque.
        // ------------------------------------------------------------------

        /// <summary>
        /// <b>Opt-in explicite (défaut <c>false</c>)</b> : si coché, les
        /// recommandations du <b>record bucket</b> (programmes EPG à venir non
        /// déjà possédés, non déjà programmés, hors drop list) sont
        /// automatiquement programmées en enregistrement (SeriesTimer pour une
        /// série, Timer unique pour un film) après chaque run — tâche planifiée
        /// ET déclencheur de login. C'est ce qui fait ressortir les recos dans
        /// le guide EPG natif (badge d'enregistrement) sur Android / Android TV.
        /// <b>Règle absolue</b> : aucun timer n'est créé tant que ce flag est
        /// décoché — vérifié dans les deux chemins
        /// (<c>LlmScheduledTask</c>, <c>TonightLoginService</c>) avant tout
        /// appel à <c>AutoProgrammer.Program</c>. Le popup au login
        /// (<see cref="LoginPopup"/>) est indépendant de ce flag.
        /// <para>Auto-programmer occupe des tuners/disque : c'est une action
        /// opt-in. L'utilisateur peut annuler un timer indésirable dans Emby.</para>
        /// </summary>
        public bool AutoProgram { get; set; } = false;

        // ------------------------------------------------------------------
        //  Seuil disque du dossier d'enregistrements (RecordingDiskManager) :
        //  gate de la création de timers + passe d'étiquetage « suggestion de
        //  suppression » (le plugin ne supprime jamais de fichier lui-même).
        // ------------------------------------------------------------------

        /// <summary>
        /// Seuil d'espace libre (Go) sur le volume hébergeant le dossier
        /// d'enregistrements Live TV : quand l'espace libre passe sous ce
        /// seuil, la création de <b>nouveaux</b> timers est suspendue
        /// (<c>AutoProgrammer.Program</c> et l'endpoint Activate) — les timers
        /// déjà créés continuent d'enregistrer (Emby les possède).
        /// <c>0</c> = gate désactivée (défaut 25). Le gate échoue OUVERT :
        /// chemin d'enregistrements inconnu ou volume illisible ne bloque
        /// jamais l'enregistrement.
        /// </summary>
        public int RecordingDiskThresholdGb { get; set; } = 25;

        /// <summary>
        /// Opt-in (défaut <c>false</c>) : quand le seuil
        /// <see cref="RecordingDiskThresholdGb"/> est franchi, étiquette les
        /// enregistrements <b>visionnés</b> (par n'importe quel usager), du
        /// plus ancien au plus récent, avec le tag « AI Delete » — jusqu'à
        /// ce que la suppression de tout ce qui est tagué ramène l'espace
        /// libre au-dessus du seuil avec marge (×1.2). Chaque passe retire
        /// D'ABORD les tags précédents (reset). <b>Pure suggestion</b> : le
        /// plugin ne supprime jamais de fichier — l'usager filtre sa
        /// bibliothèque par ce tag et supprime lui-même. Les enregistrements
        /// non visionnés ne sont jamais tagués.
        /// </summary>
        public bool RecordingTaggingEnabled { get; set; } = false;

        // ------------------------------------------------------------------
        //  Badge « AI » sur les images EPG (AiBadgeEnhancer : overlay au moment
        //  du service, jamais de mutation de l'artwork stocké). Les suggestions
        //  d'enregistrement de la tâche planifiée (record bucket) ressortent
        //  avec une pastille verte + icône étincelle dans le guide natif, sur
        //  tous les clients — multilingue par design (icône sans texte).
        // ------------------------------------------------------------------

        /// <summary>
        /// Active le badge « AI » (pastille verte + icône étincelle, sans
        /// texte) sur l'image <c>Primary</c> des programmes EPG suggérés à
        /// enregistrer par la tâche planifiée. Implémenté par
        /// <c>AiBadgeEnhancer</c> (pipeline <c>IImageEnhancer</c> d'Emby) :
        /// <b>overlay au moment du service</b> — l'artwork stocké n'est jamais
        /// modifié, donc l'enregistrement importé garde l'image d'origine (le
        /// badge « disparaît » naturellement une fois l'émission enregistrée)
        /// et un refresh EPG est sans effet. Défaut <c>true</c> (non destructif).
        /// </summary>
        public bool AiBadgeEnabled { get; set; } = true;

        /// <summary>
        /// Active le badge « déjà possédé » (pastille jaune, sans icône) sur
        /// l'image <c>Primary</c> des programmes EPG dont l'émission figure
        /// déjà dans la bibliothèque (série par <c>SeriesName</c>, film par
        /// <c>Name</c> — même rapprochement par nom normalisé que l'exclusion
        /// biblio des outils <c>epg_series</c>/<c>epg_movies</c> :
        /// <c>GetEmbyInfoTool.Norm</c>). L'usager sait ainsi dans le guide
        /// qu'il n'a pas intérêt à enregistrer ce programme. Même mécanisme
        /// que <see cref="AiBadgeEnabled"/> (overlay au service, artwork
        /// jamais modifié), clé de cache distincte (transition AI → possédé
        /// régénérée). Défaut <c>true</c> (non destructif).
        /// <para>Coût maîtrisé : l'ensemble des noms possédés est reconstruit
        /// au plus toutes les 10 minutes (2 requêtes library), jamais par
        /// demande d'image. NB — granularité « émission » : le badge jaune
        /// suit le <b>nom</b> de série/film, donc une <b>nouvelle saison</b>
        /// d'une série possédée porte aussi le jaune (c'est le même nom) ;
        /// le badge vert suit le record bucket (même filtre que .strm/
        /// AutoProgrammer, qui excluent le possédé via <c>library_id</c>) —
        /// les deux filtres restent cohérents entre eux.</para>
        /// </summary>
        public bool AiOwnedBadgeEnabled { get; set; } = true;

        /// <summary>
        /// <see cref="BaseItem.InternalId"/> (long) des programmes EPG
        /// porteurs du badge « AI » — persistance <b>plugin-side</b> (pas
        /// éditée dans la page de config, carry-forward JS comme
        /// <see cref="StrmSecret"/>). Réécrite à chaque run de la tâche
        /// planifiée (rapprochement « tout remplacer » : les suggestions de la
        /// veille ne badgent plus) ; rechargée au démarrage du plugin
        /// (<c>Plugin</c> ctor → <c>AiBadgeRegistry.LoadFrom</c>). Les entrées
        /// périmées (<c>EndDate</c> passé) sont ignorées au moment du service
        /// (<c>AiBadgeEnhancer.Supports</c>).
        /// </summary>
        public List<long> AiBadgeProgramIds { get; set; } = new List<long>();

        /// <summary>
        /// Active le popup (toast) au login + la notification cloche persistante
        /// qui signale ce soir ce que l'usager peut regarder (watch bucket :
        /// enregistrements non visionnés, bibliothèque). Indépendant de
        /// <see cref="AutoProgram"/> : le popup des suggestions à regarder
        /// s'affiche au login même sans auto-programmation. Défaut <c>true</c>.
        /// La cloche (deep-link) reste même si le toast échoue (session fermée
        /// avant la fin du run LLM) ou si le client ne supporte pas
        /// <c>DisplayMessage</c>.
        /// </summary>
        public bool LoginPopup { get; set; } = true;

        /// <summary>
        /// Active les toasts d'enregistrement des recommandations « AI
        /// Tonight » (v2.4.0) : quand l'enregistrement d'un programme
        /// recommandé <b>live</b> démarre (il passe à l'antenne — nudge « ça
        /// commence ») puis quand il se COMPLÈTE (« prêt à regarder »),
        /// l'usager dont le dernier résultat Tonight contenait ce programme
        /// reçoit un toast sur ses sessions actives + une notification
        /// cloche persistante. Purement informatif — aucune action sur les
        /// timers ou la bibliothèque. Garde de fraîcheur fixe : résultat de
        /// moins de 48 h ; recos <c>source="recording"</c> jamais appariées
        /// (un timer quotidien ne doit pas toaster pour une reco « regarde
        /// l'épisode déjà enregistré »). Fail-open silencieux : événement non
        /// résolvable → pas de toast, pas d'erreur. Défaut <c>true</c>,
        /// gated par <see cref="TonightEnabled"/>.
        /// </summary>
        public bool TonightRecordingToast { get; set; } = true;

        /// <summary>
        /// Durée d'affichage (secondes) du toast au login. Le toast est texte
        /// seul (pas de bouton) — d'où la cloche deep-link en complément. Défaut
        /// 8. Ne s'applique qu'aux clients supportant <c>DisplayMessage</c>.
        /// </summary>
        public int LoginPopupSeconds { get; set; } = 8;

        // ------------------------------------------------------------------
        //  Bibliothèque .strm/.nfo dédiée (surface native des recos à enregistrer).
        //  Alternative manuelle à AutoProgram : au lieu de programmer tous les
        //  timers d'un coup, la tâche planifiée écrit une carte .strm + .nfo par
        //  reco du record bucket dans une bibliothèque Emby dédiée. L'usager
        //  parcourt la bibliothèque ; lire une carte appelle l'endpoint
        //  /Plugins/LLMAI/Activate qui crée le timer puis renvoie une vidéo de
        //  confirmation. Indépendant de AutoProgram (les deux peuvent cohabiter,
        //  le dedup évite les timers en double).
        // ------------------------------------------------------------------

        /// <summary>
        /// <b>Opt-in explicite (défaut <c>false</c>)</b> : si coché, après chaque
        /// run de la tâche planifiée, le plugin écrit une carte
        /// <c>.strm</c>+<c>.nfo</c>+poster par reco du <b>record bucket</b>
        /// (programmes EPG à venir, non possédés) dans la bibliothèque Emby
        /// nommée <see cref="StrmLibraryName"/>. Lire la carte déclenche
        /// l'enregistrement via l'endpoint <c>/Plugins/LLMAI/Activate</c>.
        /// Indépendant de <see cref="AutoProgram"/>.
        /// </summary>
        public bool StrmLibraryEnabled { get; set; } = false;

        /// <summary>
        /// Nom de la bibliothèque Emby dédiée (ex. « AI Suggestions ») où écrire
        /// les cartes .strm/.nfo. L'utilisateur doit créer cette bibliothèque
        /// (type « Films » ou « Contenu mixte ») pointant vers un dossier vide
        /// avant d'activer <see cref="StrmLibraryEnabled"/>. Résolue en chemin
        /// disque au moment de la génération via
        /// <c>ILibraryManager.GetVirtualFolders</c>. Vide = la feature est
        /// inactive (log d'avertissement).
        /// </summary>
        public string StrmLibraryName { get; set; } = "";

        /// <summary>
        /// Jeton de capacité (capability token) embarqué dans l'URL
        /// <c>.strm</c> et vérifié par l'endpoint <c>/Plugins/LLMAI/Activate</c>.
        /// L'URL <c>.strm</c> est demandée par le lecteur média lors de la
        /// lecture, qui ne transmet pas les en-têtes d'auth Emby : ce jeton est
        /// donc la seule gate d'accès (l'URL est la capacité). Auto-généré
        /// (aléatoire) au premier run si vide, puis persisté via
        /// <c>Plugin.Instance.SaveConfiguration</c>. Non éditable dans la page
        /// de config.
        /// </summary>
        public string StrmSecret { get; set; } = "";

        // ------------------------------------------------------------------
        //  Identification des enregistrements orphelins (tâche planifiée
        //  quotidienne). Repère les enregistrements DVR non identifiés (sans id
        //  IMDb/TMDB — souvent des titres québécois absents du catalogue TMDB),
        //  tente de les résoudre (S1 nettoyage + recherche multilingue, puis S2
        //  proposition LLM d'un id IMDb validé via TMDB /find), écrit l'id +
        //  métadonnées + affiche, et verrouille le titre EPG pour qu'Emby ne
        //  l'écrase pas. Indépendant de la recommandation.
        // ------------------------------------------------------------------

        /// <summary>
        /// <b>Opt-in explicite (défaut <c>false</c>)</b> : active la tâche
        /// planifiée quotidienne d'identification des enregistrements orphelins.
        /// <c>false</c> = la tâche est inactive (no-op). Modifie les métadonnées
        /// d'enregistrements — d'où l'opt-in.
        /// </summary>
        public bool OrphanIdentifyEnabled { get; set; } = false;

        /// <summary>
        /// Si <c>true</c>, la tâche n'écrit rien : elle logue seulement les
        /// orphelins trouvés et la résolution proposée (S1/S2) + un bilan. Sert
        /// à valider la qualité des résolutions avant de basculer en application
        /// automatique. Défaut <c>false</c>.
        /// </summary>
        public bool OrphanIdentifyDryRun { get; set; } = false;

        /// <summary>
        /// Si <c>true</c>, la tâche retraite les orphelins déjà marqués
        /// <c>llmai-needs-review</c> (au lieu de les sauter) — utile pour refaire
        /// passer les items à revoir (needs-review) par S3 (recherche web) une fois SearXNG
        /// configuré. Les items déjà <c>llmai-identified</c> restent sautés. En cas
        /// de résolution réussie, le tag <c>needs-review</c> est remplacé par
        /// <c>identified</c>. Défaut <c>false</c>.
        /// </summary>
        public bool OrphanRetryNeedsReview { get; set; } = false;

        /// <summary>
        /// Active l'étape <b>S3</b> d'identification par recherche web (SearXNG,
        /// via <see cref="SearXngUrl"/> — repli Ollama cloud) : extraction d'ids
        /// IMDb dans les résultats puis validation TMDB + juge synopsis. Résout
        /// les titres paraphrasés québécois que ni S1 ni le LLM ne connaissent.
        /// Défaut <c>true</c> (inopérant si SearXNG/clé Ollama absents).
        /// </summary>
        public bool OrphanSearXngEnabled { get; set; } = true;

        /// <summary>
        /// Active l'étape <b>S0</b> : recherche native Emby
        /// (<c>IProviderManager.GetRemoteSearchResults</c> — le moteur du
        /// dialogue « Identifier ») comme premier tri des orphelins, avant la
        /// recherche TMDB multilingue S1. Candidats soumis à la porte
        /// d'acceptation commune (titre + année + juge synopsis). Défaut
        /// <c>true</c> ; inopérant sans clé TMDB (les fiches détaillées
        /// proviennent toujours de TMDB).
        /// </summary>
        public bool OrphanEmbyFirstPass { get; set; } = true;

        /// <summary>
        /// Active la <b>recherche « Identifier » assistée</b> (v2.23.0) :
        /// l'extension s'ajoute comme fournisseur de recherche dans le
        /// dialogue <b>Identifier</b> d'Emby (types film + série). À chaque
        /// recherche : candidats TMDB triés (titre exact d'abord, année
        /// concordante ensuite, sans filtre d'année), fiches pont MCC pour
        /// les titres de distribution québécois, et renfort LLM corroboré
        /// (miroir S2) uniquement quand aucun titre exact n'émerge.
        /// <para>Le fournisseur ne pose rien : la fiche choisie par l'usager
        /// est appliquée par le geste standard d'Emby. Deux plombages
        /// s'appliquent : l'armement par bibliothèque
        /// (<see cref="AiIdentifyLibraryArmer"/> — le dialogue d'un item
        /// existant n'interroge que les fournisseurs activés de sa
        /// bibliothèque) et l'interface de métadonnées (volontairement
        /// muette — exigée pour l'énumération, jamais consultée en
        /// automatique). Défaut <c>true</c>.</para>
        /// </summary>
        public bool IdentifyAiSearchEnabled { get; set; } = true;

        /// <summary>
        /// <b>Opt-in explicite (défaut <c>false</c>)</b> : validation à la fin de
        /// chaque enregistrement (<see cref="RecordingWatcher"/>) : la vérité EPG
        /// (titre/synopsis/année du programme du guide) est figée à la fin de la
        /// diffusion, l'id posé par les providers automatiques d'Emby est audité
        /// par le juge synopsis (match → verrous + tag identifié ; mismatch →
        /// retrait des ids + reprise du pipeline d'identification), et les
        /// enregistrements non identifiés passent immédiatement dans le même
        /// pipeline. Vérifiée à chaque événement (activable sans redémarrage).
        /// Modifie les métadonnées d'enregistrements — d'où l'opt-in.
        /// </summary>
        public bool OrphanValidateOnRecordingEnd { get; set; } = false;

        /// <summary>
        /// <b>Opt-in explicite (défaut <c>false</c>)</b> : audit des items taggés
        /// <c>llmai-not-found</c>/<c>llmai-needs-review</c> qui ont reçu des ids
        /// provider <b>entre-temps</b> (identification tardive d'Emby — parfois
        /// fausse, ex. un titre d'émission jeunesse rattrapé sur un drama
        /// homonyme). La fiche TMDB de l'id posé est relue et confrontée au
        /// titre de l'item (garde lexicale) : match → verrous + migration du
        /// tag vers <c>llmai-identified</c> ; mismatch → retrait des ids +
        /// reprise immédiate du pipeline S1→S2→S3 (auto-remédiation). Respecte
        /// le dry-run. Modifie les métadonnées — d'où l'opt-in.
        /// </summary>
        public bool OrphanAuditTaggedIds { get; set; } = false;

        /// <summary>
        /// Titres exclus de la passe d'identification des orphelins —
        /// <b>une entrée par ligne</b>. Une entrée correspond au titre de
        /// l'item (casse et accents tolérés) s'il est <b>égal</b> à
        /// l'entrée ou s'il <b>commence par elle suivie d'une frontière de
        /// mot</b> (caractère non alphanumérique — « Le téléjournal »
        /// attrape « Le téléjournal avec Claudine Bourbonnais », jamais
        /// « Le téléjournaliste »). Item exclu = ignoré d'office par la
        /// passe : aucun appel S0/S1/S2/S3, aucune étiquette — conçu pour
        /// les enregistrements éphémères volontairement non identifiés
        /// (ex. les nouvelles quotidiennes, regardées puis supprimées :
        /// aucun catalogue ne les identifiera jamais, chaque passe y
        /// brûlait des appels pour rien). La vérité EPG continue d'être
        /// figée au store par la validation en fin d'enregistrement (sans
        /// coût LLM). Vide = aucune exclusion. Défaut vide.
        /// </summary>
        public string OrphanExcludedTitles { get; set; } = string.Empty;

        // ------------------------------------------------------------------
        //  Audit santé système (endpoint à la demande /Plugins/LLMAI/Audit).
        //  Indépendant de la recommandation : un run agent dédié interroge
        //  l'outil `system_audit` (12 actions : télémétrie, logs, transcodage,
        //  matériel/OS, disque, et — si activé — remédiation) puis produit un
        //  rapport Markdown de santé (constats + actions recommandées).
        // ------------------------------------------------------------------

        /// <summary>
        /// Active l'endpoint d'audit <c>GET /Plugins/LLMAI/Audit</c> et le bouton
        /// « Lancer l'audit » de la page de config. <c>false</c> = l'endpoint
        /// renvoie une réponse désactivée (pas de run LLM). Défaut <c>true</c>.
        /// L'audit reste réservé aux administrateurs (vérifié côté endpoint).
        /// </summary>
        public bool AuditEnabled { get; set; } = true;

        /// <summary>
        /// <b>Opt-in explicite (défaut <c>false</c>)</b> : si coché, les trois
        /// actions de remédiation de l'outil <c>system_audit</c> —
        /// <c>stop_session</c> (arrêter la lecture d'une session),
        /// <c>trigger_task</c> (déclencher une tâche planifiée) et
        /// <c>send_message</c> (notifier un usager) — peuvent être exécutées par
        /// le LLM. Tant que ce flag est décoché, ces actions renvoient une
        /// erreur (le LLM doit alors se contenter de recommander l'action dans
        /// son rapport, sans l'exécuter). Double contrôle : le prompt d'audit
        /// demande aussi au LLM de ne JAMAIS exécuter de remédiation sans
        /// demande explicite de l'usager — ce flag ne fait qu'ouvrir la
        /// <i>capacité</i>, pas autoriser l'autonomie.
        /// </summary>
        public bool AuditRemediationEnabled { get; set; } = false;

        /// <summary>
        /// Template du prompt envoyé au LLM pour l'audit santé (message user).
        /// Éditable dans la page de config (textarea + « Réinitialiser ») ;
        /// le défaut vient de <see cref="DefaultPrompts"/> (source de vérité
        /// unique). L'éventuel paramètre <c>Focus</c> de l'endpoint (ex.
        /// « transcoding », « disk ») est ajouté à ce template à l'exécution
        /// pour orienter l'audit. NB : les garde-fous de remédiation ne
        /// dépendent PAS de ce texte — ils vivent dans AUDIT_WORKFLOW
        /// (system prompt, LlmRunner) et la gate AuditRemediationEnabled.
        /// </summary>
        public string AuditPrompt { get; set; } = DefaultPrompts.Fr.AuditPrompt;

        /// <summary>
        /// Stratégie d'exécution de l'audit santé.
        /// <list type="bullet">
        /// <item><c>single</c> (défaut) : une seule boucle agent — le LLM appelle
        ///   lui-même l'outil <c>system_audit</c> de façon adaptative (peut
        ///   creuser un journal suite à un constat). Convient à un modèle
        ///   costaud (cloud). C'est le seul mode où la remédiation peut être
        ///   <i>exécutée</i> (si <see cref="AuditRemediationEnabled"/> est activé).</item>
        /// <item><c>deterministic</c> : le C# rassemble lui-même toutes les
        ///   sondes read-only (zéro appel LLM pour le rassemblement), puis un
        ///   seul passage LLM <i>sans outils</i> synthétise le rapport à partir
        ///   du digest. Conçu pour un modèle local/plus modeste (ex. gemma4) :
        ///   on retire du LLM l'orchestration multi-outils (son point faible)
        ///   et on ne lui laisse que la synthèse de texte fourni (son point
        ///   fort). Mode lecture-seule au sens exécution : la remédiation y est
        ///   toujours report-only (le LLM n'a pas d'outil pour l'exécuter).</item>
        /// </list>
        /// </summary>
        public string AuditMode { get; set; } = "single";

        // ------------------------------------------------------------------
        //  « Gestion bibliothèque » (v2.10.0) : évaluation LLM de la
        //  bibliothèque pour SUGGÉRER des suppressions. À la demande
        //  (bouton de la page de config) ou en tâche planifiée ; résultat
        //  éphémère persisté en mémoire (libreview_report.json), affiché
        //  sous forme de cartes « 🗑️ Effacer / ✔️ Conserver ». Le plugin ne
        //  supprime JAMAIS lui-même : « Effacer » délègue à Emby
        //  (DeleteItem via endpoint admin), « Conserver » inscrit l'id dans
        //  LibReviewKeptIds (exclu des prochains runs et de l'affichage).
        //  Le tag « AI Delete » reste réservé à la passe disque.
        // ------------------------------------------------------------------

        /// <summary>
        /// Active la tâche planifiée « Gestion bibliothèque » (évaluation LLM
        /// des suppressions, deux runs films/séries) et l'onglet/outils de la
        /// page de config. Défaut <c>false</c> (opt-in — consomme du LLM).
        /// </summary>
        public bool LibReviewEnabled { get; set; } = false;

        /// <summary>
        /// Champ « planification | prompt » de la tâche : la partie GAUCHE
        /// devant '|' alimente <c>GetDefaultTriggers</c> (ex.
        /// « 10 5 * * 0 », cron restreint — 0=dimanche), la partie DROITE est
        /// le prompt du run FILMS. Même convention que <see cref="ScheduleTask"/>.
        /// </summary>
        public string LibReviewTask { get; set; } = DefaultPrompts.Fr.LibReviewTask;

        /// <summary>
        /// Prompt du run SÉRIES de la même tâche (sans planification —
        /// celle-ci ne vient que de <see cref="LibReviewTask"/>), même
        /// convention que <see cref="ScheduleTaskMovies"/>.
        /// </summary>
        public string LibReviewTaskSeries { get; set; } = DefaultPrompts.Fr.LibReviewTaskSeries;

        /// <summary>
        /// Consigne par défaut du run planifié (texte libre passé au LLM en
        /// complément des prompts, ex. « focus sur les doublons DVR cette
        /// semaine »). Le lancement manuel depuis la page de config peut
        /// passer sa propre consigne. Vide = aucune consigne.
        /// </summary>
        public string LibReviewBrief { get; set; } = "";

        /// <summary>
        /// Liste « Conserver » persistante : tableau JSON d'ids InternalId
        /// (en chaînes, ex. <c>["147321","147322"]</c>) que l'admin a choisi
        /// de conserver. Ces ids sont EXCLUS du pool envoyé au LLM lors des
        /// prochains runs ET exclus de l'affichage des cartes (chaque item
        /// affiché est revalidé côté serveur au GET : id existant et non
        /// conservé). Alimenté par le bouton « ✔️ Conserver ».
        /// </summary>
        public string LibReviewKeptIds { get; set; } = "";

        /// <summary>
        /// Plafond de candidats envoyés au LLM par run (films, puis séries
        /// séparément). Défaut 60.
        /// </summary>
        public int LibReviewMaxBatch { get; set; } = 60;

        /// <summary>
        /// Âge minimum (en jours) d'un film JAMAIS VU pour entrer dans le
        /// pool « canards boîteux » du run films (v2.11.0, critère : DateCreated &lt; il y a 1 an). 0 = désactivé
        /// (comportement antérieur : seuls les films vus étaient candidats).
        /// Défaut 365.
        /// </summary>
        public int LibReviewUnplayedMinDays { get; set; } = 365;

        /// <summary>
        /// Injecte dans le prompt du run films un profil de goûts de
        /// l'administrateur (historique de visionnage + favoris —
        /// permet au LLM de justifier « sans lien avec les
        /// goûts constatés »). v2.11.0. Défaut true.
        /// </summary>
        public bool LibReviewTasteProfile { get; set; } = true;

        /// <summary>
        /// Usager propriétaire du profil de goûts « Gestion bibliothèque »
        /// (v2.13.0, même mécanique que
        /// <see cref="TonightUserName"/> pour la playlist/favoris Tonight) :
        /// nom d'usager Emby — résolution exacte puis repli insensible à la
        /// casse (pattern <c>GetEmbyInfoTool.ResolveUser</c>). Vide = repli
        /// premier usager administrateur, sinon premier usager
        /// (comportement antérieur inchangé). La portée est STRICTEMENT le
        /// profil de goûts injecté au prompt (films + séries) — les POOLS de
        /// candidats restent calculés sur la bibliothèque entière (union des
        /// vus de tous les usagers).
        /// </summary>
        public string LibReviewTasteUser { get; set; } = string.Empty;

        /// <summary>
        /// Médiathèques EXCLUES de l'évaluation « Gestion bibliothèque »
        /// (v2.16.1) : tableau JSON d'<b>ItemId</b> de VirtualFolder (chaînes,
        /// ex. <c>["101262","148313"]</c>), cochées dans la page de config.
        /// Une médiathèque exclue ne fournit AUCUN candidat (films ni séries)
        /// — c'est un « Conserver » à l'échelle de la médiathèque, dynamique :
        /// tout média futur sous cette racine est exclu d'office.
        /// Indépendamment de ce champ, sont TOUJOURS exclues (résolues à
        /// chaque run) : les médiathèques dont le CollectionType n'est pas
        /// vidéo (musique, livres, jeux, boxsets, playlists…), la bibliothèque
        /// .strm du plugin (<see cref="StrmLibraryName"/>) et toute médiathèque
        /// contenant la racine DVR des enregistrements. Vide = aucune
        /// exclusion manuelle (comportement antérieur pour les biblio vidéo).
        /// </summary>
        public string LibReviewExcludedLibraries { get; set; } = "";

        // ------------------------------------------------------------------
        //  Atelier de langues (v1.17.0) : génération/entretien des langues
        //  d'interface par le LLM du plugin (gabarit du run détaché d'audit ;
        //  doses validées → fichier LLM_AI_i18n.json, à côté duquel vit
        //  l'overlay communautaire). La config ne mémorise QUE le dernier
        //  code de langue saisi (confort de saisie) — aucune option
        //  d'exécution n'y vivra : un run de génération est éphémère.
        // ------------------------------------------------------------------

        /// <summary>
        /// Dernier code de langue saisi dans le panneau « Langues d'interface »
        /// de la page de configuration (ex. « es »). Confort de reprise
        /// uniquement — la génération démarre depuis la page, chaque run étant
        /// éphémère. Normalisé à la saisie ([a-z]{2,3}) ; vide = panneau vierge.
        /// </summary>
        public string I18nGenerateLang { get; set; } = "";

        // ------------------------------------------------------------------
        //  Chat interactif (endpoint POST /Plugins/LLMAI/Chat, onglet
        //  « Chat en direct » de la page de config). Réutilise les backends
        //  LLM (priorités usager) et TOUS les outils existants
        //  (recommandation + system_audit) : zéro nouvel outil. Historique
        //  maintenu côté page (stateless serveur) ; le system prompt (doc
        //  outils + directives RAG) est construit serveur-side une seule
        //  fois par conversation.
        // ------------------------------------------------------------------

        /// <summary>
        /// <b>Opt-in explicite (défaut <c>false</c>)</b> : mémoire de
        /// conversation du chat. Chaque session est persistée par usager
        /// (<c>chat_memory.json</c>) ; au retour de l'usager, un appel LLM
        /// sans outils condense la session précédente en note de continuité
        /// (goûts exprimés, faits, fil ouvert) et les signaux de goût partent
        /// dans <c>decisions.json</c> (kind="chat") — la révision hebdo de la
        /// fiche mémoire les intègre. L'injection (résumé + derniers échanges)
        /// se fait dans le prompt de chat ; le bouton « Reprendre » de la page
        /// chat restaure la conversation. Échec LLM = pas de résumé, la
        /// conversation suivante continue sans (fail-open).
        /// </summary>
        public bool ChatMemoryEnabled { get; set; } = false;

        /// <summary>
        /// Budget d'actions du chat <b>par tour</b> (une question = un tour) :
        /// nombre maximal d'actions réussies toutes surfaces confondues —
        /// cartes .strm, timers d'enregistrement, tags « AI Tonight », entrées
        /// de collection, entrées de playlist, déclenchement de run. Les
        /// actions refusées par les garde-fous existants (owned-guard, drop
        /// list, dedup…) ne consomment PAS le budget. Consommation à
        /// l'<b>exécution approuvée</b> (v1.13.29 : les outils déposent une
        /// proposition sans effet ; le budget n'est vérifié/consommé que
        /// lorsque l'admin approuve la carte). <c>0</c> = chat en
        /// <b>lecture seule</b> (aucun outil d'action construit ; les
        /// approbations sont refusées).
        /// </summary>
        public int ChatActionBudget { get; set; } = 10;

        /// <summary>
        /// Plafond d'actions du chat <b>par conversation</b> (session de chat,
        /// compteur en mémoire serveur — remis à zéro au redémarrage). Borne
        /// cumulative au-delà du budget par tour, pour borner la dérive d'une
        /// session qui réformerait sa proposition indéfiniment.
        /// </summary>
        public int ChatActionConversationCap { get; set; } = 30;

        /// <summary>
        /// <b>Opt-in explicite (défaut <c>false</c>)</b> : autorise le tool de
        /// chat <c>plugin_prompts</c> (v1.13.8) — lecture des cinq
        /// prompts/directives de la config et, surtout, PROPOSITION
        /// d'écriture. L'écriture est two-phase : le tool ne fait que
        /// sérialiser la modification (chat_pending.json, expiration
        /// 10 min, une par conversation) ; elle n'est appliquée qu'au clic
        /// « Approuver » de l'admin sur la carte de diff de la page chat,
        /// en C# déterministe — le LLM n'a aucun chemin d'écriture direct.
        /// Les modes d'édition du menu déroulant (contextes, injection du
        /// texte courant + guide) restent disponibles sans ce flag : ils ne
        /// font que de la lecture.
        /// </summary>
        public bool ChatPromptsEnabled { get; set; } = false;

        // ------------------------------------------------------------------
        //  Chat externe (v1.13.21) : app compagnon (script Python autonome
        //  fourni dans chat-external/, sur le même hôte)
        //  → POST /Plugins/LLMAI/ChatExternal + POST /Plugins/LLMAI/Show.
        //  Gates : opt-in, secret partagé comparé à temps constant, requête
        //  loopback uniquement SANS X-Forwarded-For, usager Emby résolu par
        //  son nom ET présent dans la liste d'autorisation (jamais admin).
        //  Lecture seule : aucun tool d'action, aucun system_audit, aucun
        //  plugin_prompts. Tout item vu par le LLM ou projeté sur un client
        //  passe la policy parentale de l'usager résolu
        //  (<see cref="PermissionGate"/>). La navigation (Show) ne cible que
        //  la session active DE CET USAGER.
        // ------------------------------------------------------------------

        /// <summary>
        /// <b>Opt-in explicite (défaut <c>false</c>)</b> : active les
        /// endpoints externes <c>POST /Plugins/LLMAI/ChatExternal</c> (tour de
        /// chat pour l'app compagnon) et <c>POST /Plugins/LLMAI/Show</c>
        /// (navigation d'un client Emby vers la fiche d'un item). Désactivé,
        /// les deux endpoints répondent une erreur sans aucun traitement.
        /// </summary>
        public bool ExternalChatEnabled { get; set; } = false;

        /// <summary>
        /// Secret partagé du chat externe : envoyé par l'app compagnon dans
        /// le champ <c>Token</c>, comparé <c>ConstantTimeEquals</c> (aucune
        /// fuite de timing). Secret DÉDIÉ — distinct de
        /// <see cref="StrmSecret"/> : un secret par canal, révocable sans
        /// toucher l'autre. Vide = chat externe inopérant même si
        /// <see cref="ExternalChatEnabled"/> est vrai (fail-closed).
        /// </summary>
        public string ExternalChatSecret { get; set; } = "";

        /// <summary>
        /// Liste blanche des usagers Emby autorisés à parler au chat externe
        /// (nom d'usager exact, comparaison insensible à la casse). L'app
        /// compagnon authentifie son usager puis envoie son nom d'usager
        /// Emby (mêmes noms dans les deux apps) ; un nom absent de cette
        /// liste est rejeté. Les administrateurs sont TOUJOURS rejetés sur
        /// ce chemin, même listés (le chat admin reste
        /// <c>/Plugins/LLMAI/Chat</c>). Vide = aucun usager autorisé.
        /// </summary>
        public List<string> ExternalChatUsers { get; set; } = new List<string>();

        /// <summary>
        /// Nombre max de tours de chat externe PAR MINUTE (fenêtre glissante
        /// de 60 s) par usager listé — anti-spam, l'app compagnon étant une
        /// entrée usagers dans Emby et chaque tour déclenchant un appel LLM
        /// (possiblement cloud payant). <c>0</c> = illimité (déconseillé).
        /// Défaut 5. Voir <see cref="ChatRateLimiter"/>.
        /// </summary>
        public int ExternalChatMaxPerMinute { get; set; } = 5;

        /// <summary>
        /// Nombre max de tours de chat externe PAR 24 HEURES (fenêtre
        /// glissante) par usager listé. <c>0</c> = illimité. Défaut 150.
        /// Compteur en mémoire : un redémarrage d'Emby remet les compteurs
        /// à zéro. Voir <see cref="ChatRateLimiter"/>.
        /// </summary>
        public int ExternalChatMaxPerDay { get; set; } = 150;

        /// <summary>
        /// <b>Opt-in explicite (défaut <c>false</c>)</b> : autorise les
        /// usagers listés dans <see cref="ExternalChatRecordingUsers"/> (ET
        /// portant le droit natif <c>EnableLiveTvManagement</c> —
        /// <see cref="PermissionGate.CanRecordLive"/>) à programmer des
        /// enregistrements DVR via le chat externe, avec confirmation à
        /// deux phases par code à 4 chiffres (<see cref="RecordingPendingStore"/> :
        /// réservation dans un bucket serveur, code affiché à l'écran de
        /// l'app, jamais visible du LLM ; verrou après 3 codes erronés ;
        /// quota <see cref="ExternalChatRecordingMaxPerDay"/> compté à
        /// l'effet seulement). Faux = aucun tool d'enregistrement sur le
        /// chemin externe (chat inchangé, lecture seule).
        /// </summary>
        public bool ExternalChatRecordingsEnabled { get; set; } = false;

        /// <summary>
        /// Liste blanche DÉDIÉE des usagers Emby autorisés à programmer des
        /// enregistrements par le chat externe (nom d'usager exact,
        /// insensible à la casse). Vide = AUCUN usager, même si
        /// <see cref="ExternalChatRecordingsEnabled"/> est vrai
        /// (fail-closed). Porte CUMULATIVE : le droit natif d'enregistrer
        /// (<see cref="PermissionGate.CanRecordLive"/>) est exigé EN PLUS —
        /// lister un usager ne contourne jamais la policy Emby. Les
        /// administrateurs restent refusés sur tout le chemin externe.
        /// </summary>
        public List<string> ExternalChatRecordingUsers { get; set; } = new List<string>();

        /// <summary>
        /// Nombre max d'enregistrements créés PAR 24 HEURES (fenêtre
        /// glissante) par usager, via le chat externe — garde-fou dur
        /// côté serveur : le compteur ne bouge qu'à la CRÉATION réelle
        /// du timer (confirm réussi), jamais aux réservations (expirées
        /// ou refusées, elles ne paient rien). <c>0</c> = illimité
        /// (préserver le 0 à la sauvegarde). Défaut 3.
        /// </summary>
        public int ExternalChatRecordingMaxPerDay { get; set; } = 3;
    }
}
