using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Controller.Notifications;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Querying;
using MediaBrowser.Model.Serialization;
using MediaBrowser.Model.Tasks;

using MediaBrowser.Model.Logging;

namespace LLM_AI
{
    /// <summary>
    /// Tâche planifiée quotidienne (04 h) qui <b>identifie les enregistrements
    /// DVR orphelins</b> : ceux qu'Emby n'a pas réussi à identifier (aucun id
    /// IMDb/TMDB/TVDB — souvent des titres québécois absents du catalogue
    /// TMDB/TVDB, qui utilise plutôt les titres de France). L'usager corrige
    /// aujourd'hui ces cas à la main (recherche web → id IMDb) puis verrouille
    /// les champs ; cette tâche automatise la démarche.
    /// </summary>
    /// <remarks>
    /// <para>La logique de résolution par item vit dans
    /// <see cref="OrphanResolver"/> (partagée avec le
    /// <see cref="RecordingWatcher"/>, qui l'appelle à la fin de chaque
    /// enregistrement avec la vérité EPG figée) : SB ancrage bibliothèque
    /// (dossier frère homonyme portant déjà une fiche — la curation de
    /// l'usager prime sur les banques et empêche la divergence des fiches
    /// entre dossiers d'une même œuvre), S0 recherche native Emby
    /// (option <c>OrphanEmbyFirstPass</c>), S1 nettoyage + recherche TMDB
    /// multilingue, S2 proposition LLM validée par TMDB, S3 recherche web
    /// SearXNG → id IMDb. Porte d'acceptation commune : année compatible +
    /// (garde lexicale sur les voies par titre) + juge sémantique LLM dès que
    /// les deux synopsis existent, puis garde « fiche déjà portée » (un
    /// autre item porte-t-il déjà ce tmdb/tvdb/imdb ? même titre ± année →
    /// passage + log « même œuvre en deux dossiers » ; titre divergent →
    /// arbitrage du juge, rejet par prudence sinon). Repli de type : une série dont la chaîne
    /// échoue est rejouée en kind movie (film importé comme série par
    /// Emby — la fiche est alors appliquée à l'item, dont le type est
    /// conservé) ; la passe 04 h y injecte la vérité EPG différée du
    /// store (entrée d'épisode gelée « pour l'audit de sa série »),
    /// jamais dans la passe série (l'année EPG d'un épisode = année de
    /// saison, pas de l'œuvre).</para>
    /// <para><b>Application non destructive</b> : on ne remplit que les ids
    /// provider absents, un <c>Overview</c> vide, des <c>Genres</c> vides, et un
    /// poster <c>Primary</c> manquant. <b>Le <c>Name</c> EPG n'est jamais
    /// modifié</b> — il est verrouillé (<c>MetadataFields.Name</c>) pour
    /// préserver le titre d'origine (réutilisé plus tard pour scanner l'EPG à la
    /// recherche de nouveaux programmes). Les champs qu'on remplit sont
    /// également verrouillés (add-only — on ne retire jamais un verrou
    /// existant), reflétant la pratique manuelle de l'usager.</para>
    /// <para><b>Idempotence</b> via tags : <c>llmai-identified</c> (résolu) ou
    /// <c>llmai-needs-review</c> (irrésolu) — les items déjà tagués sont
    /// ignorés au passage suivant. <b>Dry-run</b> : <c>OrphanIdentifyDryRun</c>
    /// = aucune mutation, log détaillé de la résolution proposée. Best-effort :
    /// un item en erreur n'interrompt jamais le passage.</para>
    /// <para><b>Périmètre</b> : items de bibliothèque (films et séries)
    /// issus d'enregistrements DVR — une fois l'enregistrement terminé, Emby
    /// place l'item dans une bibliothèque, où il vit comme un <c>Movie</c>/<c>Series</c>
    /// normal. Les cartes <c>.strm</c> sont exclues. Découverte via
    /// <see cref="ILibraryManager.GetItemList(InternalItemsQuery)"/>.</para>
    /// </remarks>
    public class OrphanIdentifyTask : IScheduledTask
    {
        private readonly ILogger _logger;
        private readonly IServerApplicationHost _host;
        private readonly ILibraryManager _library;
        private readonly OrphanResolver _resolver;

        /// <summary>Tag posé sur un orphelin résolu (id écrit + champs verrouillés).</summary>
        public const string TagIdentified = "llmai-identified";
        /// <summary>Tag posé sur un orphelin qu'aucun stage n'a pu résoudre ALORS
        /// QUE des candidats existaient (rejetés par la porte) — à revérifier à
        /// la main ; retraitable par la passe nocturne si le retry est activé.</summary>
        public const string TagNeedsReview = "llmai-needs-review";
        /// <summary>Tag posé sur un orphelin dont le titre est absent de TOUTES
        /// les banques (aucun candidat vu à S0/S1/S2/S3) — état terminal : rien
        /// à réviser, la fiche EPG est la meilleure métadonnée disponible.
        /// GELÉ pour la passe nocturne ; réactivable en retirant le tag.</summary>
        public const string TagNotFound = "llmai-not-found";
        /// <summary>Tag posé (add-only) quand une fiche du type opposé à
        /// l'item a été acceptée — film sur un item série, ou l'inverse. Emby
        /// type l'import DVR d'après le guide : le type de l'item n'est jamais
        /// modifié, seule la fiche (ids/métadonnées/poster) porte l'œuvre
        /// correcte. Ce tag SURVIT à la confirmation du besoin-revue
        /// (contrairement à <see cref="TagNeedsReview"/>) : il sert à
        /// retrouver ces items pour replacer éventuellement le fichier dans
        /// la bibliothèque de son type (déplacement manuel — Emby ré-importe
        /// alors l'œuvre avec le bon type et le plugin la ré-identifie).</summary>
        public const string TagCrossKind = "llmai-cross-kind";

        /// <summary>
        /// Posé par le service de régularisation (<see cref="CrossKindApiService"/>)
        /// quand la copie du/des fichiers vidéo vers la bibliothèque cible a réussi
        /// (ou était déjà faite). Add-only, comme les autres tags : il marque
        /// durablement l'item pour (a) éviter les re-copies à chaque ouverture de
        /// la file et (b) distinguer « copie faite — original encore en place »
        /// dans la file d'attente. La suppression de l'original reste une action
        /// de l'usager (invariant du repo).</summary>
        public const string TagRegularized = "llmai-regularized";

        /// <summary>
        /// Posé par la file cross-kind (page de configuration) sur demande de
        /// l'admin : l'item ne doit plus être listé dans la file — ni confirmé
        /// (tag croisé), ni suspect (not-found dont le dossier vit sous la
        /// racine DVR, cas des œuvres absentes de TMDB). Cas d'usage : une
        /// vraie série pas encore dans TVDB/TMDB (ex. « Le téléjournal avec
        /// Azeb Wolde-Giorghis », nouvelle mouture de quelques semaines) que
        /// la file proposerait à chaque rafraîchissement sans jamais être
        /// régularisable. Retirable (« Ne plus ignorer ») ; l'item reste
        /// trouvable par ses tags dans Emby.</summary>
        public const string TagCrossKindIgnored = "llmai-cross-kind-ignored";

        public OrphanIdentifyTask(
            ILogger logger,
            IJsonSerializer jsonSerializer,
            ILibraryManager library,
            IUserManager users,
            ILiveTvManager liveTv,
            IServerApplicationHost host,
            IProviderManager providers)
        {
            _logger = logger;
            _host = host;
            _library = library;
            _resolver = new OrphanResolver(logger, jsonSerializer, library, users, liveTv, host, providers);
        }

        public string Name => I18n.S("task.orphan.name", I18n.ResolveDisplayLangKey(_host));

        /// <summary>Identifiant stable de la tâche (GUID dédié).</summary>
        public string Key => "f4a1c2b3-9900-4a8e-bb12-0a1b2c3d4e5f";

        public string Description => I18n.S("task.orphan.desc", I18n.ResolveDisplayLangKey(_host));

        public string Category => I18n.S("task.category", I18n.ResolveDisplayLangKey(_host));

        public bool IsHidden => false;

        public bool IsEnabled => true;

        public bool IsLogged => true;

        /// <summary>Déclencheur par défaut : quotidien à 04 h (après le nettoyage 03 h).</summary>
        public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
        {
            yield return new TaskTriggerInfo
            {
                Type = "DailyTrigger",
                TimeOfDayTicks = new TimeSpan(4, 0, 0).Ticks
            };
        }

        // ------------------------------------------------------------------
        //  Exécution
        // ------------------------------------------------------------------

        public async Task Execute(CancellationToken ct, IProgress<double> progress)
        {
            var cfg = Plugin.Instance?.Configuration;
            if (cfg == null || !cfg.OrphanIdentifyEnabled)
            {
                _logger?.Info("[LLM_AI] OrphanIdentify : tâche désactivée (OrphanIdentifyEnabled=false) — passage ignoré.");
                return;
            }

            bool dry = cfg.OrphanIdentifyDryRun;
            if (string.IsNullOrWhiteSpace(cfg.TmdbApiKey))
            {
                _logger?.Warn("[LLM_AI] OrphanIdentify : clé API TMDB absente — S1/S2 impossibles, passage annulé.");
                return;
            }

            // Langue TMDB de l'usager (ResponseLanguage → langue d'affichage → legacy → en-US).
            string userTmdb = I18n.ToTmdbLang(I18n.ResolveMetaLangKey(cfg, _host));

            bool verbose = LogGate.IsTrace(cfg, LogDomain.Orphan);
            _logger?.Info("[LLM_AI] OrphanIdentify : démarrage ({0}{1}).",
                dry ? "DRY-RUN" : "application", verbose ? ", trace" : "");

            // Vérité EPG différée pour le repli film (cross-kind) : le
            // watcher gèle l'entrée d'un épisode « couvert par l'audit de
            // sa série à la passe 04 h » — sans ce relais, cette vérité
            // mourait dans le store (rétention 7 j) et le repli film
            // courait sans année ni synopsis (cas réel : documentaire
            // importé en série, fiche film trouvée par S1 ET S3 mais
            // rejetée faute de preuve — l'année de diffusion et le
            // synopsis EPG de l'épisode auraient corroboré). Lecture
            // UNE fois par passe ; l'entrée la plus récente dont le chemin
            // vit sous le dossier de la série alimente le REPLI FILM
            // UNIQUEMENT (OrphanResolver) : la passe série reste sans
            // vérité — l'année EPG d'un épisode = année de SAISON (ex.
            // magazine S39E06 annoncé 2026, série 1988), l'y injecter
            // casserait la garde ±1 des séries longues orphelines.
            List<RecordingValidateStore.Entry> deferredEntries;
            try { deferredEntries = RecordingValidateStore.Parse(); }
            catch (Exception) { deferredEntries = null; } // tolérant : repli sans vérité

            // Exclusions par titre (config OrphanExcludedTitles) : items
            // volontairement hors du pipeline — ex. les nouvelles
            // quotidiennes, éphémères par design (enregistrées, regardées,
            // supprimées) : aucun catalogue ne les identifiera jamais et
            // chaque passe y brûlait S1+S2 (LLM) + S3 pour rien. L'entrée
            // matche le titre exact OU un préfixe suivi d'une frontière de
            // mot (casse/accents tolérés — voir MatchExcludedTitle).
            // Chargement partagé avec le RecordingWatcher (v2.20.20) :
            // même liste, même contrat des deux côtés.
            var excludedTitles = ParseExcludedTitles(cfg); // clé = titre normalisé, valeur = entrée saisie
            if (excludedTitles.Count > 0)
                _logger?.Info("[LLM_AI] OrphanIdentify : liste d'exclusion chargée — {0} entrée(s) : {1}.",
                    excludedTitles.Count, string.Join(" | ", excludedTitles.Select(kv => kv.Value)));

            // Les enregistrements DVR terminés sont importés par Emby dans une
            // bibliothèque (Movies/Series) — or GetRecordings ne retourne que les
            // enregistrements actifs/à venir, PAS les enregistrements complétés (qui
            // deviennent des items bibliothèque normaux). On scanne donc les items
            // Movie/Series de la bibliothèque et on retient les orphelins (aucun id
            // provider IMDb/TMDB/TVDB = identification Emby échouée). Les cartes
            // .strm de la bibliothèque ai_suggestions sont exclues (extension .strm).
            BaseItem[] items;
            try
            {
                items = _library.GetItemList(new InternalItemsQuery
                {
                    IncludeItemTypes = new[] { "Movie", "Series" },
                    Recursive = true,
                    EnableTotalRecordCount = false
                }) ?? Array.Empty<BaseItem>();
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                _logger?.ErrorException("[LLM_AI] OrphanIdentify : GetItemList a échoué — passage annulé.", ex, ex.Message);
                return;
            }

            int scanned = 0, orphans = 0, resolved = 0, review = 0, notFound = 0, skipped = 0, excluded = 0, errors = 0;
            // Œuvres à nommer dans la notification (seules les fiches
            // croisées NOUVELLES de cette passe — tag add-only).
            var crossItems = new List<BaseItem>();
            int total = items.Length;
            int idx = 0;

            _logger?.Info("[LLM_AI] OrphanIdentify : {0} item(s) Movie/Series en bibliothèque.", total);

            foreach (var item in items)
            {
                ct.ThrowIfCancellationRequested();
                idx++;
                try { progress?.Report((double)idx / total * 100.0); } catch { /* best-effort */ }
                scanned++;

                // Exclusion par titre : AVANT tout traitement — aucun appel
                // d'identification (S0/S1/S2/S3), aucune étiquette. Ligne
                // dédiée au journal : un silence serait indiscernable d'un
                // bug de balayage (leçon des « 0 toast(s) »).
                var excludedBy = MatchExcludedTitle(item.Name, excludedTitles);
                if (excludedBy != null)
                {
                    excluded++;
                    _logger?.Info("[LLM_AI] OrphanIdentify : « {0} » exclu par la liste (entrée « {1} ») → ignoré — aucun appel d'identification.",
                        item.Name, excludedBy);
                    continue;
                }

                // Snapshot du tag croisé AVANT traitement : le tag est
                // add-only — un gain = fiche croisée fraîchement appliquée
                // (la notification ne compte que les NOUVEAUX, jamais les
                // déjà taggés retraités).
                bool hadCross = OrphanResolver.HasTag(item, OrphanIdentifyTask.TagCrossKind);

                OrphanResolver.Status st;
                try
                {
                    // Passe nocturne : vérité EPG directe absente
                    // (comportement historique) — la vérité DIFFÉRÉE du
                    // store est résolue pour les séries et consommée par
                    // le repli film (voir MostRecentDeferredTruth). Son
                    // SeriesName (sn, v2.20.17) arme en outre la porte
                    // d'acceptation ancrée du pipeline série (clé de titre
                    // exacte + année compatible exigées — faux positif
                    // 04 h « De souche » du 2026-11-16).
                    OrphanResolver.EpgTruth deferredTruth = null;
                    if (deferredEntries != null && deferredEntries.Count > 0
                        && item.GetType().Name.IndexOf("Series", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        var entry = MostRecentDeferredTruth(deferredEntries, item.Path);
                        if (entry != null)
                        {
                            deferredTruth = new OrphanResolver.EpgTruth
                            {
                                // Title volontairement null : titre d'épisode ≠
                                // titre de série — repli item.Name dans le repli film.
                                Title = null,
                                SeriesName = entry.SeriesName,
                                Overview = entry.Overview,
                                Year = entry.Year,
                                Channel = entry.Channel
                            };
                        }
                    }
                    st = await _resolver.ResolveItemAsync(item, null, cfg, dry, userTmdb, verbose, ct, deferredTruth).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex)
                {
                    errors++;
                    _logger?.Warn("[LLM_AI] OrphanIdentify : erreur sur « {0} » ({1}) — item ignoré.",
                        item?.Name, ex.Message);
                    continue;
                }

                if (!hadCross && OrphanResolver.HasTag(item, OrphanIdentifyTask.TagCrossKind))
                    crossItems.Add(item);

                switch (st)
                {
                    case OrphanResolver.Status.Skipped: skipped++; break;
                    // Un item résolu, en needs-review ou introuvable était par
                    // construction un orphelin.
                    case OrphanResolver.Status.OrphanResolved: orphans++; resolved++; break;
                    case OrphanResolver.Status.NeedsReview: orphans++; review++; break;
                    case OrphanResolver.Status.NotFound: orphans++; notFound++; break;
                }
            }

            _logger?.Info(
                "[LLM_AI] OrphanIdentify : terminé. items={0} orphelins={1} résolus={2} needs-review={3} introuvables={4} ignorés(non-orphelin/.strm/déjà taggé)={5} exclus(titre)={6} erreurs={7} fiches-croisées-nouvelles={8} ({9}).",
                scanned, orphans, resolved, review, notFound, skipped, excluded, errors, crossItems.Count, dry ? "DRY-RUN" : "application");

            // Notification (pattern des tags disque) : uniquement les fiches
            // croisées NOUVELLES de cette passe — nominatives (l'œuvre y
            // est nommée) avec lien profond (fiche Emby pour un item
            // unique, file « cross-kind » sinon). La liste est vide sinon.
            if (crossItems.Count > 0)
            {
                await OrphanResolver.NotifyCrossKindAsync(
                    _host.TryResolve<INotificationManager>(),
                    _host.TryResolve<IUserManager>(),
                    cfg, _host, _logger, crossItems).ConfigureAwait(false);
            }
        }
        /// <summary>
        /// Entrée du store la plus récente dont le chemin vit sous le dossier
        /// de la série (préfixe de chemin avec frontière de séparateur,
        /// OrdinalIgnoreCase) — la vérité EPG différée d'un épisode gelé pour
        /// l'audit de sa série. Seules les entrées portant une année OU un
        /// synopsis comptent (sans preuve à injecter, le relais est un no-op).
        /// Null si aucune.
        /// </summary>
        internal static RecordingValidateStore.Entry MostRecentDeferredTruth(
            List<RecordingValidateStore.Entry> entries, string folderPath)
        {
            string folder = (folderPath ?? string.Empty).TrimEnd('\\', '/');
            if (folder.Length == 0) return null;

            RecordingValidateStore.Entry best = null;
            foreach (var e in entries)
            {
                if (e == null) continue;
                if (!e.Year.HasValue && string.IsNullOrWhiteSpace(e.Overview) && string.IsNullOrWhiteSpace(e.SeriesName)) continue;
                string p = e.Path ?? string.Empty;
                if (p.Length <= folder.Length) continue;
                if (!p.StartsWith(folder, StringComparison.OrdinalIgnoreCase)) continue;
                char sep = p[folder.Length];
                if (sep != '\\' && sep != '/') continue;
                if (best == null || e.Updated > best.Updated) best = e;
            }
            return best;
        }

        /// <summary>Charge la liste d'exclusion
        /// <see cref="PluginConfiguration.OrphanExcludedTitles"/> : une entrée
        /// par ligne, trim, doublons normalisés éliminés. Clé = titre
        /// normalisé (<see cref="NormExcludedTitle"/>), valeur = entrée
        /// saisie. Tolérant : liste vide en cas d'échec. Partagé entre la
        /// passe 04 h et le <see cref="RecordingWatcher"/> (v2.20.20) —
        /// même liste, même contrat des deux côtés.</summary>
        internal static List<KeyValuePair<string, string>> ParseExcludedTitles(PluginConfiguration cfg)
        {
            var list = new List<KeyValuePair<string, string>>();
            try
            {
                foreach (var line in ((cfg?.OrphanExcludedTitles) ?? string.Empty).Split('\n'))
                {
                    var rawEntry = line?.Trim();
                    if (string.IsNullOrEmpty(rawEntry)) continue;
                    var norm = NormExcludedTitle(rawEntry);
                    if (norm.Length == 0) continue;
                    if (!list.Any(kv => kv.Key.Equals(norm, StringComparison.Ordinal)))
                        list.Add(new KeyValuePair<string, string>(norm, rawEntry));
                }
            }
            catch { /* tolérant : liste vide */ }
            return list;
        }

        /// <summary>Normalise un titre pour la liste d'exclusion
        /// <see cref="PluginConfiguration.OrphanExcludedTitles"/> : trim,
        /// minuscule invariant, accents pliés (FormD — marques non
        /// espacées retirées). « Téléjournal » = « téléjournal ».
        /// </summary>
        private static string NormExcludedTitle(string s)
        {
            var raw = (s ?? string.Empty).Trim().ToLowerInvariant();
            if (raw.Length == 0) return string.Empty;
            string formD;
            try { formD = raw.Normalize(NormalizationForm.FormD); }
            catch { return raw; } // repli : comparaison sans pli d'accents
            var sb = new StringBuilder(formD.Length);
            foreach (var ch in formD)
                if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                    sb.Append(ch);
            return sb.ToString();
        }

        /// <summary>Retourne l'entrée (saisie d'origine) qui exclut ce
        /// titre, ou null. Correspondance : égalité, OU préfixe suivi
        /// d'une frontière de mot (caractère non alphanumérique —
        /// « Le téléjournal » attrape « Le téléjournal avec Claudine
        /// Bourbonnais », jamais « Le téléjournaliste »). Casse et
        /// accents tolérés des deux côtés.
        /// </summary>
        internal static string MatchExcludedTitle(string name, List<KeyValuePair<string, string>> patterns)
        {
            if (patterns == null || patterns.Count == 0) return null;
            var n = NormExcludedTitle(name);
            if (n.Length == 0) return null;
            foreach (var kv in patterns)
            {
                var p = kv.Key;
                if (p.Length == 0) continue;
                if (n.Equals(p, StringComparison.Ordinal)) return kv.Value;
                if (n.Length > p.Length
                    && n.StartsWith(p, StringComparison.Ordinal)
                    && !char.IsLetterOrDigit(n[p.Length]))
                    return kv.Value;
            }
            return null;
        }
    }
}