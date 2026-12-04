using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.LiveTv;
using MediaBrowser.Model.Logging;
using MediaBrowser.Model.Querying;

namespace LLM_AI
{
    /// <summary>
    /// Outil natif read-only « get_emby_info » : accède directement aux
    /// services internes Emby (DI, in-process) — pas d'API REST, pas de
    /// token. Dispatch sur <c>action</c> et ne retourne que le JSON minimal
    /// demandé (projection explicite).
    /// </summary>
    public class GetEmbyInfoTool : ILlmTool
    {
        private readonly ILibraryManager _library;
        private readonly IUserManager _users;
        private readonly ILiveTvManager _liveTv;
        private readonly IServerApplicationHost _host;
        private readonly ILogger _logger;

        public string Name => "get_emby_info";

        public string Description =>
            "Interroge la bibliothèque Emby et l'EPG (lecture seule). Retourne du JSON minimal. " +
            "Actions : summary, library, global_search, item_details, item_persons, person, " +
            "find, genre_stats, epg_series, epg_movies, epg_tonight, epg_now, scheduled, planning. " +
            "find = recherche unifiée bibliothèque+EPG (voie recommandée pour les questions génériques). " +
            "epg_tonight = liste CURATÉE pour les recommandations (filtre tes préférences genres/chaînes). " +
            "epg_now = vue informative BRUTE de l'EPG du jour (programmes en cours inclus, champ is_onair) " +
            "SANS ces filtres de préférence — appelle-le pour « qu'est-ce qui passe présentement » quand " +
            "tu veux aussi le contenu hors de tes genres favoris ; ordre chronologique. " +
            "epg_series/epg_movies acceptent query=<titre> : recherche ciblée des diffusions À VENIR de ce " +
            "titre précis (filtres de préférences bypassés) — à utiliser pour « est-ce que X passe bientôt ?». " +
            // is_scheduled : le modèle doit le relayer explicitement (v2.20.6).
            "Les résultats EPG (epg_tonight, epg_now, epg_series/epg_movies query=, find) portent " +
            "is_scheduled=true quand un enregistrement DVR est déjà programmé pour ce programme : " +
            "annote-le « déjà programmé » dans tes listes « ce qui passe ce soir », et ne propose PAS " +
            "de l'enregistrer de nouveau (la demande serait refusée comme doublon). " +
            // Chat externe : genre_stats borné à l'usager du run (v2.20.7).
            "Depuis le chat externe, genre_stats ne projette que les statistiques de l'usager du " +
            "run (tout autre nom demandé est refusé)." +
            (ParentalUser == null
                ? " item_details (admin) expose aussi path, provider_ids (tmdb/imdb/tvdb), tags et locked_fields."
                : "");

        // Le schéma est injecté dans le system prompt (bloc AVAILABLE TOOLS).
        public string ArgumentsSchema => @"{
  ""action"": ""summary | library | global_search | item_details | item_persons | person | find | genre_stats | epg_series | epg_movies | epg_tonight | epg_now | scheduled"",
  ""type"": ""(library) movie | series | episode | audio | album | book — filtre IncludeItemTypes"",
  ""query"": ""(global_search/find) terme de recherche ; (epg_series/epg_movies) titre précis à chercher dans l'EPG à venir — bypass les filtres de curation (biblio, timers, préférences genres/chaînes, flags) et retourne les diffusions de CE titre, ou une note explicite si aucune ne correspond"",
  ""name"": ""(person) nom de personne à chercher"",
  ""id"": ""(item_details / item_persons) identifiant de l'item (id renvoyé par library/global_search)"",
  ""genre"": ""(library) filtre par genre"",
  ""person"": ""(find) nom d'acteur/réalisateur — items où il apparaît"",
  ""genres"": ""(find) tableau de genres (FR ou EN brut accepté, vocabulaire normalisé)"",
  ""classification"": ""(find) classification officielle demandée (ex. 13+, PG-13, CA-14A — normalisée)"",
  ""source"": ""(find) library | epg | both (défaut both; récent/date_played: défaut library)"",
  ""user"": ""(find/genre_stats) usager pour watched/favorites/date_played (défaut: premier usager; genre_stats: tous)"",
  ""watched"": ""(find) true=uniquement vus, false=uniquement non vus (besoin user)"",
  ""favorites"": ""(find) true=uniquement favoris, false=uniquement non-favoris (besoin user)"",
  ""sort_by"": ""(library/find) recent | year | rating | name | date_played. recent = trié par DATE D'AJOUT en bibliothèque (DateCreated), PAS par visionnage. date_played = vus récemment (exige user) : action=find SEULEMENT — sur action=library il est ignoré et le résultat porte une note"",
  ""min_rating"": ""(library/find) note communautaire minimale"",
  ""types"": ""(find/global_search) tableau de types à restreindre"",
  ""premieres_only"": ""(epg_series) true pour ne garder que les S01E01 (nouvelles séries). Exclut kids/news sauf si les flags correspondants sont activés en config ; exclut documentary (sauf exclude_genres) et les séries de la biblio"",
  ""new_seasons"": ""(epg_series) true pour le mode « séries absentes » : garde les nouvelles saisons de séries déjà possédées (is_new_season=true), n'exclut que les timers, conserve les kids"",
  ""exclude_genres"": ""(epg_series / epg_movies / epg_tonight) genres à exclure. Défaut epg_series premieres_only: [""documentary"", ""news""] ; sinon []"",
  ""limit"": ""nombre max de résultats retournés. epg_* : plafond dur côté serveur (défaut config MaxSeriesBatch/MaxMovieBatch/MaxTonightBatch, après pré-tri par pertinence ; epg_tonight jusqu'à 40, epg_now jusqu'à 40 — défaut 30) ; tu peux demander moins"",
  ""offset"": ""(library/find) indice de pagination (défaut 0)""
}";

        private static readonly JsonSerializerOptions s_json = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        public GetEmbyInfoTool(
            ILibraryManager library,
            IUserManager users,
            ILiveTvManager liveTv,
            IServerApplicationHost host,
            ILogger logger)
        {
            _library = library;
            _users = users;
            _liveTv = liveTv;
            _host = host;
            _logger = logger;
        }

        /// <summary>
        /// Usager porteur du run (facultatif). Posé par <see cref="LlmRunner.BuildTools"/>
        /// pour les runs per-usager (« Watch Tonight ») : quand il est renseigné et que
        /// la policy ne porte pas <c>EnableLiveTvAccess</c>, les actions EPG
        /// (<c>epg_tonight</c>/<c>epg_series</c>/<c>epg_movies</c> et la jambe EPG de
        /// <c>find</c>) renvoient un résultat vide ET légitime (le LLM réoriente vers les
        /// enregistrements et la réserve bibliothèque). Null (tâche planifiée, chat) →
        /// comportement global inchangé. Réglé via initialiseur d'objet, le constructeur
        /// 5-arguments étant partagé par tous les call sites.
        /// </summary>
        public User RunUser { get; set; }

        /// <summary>
        /// Usager du filtre parental bibliothèque (facultatif, v1.13.21).
        /// Posé par le chat externe seulement : quand renseigné, les actions
        /// qui projettent des items de bibliothèque au LLM sont filtrées par
        /// la policy parentale de CET usager
        /// (<see cref="PermissionGate.FilterParental"/> pour
        /// <c>library</c>/<c>global_search</c>, verdict refusé pour
        /// <c>item_details</c> qui ne renvoie alors rien), la liste des
        /// usagers de <c>summary</c> ne dévoile que l'usager du run, et le
        /// chemin disque n'est plus projeté dans <c>item_details</c>. Null
        /// (tâche planifiée, chat admin) → comportement global inchangé.
        /// Distinct de <see cref="RunUser"/> pour ne PAS changer le
        /// comportement des runs reco existants qui portent déjà un usager.
        /// </summary>
        public User ParentalUser { get; set; }

        /// <summary>
        /// L'EPG est-il consultable pour ce run ? Raison du résultat vide quand
        /// non (note renvoyée au LLM), null si consultable.
        /// </summary>
        private string EpgBlockedReason()
        {
            if (RunUser != null && !PermissionGate.CanWatchLive(RunUser))
                return "EPG indisponible : la TV en direct n'est pas accessible pour cet usager";
            return null;
        }

        /// <summary>
        /// Filtre parental EPG du chat externe (v1.13.21) : <c>true</c> si
        /// aucun <see cref="ParentalUser"/> (no-op) ou si le programme porte
        /// une cote autorisée pour CET usager
        /// (<see cref="PermissionGate.IsEpgAllowed"/>, même verdict que Watch
        /// Tonight phase 2). Appliqué aux actions epg_* et à la jambe EPG de
        /// <c>find</c> — un programme au-dessus de la cote de l'usager
        /// n'est jamais projeté (titre ni synopsis).
        /// </summary>
        private bool EpgAllowed(BaseItemDto p)
        {
            if (ParentalUser == null || p == null) return true;
            var loc = _host?.TryResolve<MediaBrowser.Model.Globalization.ILocalizationManager>();
            return PermissionGate.IsEpgAllowed(ParentalUser, loc, p.OfficialRating,
                p.Tags ?? Array.Empty<string>(), out _) == PermissionGate.ParentalVerdict.Allowed;
        }

        /// <summary>ids provider non vides d'un item (find, chat admin) ; null
        /// si aucun — absent du JSON (WhenWritingNull).</summary>
        private static Dictionary<string, string> FindProviderIds(BaseItem i)
        {
            if (i?.ProviderIds == null || i.ProviderIds.Count == 0) return null;
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in i.ProviderIds)
                if (!string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value))
                    dict[kv.Key] = kv.Value;
            return dict.Count > 0 ? dict : null;
        }

        /// <summary>URL publique Emby pour construire les image_url.</summary>
        private string EmbyUrl => Plugin.Instance?.Configuration?.EmbyPublicUrl;

        public Task<string> ExecuteAsync(JsonElement args, CancellationToken ct)
        {
            // Garde-fou : arguments optionnels (le LLM peut omettre le bloc).
            if (args.ValueKind != JsonValueKind.Object)
                args = default;

            string action = OptString(args, "action") ?? "summary";
            try
            {
                string result;
                switch (action.ToLowerInvariant())
                {
                    case "summary":       result = Summary(args); break;
                    case "library":       result = Library(args); break;
                    case "global_search": result = GlobalSearch(args); break;
                    case "item_details":  result = ItemDetails(args); break;
                    case "item_persons":   result = ItemPersons(args); break;
                    case "person":         result = Person(args); break;
                    case "find":          result = Find(args); break;
                    case "genre_stats":   result = GenreStats(args); break;
                    case "epg_series":
                    case "epg_movies":
                    case "epg_tonight":
                    case "epg_now":
                        {
                            // Gate droit TV en direct (run per-usager) : résultat
                            // vide ET légitime, pas une erreur — le LLM réoriente
                            // vers les enregistrements et la réserve bibliothèque.
                            string epgBlocked = EpgBlockedReason();
                            if (epgBlocked != null)
                            {
                                _logger?.Info("[LLM_AI] get_emby_info : action {0} bloquée — {1} (usager={2})",
                                    action, epgBlocked, RunUser.Name);
                                result = JsonSerializer.Serialize(new { total = 0, note = epgBlocked }, s_json);
                            }
                            else if (action.Equals("epg_series", StringComparison.OrdinalIgnoreCase))
                                result = EpgSeries(args);
                            else if (action.Equals("epg_movies", StringComparison.OrdinalIgnoreCase))
                                result = EpgMovies(args);
                            else if (action.Equals("epg_now", StringComparison.OrdinalIgnoreCase))
                                result = EpgTonight(args, uncurated: true);
                            else
                                result = EpgTonight(args);
                            break;
                        }
                    case "scheduled":     result = Scheduled(); break;
                    case "planning":      result = Scheduled(); break;
                    case "recordings":    result = Recordings(args); break;
                    default:
                        result = Err($"action inconnue : {action}");
                        break;
                }
                _logger?.Info("[LLM_AI] get_emby_info action={0} -> {1}", action, Truncate(result, 200));
                return Task.FromResult(result);
            }
            catch (Exception ex)
            {
                _logger?.ErrorException("[LLM_AI] get_emby_info action={0} a levé : {1}", ex, action, ex.Message);
                return Task.FromResult(Err(ex.Message));
            }
        }

        // ------------------------------------------------------------------
        //  Actions
        // ------------------------------------------------------------------

        private string Summary(JsonElement args)
        {
            int movies   = Count("Movie");
            int series    = Count("Series");
            int episodes  = Count("Episode");
            int albums    = Count("MusicAlbum");
            int songs     = Count("Audio");
            var userNames = ParentalUser != null
                ? new[] { ParentalUser.Name }   // chat externe : ne dévoile que l'usager du run
                : _users.GetUserList(new UserQuery())
                                  .Select(u => u.Name).Where(n => !string.IsNullOrEmpty(n)).ToArray();

            var result = new
            {
                server = new
                {
                    name = _host.FriendlyName,
                    port = _host.HttpPort,
                    version = _host.AvailableVersion?.ToString()
                },
                library = new { movies, series, episodes, albums, songs },
                users = userNames
            };
            return JsonSerializer.Serialize(result, s_json);
        }

        private string Library(JsonElement args)
        {
            string type = OptString(args, "type") ?? "movie";
            int limit = OptInt(args, "limit", 20);
            int offset = OptInt(args, "offset", 0);
            string genre = OptString(args, "genre");
            // « query » est le nom documenté pour find/global_search : le modèle le
            // reporte ici, et il était ignoré (liste complète sans rapport).
            string search = OptString(args, "search") ?? OptString(args, "query");
            string sortBy = (OptString(args, "sort_by") ?? "recent").ToLowerInvariant();
            double? minRating = OptDouble(args, "min_rating");

            // date_played n'est servi que par find (tri SQL + dates de visionnage) :
            // on substitue recent ET on le dit via une note (pas un Err, qui
            // déclencherait un retry lent) — sinon le modèle prend des ajouts
            // pour des visionnages (v2.20.2).
            string sortNote = null;
            if (sortBy == "date_played")
            {
                sortBy = "recent";
                sortNote = "sort_by=date_played ignoré sur action=library : liste triée par date d'ajout " +
                           "(recent). Pour les contenus VUS récemment, appelle action=find avec sort_by=date_played.";
                _logger?.Info("[LLM_AI] library : sort_by=date_played non supporté — repli sur recent + note");
            }

            var query = new InternalItemsQuery
            {
                IncludeItemTypes = new[] { MapType(type) },
                Recursive = true,
                Limit = null,           // on récupère tout, on trie en C#, on pagine ensuite
                EnableTotalRecordCount = false
            };
            if (!string.IsNullOrEmpty(genre))   query.Genres = new[] { genre };
            if (!string.IsNullOrEmpty(search))  query.SearchTerm = search;
            if (minRating.HasValue)             query.MinCommunityRating = minRating.Value;

            var items = _library.GetItemList(query) ?? Array.Empty<BaseItem>();
            if (ParentalUser != null)
            {
                var filtered = PermissionGate.FilterParental(ParentalUser, items, _logger);
                items = filtered.ToArray();
            }
            items = SortItems(items, sortBy);
            var page = items.Skip(offset).Take(Math.Max(1, limit));

            var proj = page.Select(i => new
            {
                id = i.InternalId.ToString(),
                name = i.Name,
                type = TypeLabel(i),
                year = i.ProductionYear,
                rating = i.CommunityRating,
                genres = i.Genres,
                overview = Truncate(i.Overview, 150),
                // Ancre le tri « recent » : date d'AJOUT, pas de visionnage.
                date_created = Local(i.DateCreated),
                image_url = ImageUrl(i.InternalId)
            });

            // note absente du JSON quand null (WhenWritingNull).
            return JsonSerializer.Serialize(new
            {
                total = items.Length,
                results = proj,
                note = JoinNotes(sortNote, IgnoredArgsNote(args, s_libraryArgs))
            }, s_json);
        }

        private string GlobalSearch(JsonElement args)
        {
            string query = OptString(args, "query");
            if (string.IsNullOrWhiteSpace(query))
                return Err("paramètre 'query' requis pour global_search");

            int limit = OptInt(args, "limit", 20);
            var types = OptStringArray(args, "types");

            var q = new InternalItemsQuery
            {
                SearchTerm = query,
                Recursive = true,
                Limit = limit
            };
            if (types != null && types.Length > 0)
                q.IncludeItemTypes = types.Select(MapType).Distinct().ToArray();

            var items = _library.GetItemList(q) ?? Array.Empty<BaseItem>();
            if (ParentalUser != null)
                items = PermissionGate.FilterParental(ParentalUser, items, _logger).ToArray();

            var proj = items.Select(i => new
            {
                id = i.InternalId.ToString(),
                name = i.Name,
                type = TypeLabel(i),
                year = i.ProductionYear,
                overview = Truncate(i.Overview, 100),
                image_url = ImageUrl(i.InternalId)
            });

            return JsonSerializer.Serialize(new { total = items.Length, results = proj }, s_json);
        }

        private string ItemDetails(JsonElement args)
        {
            string idStr = OptString(args, "id");
            if (string.IsNullOrWhiteSpace(idStr))
                return Err("paramètre 'id' requis pour item_details");

            // Id interne (InternalId, forme renvoyée par library/global_search)
            // ou Guid hérité — cf. ItemIdResolver.
            var item = ItemIdResolver.Resolve(_library, idStr);
            if (item == null)
                return Err($"item introuvable : {idStr}");

            // Chat externe : la policy parentale de l'usager jugé est la loi —
            // un item refusé ne révèle RIEN (ni détail ni raison de cote).
            if (ParentalUser != null &&
                PermissionGate.IsParentallyAllowed(ParentalUser, item) != PermissionGate.ParentalVerdict.Allowed)
                return Err($"item indisponible pour cet usager : {item.Name ?? idStr}");

            Dictionary<string, string> providerIds = null;
            string[] tags = null;
            string[] lockedFields = null;
            if (ParentalUser == null)
            {
                if (item.ProviderIds != null && item.ProviderIds.Count > 0)
                {
                    var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var kv in item.ProviderIds)
                        if (!string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value))
                            dict[kv.Key] = kv.Value;
                    if (dict.Count > 0) providerIds = dict;
                }
                if (item.Tags != null && item.Tags.Length > 0)
                    tags = item.Tags;
                if (item.LockedFields != null && item.LockedFields.Length > 0)
                    lockedFields = item.LockedFields.Select(f => f.ToString()).ToArray();
            }

            var result = new
            {
                id = item.InternalId.ToString(),
                name = item.Name,
                type = TypeLabel(item),
                year = item.ProductionYear,
                rating = item.CommunityRating,
                genres = item.Genres,
                overview = item.Overview,
                official_rating = item.OfficialRating,
                // Chat externe : le chemin disque, les ids provider, les tags
                // et les verrous ne sont pas projetés à un client non-admin
                // (le chat admin en reste pourvu, lui).
                path = ParentalUser != null ? null : item.Path,
                provider_ids = providerIds,
                tags = tags,
                locked_fields = lockedFields,
                date_created = item.DateCreated,
                image_url = ImageUrl(item.InternalId)
            };
            return JsonSerializer.Serialize(result, s_json);
        }

        private string ItemPersons(JsonElement args)
        {
            string idStr = OptString(args, "id");
            if (string.IsNullOrWhiteSpace(idStr))
                return Err("paramètre 'id' requis pour item_persons");

            // Id interne (InternalId) ou Guid hérité — cf. ItemIdResolver.
            var item = ItemIdResolver.Resolve(_library, idStr);
            if (item == null)
                return Err($"item introuvable : {idStr}");

            // Même gate parental qu'item_details (v2.20.7) : un item refusé ne
            // révèle RIEN (ni détail ni distribution), fail-closed.
            if (ParentalUser != null &&
                PermissionGate.IsParentallyAllowed(ParentalUser, item) != PermissionGate.ParentalVerdict.Allowed)
            {
                _logger?.Info("[LLM_AI] [CHAT-EXT] item_persons refusé (parental) — usager {0}, « {1} ».",
                    ParentalUser.Name, item.Name);
                return Err($"item indisponible pour cet usager : {item.Name ?? idStr}");
            }

            var people = _library.GetItemPeople(item) ?? new List<PersonInfo>();
            var proj = people.Select(p => new
            {
                name = p.Name,
                role = p.Role,
                type = p.Type.ToString(),
                image_url = !string.IsNullOrEmpty(p.ImageUrl) ? p.ImageUrl : null
            });
            return JsonSerializer.Serialize(new { results = proj }, s_json);
        }

        private string Person(JsonElement args)
        {
            string name = OptString(args, "name");
            if (string.IsNullOrWhiteSpace(name))
                return Err("paramètre 'name' requis pour person");

            int limit = OptInt(args, "limit", 20);

            // GetPeople renvoie QueryResult<Tuple<BaseItem, ItemCounts>> :
            // Item1 = la personne (BaseItem), Item2 = ses compteurs (films/séries…).
            var q = new InternalItemsQuery { SearchTerm = name, Limit = limit };
            var res = _library.GetPeople(q);
            var tuples = res?.Items ?? Array.Empty<Tuple<BaseItem, ItemCounts>>();

            var proj = tuples.Select(t =>
            {
                var person = t.Item1;
                var counts = t.Item2;
                return new
                {
                    // Item1 est un BaseItem : on émet son InternalId (long) —
                    // la seule forme consommable par la couche REST/UI (son Id
                    // Guid est rejeté par /emby/Items/{id}/...).
                    id = person?.InternalId.ToString(),
                    name = person?.Name,
                    movie_count = counts?.MovieCount,
                    series_count = counts?.SeriesCount,
                    image_url = person != null ? ImageUrl(person.InternalId) : null
                };
            });
            return JsonSerializer.Serialize(new { total = res?.TotalRecordCount ?? tuples.Length, results = proj }, s_json);
        }

        private string Scheduled()
        {
            // Chat externe : les timers sont un inventaire du FOYER (Emby ne
            // les scope pas par usager). Lisibles seulement avec le droit
            // d'enregistrer (CanRecordLive, même critère que record_program) ;
            // sinon note explicite, fail-closed (v2.20.4).
            if (ParentalUser != null && !PermissionGate.CanRecordLive(ParentalUser))
                return JsonSerializer.Serialize(new
                {
                    note = "Programmation DVR indisponible : cet usager n'a pas le droit de gérer les enregistrements TV (EnableLiveTvManagement)."
                }, s_json);

            // Series timers (enregistrements récurrents) + single timers programmés.
            var st = _liveTv.GetSeriesTimers(new SeriesTimerQuery());
            var seriesTimers = st?.Items ?? Array.Empty<SeriesTimerInfoDto>();
            var tt = _liveTv.GetTimers(new TimerQuery { IsScheduled = true });
            var timers = tt?.Items ?? Array.Empty<TimerInfoDto>();

            // Profil restreint : inventaire filtré au contexte parental (v2.20.8),
            // visible = ce que l'usager pourrait programmer (gate de record_program).
            //   - Single timers : ProgramInfo porte la cote (IsEpgAllowed).
            //   - Series timers : le DTO n'a AUCUNE cote → résolus par leurs
            //     diffusions À VENIR ; visible si TOUTES passent la gate,
            //     aucune diffusion vérifiable = masquée (fail-closed).
            string scopeNote = null;
            if (ParentalUser != null && PermissionGate.HasParentalRestrictions(ParentalUser))
            {
                var loc = _host?.TryResolve<MediaBrowser.Model.Globalization.ILocalizationManager>();
                int hiddenSeries = 0, hiddenSingle = 0;

                timers = timers.Where(d =>
                {
                    var pi = d.ProgramInfo;
                    if (PermissionGate.IsEpgAllowed(ParentalUser, loc, pi?.OfficialRating,
                            pi?.Tags ?? Array.Empty<string>(), out _)
                        == PermissionGate.ParentalVerdict.Allowed)
                        return true;
                    hiddenSingle++;
                    return false;
                }).ToArray();

                var fq = new InternalItemsQuery { HasAired = false };
                var progs = (_liveTv.GetPrograms(fq)?.Items) ?? Array.Empty<BaseItemDto>();
                seriesTimers = seriesTimers.Where(s =>
                {
                    var key = Norm(s.Name ?? string.Empty);
                    if (key.Length == 0) { hiddenSeries++; return false; }
                    int seen = 0;
                    foreach (var p in progs)
                    {
                        var pn = !string.IsNullOrEmpty(p.SeriesName) ? p.SeriesName : p.Name;
                        if (string.IsNullOrEmpty(pn)) continue;
                        if (!string.Equals(Norm(pn), key, StringComparison.Ordinal)) continue;
                        seen++;
                        if (PermissionGate.IsEpgAllowed(ParentalUser, loc, p.OfficialRating,
                                p.Tags ?? Array.Empty<string>(), out _)
                            != PermissionGate.ParentalVerdict.Allowed)
                        {
                            hiddenSeries++;
                            return false;
                        }
                    }
                    if (seen == 0) { hiddenSeries++; return false; }   // invérifiable = masquée
                    return true;
                }).ToArray();

                _logger?.Info("[LLM_AI] scheduled : inventaire filtré au profil parental de {0} — {1} timer(s) récurrent(s) et {2} timer(s) ponctuel(s) masqué(s).",
                    ParentalUser.Name, hiddenSeries, hiddenSingle);
                scopeNote = "inventaire filtré au profil de l'usager : les enregistrements hors de son contexte parental ne sont pas listés";
            }

            var seriesProj = seriesTimers.Select(s => new
            {
                name = s.Name,
                channel = s.ChannelName
            });
            var singleProj = timers.Select(d => new
            {
                name = !string.IsNullOrEmpty(d.ProgramInfo?.SeriesName) ? d.ProgramInfo.SeriesName : d.ProgramInfo?.Name,
                channel = d.ProgramInfo?.ChannelName,
                start = Local(d.ProgramInfo?.StartDate),
                status = d.Status.ToString(),
                is_series = d.ProgramInfo?.IsSeries
            });
            return JsonSerializer.Serialize(new
            {
                series_timers = seriesProj,
                single_timers = singleProj,
                note = scopeNote
            }, s_json);
        }

        // ------------------------------------------------------------------
        //  recordings : enregistrements DVR COMPLÉTÉS visibles à l'usager
        //  (complète scheduled, cf. Scheduled)
        // ------------------------------------------------------------------

        private string Recordings(JsonElement args)
        {
            int limit = OptInt(args, "limit", 10);
            bool? watched = null;   // true | false | (absent = tous)
            try
            {
                if (args.ValueKind == JsonValueKind.Object && args.TryGetProperty("watched", out var w)
                    && v_isBool(w, out bool b)) watched = b;
            }
            catch { }

            if (!RecordingDiskManager.TryResolveRecordingPaths(_host, _logger, out var dvrRoots)
                || dvrRoots == null || dvrRoots.Count == 0)
            {
                return JsonSerializer.Serialize(new
                {
                    total = 0,
                    note = "Aucun dossier d'enregistrements configuré (DVR inactif ou chemin inconnu)."
                }, s_json);
            }

            // Complétés : les enregistrements finis deviennent des items de
            // bibliothèque (Movie/Episode) SOUS le chemin d'enregistrements.
            // L'accès de l'usager filtre le reste (InternalItemsQuery.User —
            // l'usager externe ne voit que ses bibliothèques autorisées).
            var q = new InternalItemsQuery
            {
                IncludeItemTypes = new[] { "Movie", "Episode" },
                Recursive = true,
                Limit = null,
                EnableTotalRecordCount = false
            };
            if (ParentalUser != null) q.User = ParentalUser;
            if (watched.HasValue) q.IsPlayed = watched.Value;

            // Multi-racines : films ET séries peuvent avoir des racines
            // distinctes (v2.18.0). Appartenance via la primitive partagée.
            var items = (_library.GetItemList(q) ?? Array.Empty<BaseItem>())
                .Where(i => !string.IsNullOrEmpty(i.Path) && dvrRoots.Any(r => TonightService.IsUnderPath(i.Path, r)))
                .ToArray();

            // Profil restreint (v2.20.8) : query.User couvre l'ACCÈS bibliothèque,
            // pas la cote parentale (non garantie par GetItemList) : imposée ici.
            if (ParentalUser != null && PermissionGate.HasParentalRestrictions(ParentalUser))
                items = PermissionGate.FilterParental(ParentalUser, items, _logger).ToArray();

            items = items
                .OrderByDescending(i => i.DateCreated)
                .Take(Math.Max(1, limit))
                .ToArray();

            var proj = items.Select(i => new
            {
                id = i.InternalId.ToString(),
                name = i.Name,
                type = TypeLabel(i),
                series = i is MediaBrowser.Controller.Entities.TV.Episode e ? e.SeriesName : null,
                date_added = i.DateCreated.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture),
                image_url = ImageUrl(i.InternalId)
            });

            _logger?.Info("[LLM_AI] get_emby_info recordings — usager={0}, total={1} (chemin DVR filtré).",
                ParentalUser?.Name ?? "admin", items.Length);
            return JsonSerializer.Serialize(new { total = items.Length, results = proj }, s_json);
        }

        private static bool v_isBool(JsonElement v, out bool b)
        {
            b = false;
            try
            {
                if (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False)
                { b = v.GetBoolean(); return true; }
                if (v.ValueKind == JsonValueKind.String
                    && bool.TryParse(v.GetString(), out b)) return true;
            }
            catch { }
            return false;
        }

        // ------------------------------------------------------------------
        //  find : façade bibliothèque + EPG (une seule requête LLM)
        // ------------------------------------------------------------------

        /// <summary>
        /// Résultat intermédiaire d'une jambe <see cref="Find"/> : un item de
        /// la bibliothèque (<see cref="Lib"/>) OU un programme EPG
        /// (<see cref="Epg"/>) — jamais les deux. La projection JSON unifiée
        /// est faite en aval.
        /// </summary>
        private sealed class FindResult
        {
            public BaseItem Lib;           // null côté EPG
            public BaseItemDto Epg;        // null côté biblio
            public string[] Genres;        // genres enrichis (EPG : BuildGenreMap)
            public bool Owned;             // côté EPG : titre présent en biblio
            public bool IsScheduled;       // côté EPG : titre couvert par un timer DVR (v2.20.6)
        }

        /// <summary>
        /// Recherche unifiée : le LLM décrit ce qu'il cherche UNE seule fois
        /// (terme, types, personne, genres, classification, vus/favoris…) et
        /// l'outil fait les appels Emby appropriés. Les vocabulaires qui
        /// diffèrent entre les deux sources sont harmonisés ici :
        /// <list type="bullet">
        /// <item>genres — l'EPG émet l'anglais brut (« Kids »), la biblio le
        ///   français curaté (« Enfant ») : matching par
        ///   <see cref="GenreCleanerMap.GenreKeys"/> (clés brute + mappée) et
        ///   sortie toujours curatisée par <see cref="GenreCleanerMap.MapGenres"/>.</item>
        /// <item>classification — « PG-13 » (EPG) / « CA-14A » (biblio réécrite
        ///   par Classification Mapper) : normalisation via
        ///   <see cref="ClassificationMap.Normalize"/> des deux côtés.</item>
        /// </list>
        /// <c>source</c> : library | epg | both (défaut both, sauf tri explicite
        /// recent/date_played — cf. <see cref="ResolveFindSource"/>). En « both »,
        /// dédup par titre normalisé — l'item bibliothèque gagne ; en « epg »
        /// seul, les programmes dont le titre est possédé restent avec
        /// <c>owned=true</c> (informatif, non exclusif : on cherche, on ne
        /// recommande pas une liste d'enregistrements ici).
        /// </summary>
        private string Find(JsonElement args)
        {
            int limit = Math.Max(1, OptInt(args, "limit", 20));
            int offset = OptInt(args, "offset", 0);
            string sortExplicit = OptString(args, "sort_by")?.Trim().ToLowerInvariant();
            if (sortExplicit == "") sortExplicit = null;
            string sortBy = sortExplicit ?? "recent";
            string source = ResolveFindSource(OptString(args, "source"), sortExplicit);
            if (source != "library" && source != "epg" && source != "both")
                return Err($"source inconnue : {source} (library | epg | both)");
            var genreSet = NormGenreSet(OptStringArray(args, "genres") ?? Array.Empty<string>());
            string classification = OptString(args, "classification");
            string searchTerm = OptString(args, "query");
            string personName = OptString(args, "person");
            double? minRating = OptDouble(args, "min_rating");
            bool? watched = OptBoolTri(args, "watched");
            bool? favs = OptBoolTri(args, "favorites");
            bool byDatePlayed = sortBy == "date_played";
            bool userDependent = watched.HasValue || favs.HasValue || byDatePlayed;

            if (byDatePlayed && source == "epg")
                return Err("sort_by=date_played ne s'applique qu'à la bibliothèque (source=library|both)");

            User user = null;
            if (userDependent)
            {
                string requestedUser = OptString(args, "user");
                if (ParentalUser != null)
                {
                    // Chat externe : vus/favoris/visionnages = ceux de l'usager connecté
                    // (même règle que genre_stats) — sans cela, « user » absent donnait
                    // le PREMIER usager du serveur et un nom permettait de lire un autre
                    // profil.
                    string refusal = ForeignUserRefusal(requestedUser, ParentalUser.Name);
                    if (refusal != null) return Err(refusal);
                    user = ParentalUser;
                }
                else
                    user = ResolveUser(requestedUser);
                if (user == null) return Err("usager introuvable (paramètre 'user' invalide)");
                _logger?.Info("[LLM_AI] find : contexte usager={0} (watched={1} favorites={2} date_played={3})",
                    user.Name, watched, favs, byDatePlayed);
            }

            // « type » (singulier, forme de library) est repris par le modèle : sans
            // alias le filtre était ignoré et find renvoyait des séries pour « episode ».
            // Dates de visionnage : résolues par l'hôte (pas d'argument de
            // constructeur, cf. ClientCommandTool) et seulement avec un contexte usager.
            var userData = user != null ? ResolveUserData() : null;
            // Une date par item, calculée une fois (tri puis projection) ; les séries
            // sont résolues par leurs épisodes, bornées par un garde-fou (une
            // requête d'épisodes par série, sur un tri sans terme de recherche).
            var lastPlayedCache = new Dictionary<long, DateTimeOffset?>();
            int seriesLookups = 0;
            bool PlayedOf(BaseItem it)
            {
                try { return userData?.GetUserData(user, it)?.Played ?? false; }
                catch { return false; }
            }
            DateTimeOffset? LastPlayedOf(BaseItem it)
            {
                if (it == null) return null;
                if (lastPlayedCache.TryGetValue(it.InternalId, out var hit)) return hit;
                bool isSeries = it is MediaBrowser.Controller.Entities.TV.Series;
                bool lookup = !isSeries || ++seriesLookups <= MaxSeriesLastPlayedLookups;
                var v = LastPlayedLocal(userData, user, it, lookup);
                lastPlayedCache[it.InternalId] = v;
                return v;
            }

            var types = OptStringArray(args, "types");
            if ((types == null || types.Length == 0) && !string.IsNullOrWhiteSpace(OptString(args, "type")))
                types = new[] { OptString(args, "type").Trim() };

            // --- Jambe bibliothèque ------------------------------------------
            var libMatches = new List<FindResult>();
            if (source != "epg")
            {
                var q = new InternalItemsQuery
                {
                    Recursive = true,
                    EnableTotalRecordCount = false,
                    User = user
                };
                if (types != null && types.Length > 0)
                    q.IncludeItemTypes = types.Select(MapType).Distinct().ToArray();
                else
                    q.IncludeItemTypes = new[] { "Movie", "Series" };
                if (!string.IsNullOrEmpty(searchTerm)) q.SearchTerm = searchTerm;
                if (minRating.HasValue) q.MinCommunityRating = minRating.Value;
                if (watched.HasValue) q.IsPlayed = watched.Value;
                if (favs.HasValue) q.IsFavorite = favs.Value;

                if (!string.IsNullOrWhiteSpace(personName))
                {
                    // PersonIds attend des InternalId (long) — émis à toutes
                    // les frontières LLM/UI (cf. ItemIdResolver), même forme
                    // que l'API REST (vérifié en conditions réelles).
                    var personIds = ResolvePersonIds(personName);
                    if (personIds == null)
                        return Err($"personne introuvable : {personName}");
                    q.PersonIds = personIds;
                }

                if (byDatePlayed)
                {
                    // Pool complet puis tri C# sur la date lue dans UserData : avec un
                    // terme de recherche, l'ordre SQL « DatePlayed » ressortait croissant
                    // (S01E01 en tête, observé en prod) — un Limit posé sur cet ordre
                    // aurait aussi écarté les visionnages les plus récents.
                    q.Limit = null;
                    foreach (var it in _library.GetItemList(q) ?? Array.Empty<BaseItem>())
                    {
                        if (!MatchesGenres(it.Genres, genreSet, LibSeriesCtx(it))) continue;
                        if (!MatchesClassification(it.OfficialRating, classification)) continue;
                        if (ParentalUser != null &&
                            PermissionGate.IsParentallyAllowed(ParentalUser, it) != PermissionGate.ParentalVerdict.Allowed)
                            continue;   // chat externe : policy parentale de l'usager résolu
                        libMatches.Add(ToFindResult(it, user));
                    }
                    if (userData != null)
                    {
                        libMatches = OrderByLastPlayedDesc(libMatches, r => LastPlayedOf(r.Lib));
                        // Un tri « derniers visionnements » ne garde que ce qui a été vu : sans ce
                        // filtre, un usager qui a peu regardé recevait toute la bibliothèque
                        // (items jamais lus, sans date) étiquetée « triée par visionnage ».
                        libMatches = libMatches.Where(r => LastPlayedOf(r.Lib) != null || PlayedOf(r.Lib)).ToList();
                    }
                    else
                        _logger?.Warn("[LLM_AI] find : IUserDataManager indisponible — tri date_played non garanti.");
                }
                else
                {
                    q.Limit = null;   // pool complet, tri C#, pagination ensuite
                    foreach (var it in _library.GetItemList(q) ?? Array.Empty<BaseItem>())
                    {
                        if (!MatchesGenres(it.Genres, genreSet, LibSeriesCtx(it))) continue;
                        if (!MatchesClassification(it.OfficialRating, classification)) continue;
                        if (ParentalUser != null &&
                            PermissionGate.IsParentallyAllowed(ParentalUser, it) != PermissionGate.ParentalVerdict.Allowed)
                            continue;   // chat externe : policy parentale de l'usager résolu
                        libMatches.Add(ToFindResult(it, user));
                    }
                }
            }

            // --- Jambe EPG ----------------------------------------------------
            var epgMatches = new List<FindResult>();
            // Gate droit TV en direct (run per-usager) : jambe EPG sautée, note
            // ajoutée au résultat — même sémantique que les actions epg_*.
            string findEpgBlocked = source != "library" ? EpgBlockedReason() : null;
            if (findEpgBlocked != null)
                _logger?.Info("[LLM_AI] get_emby_info : find (jambe EPG) bloquée — {0} (usager={1})",
                    findEpgBlocked, RunUser.Name);
            if (source != "library" && findEpgBlocked == null)
            {
                const int POOL = 300;
                var q = new InternalItemsQuery { HasAired = false, Limit = POOL };
                var epTypes = (types != null && types.Length > 0)
                    ? new HashSet<string>(types.Select(MapType).Distinct())
                    : new HashSet<string>();
                if (epTypes.Count > 0 && epTypes.All(t => t == "Movie"))
                    q.IsMovie = true;
                else if (epTypes.Count > 0 && epTypes.All(t => t == "Series" || t == "Episode"))
                    q.IsSeries = true;

                var programs = (_liveTv.GetPrograms(q)?.Items) ?? Array.Empty<BaseItemDto>();
                // GetPrograms renvoie des DTO sans Genres peuplé : enrichissement
                // par BuildGenreMap (BaseItem), comme les actions epg_*.
                var genreMap = BuildGenreMap(q);

                // owned : titres normés des matches biblio (post-filtre) —
                // informatif en source=epg, dédup en source=both.
                var ownedSet = new HashSet<string>(
                    libMatches.Select(r => Norm(r.Lib.Name ?? ""))
                              .Where(n => n.Length > 0));

                var st = string.IsNullOrWhiteSpace(searchTerm)
                    ? null : searchTerm.Trim().ToLowerInvariant();

                // Dédup par titre : la diffusion au contenu le plus récent
                // gagne (même sémantique que epg_tonight, FresherAirContent).
                var best = new Dictionary<string, BaseItemDto>();
                foreach (var p in programs)
                {
                    var title = !string.IsNullOrEmpty(p.SeriesName) ? p.SeriesName : p.Name;
                    if (string.IsNullOrEmpty(title)) continue;
                    var k = Norm(title);
                    if (string.IsNullOrEmpty(k)) continue;
                    if (!best.TryGetValue(k, out var cur) || FresherAirContent(p, cur))
                        best[k] = p;
                }

                // is_scheduled (même sémantique qu'epg_tonight, TimerNamesOnly) ;
                // set paresseux : requêtes timers seulement si candidats.
                var scheduledSet = best.Count > 0 ? TimerNamesOnly() : null;

                foreach (var kv in best)
                {
                    var p = kv.Value;
                    var title = !string.IsNullOrEmpty(p.SeriesName) ? p.SeriesName : p.Name;
                    var genres = GenreFor(p, genreMap);
                    if (!EpgAllowed(p)) continue;   // chat externe : policy parentale EPG
                    if (!MatchesGenres(genres, genreSet, SeriesCtx(p))) continue;
                    if (!MatchesClassification(p.OfficialRating, classification)) continue;
                    if (st != null
                        && !((title ?? "").ToLowerInvariant().Contains(st))
                        && !((p.Overview ?? "").ToLowerInvariant().Contains(st))) continue;
                    var owned = ownedSet.Contains(kv.Key);
                    // both : l'item bibliothèque gagne (dédup par titre).
                    if (source == "both" && owned) continue;
                    epgMatches.Add(new FindResult
                    {
                        Epg = p,
                        Genres = genres,
                        Owned = owned,
                        // kv.Key est déjà le titre normalisé (même clé que le set).
                        IsScheduled = scheduledSet != null && scheduledSet.Contains(kv.Key)
                    });
                }
            }

            // --- Fusion, tri, pagination --------------------------------------
            List<FindResult> merged;
            if (source == "epg")
                merged = epgMatches.OrderBy(x => x.Epg.StartDate ?? DateTimeOffset.MaxValue).ToList();
            else if (byDatePlayed)
                merged = libMatches;   // déjà trié par last_played décroissant
            else if (sortExplicit == null && source == "both")
                // Sans tri demandé, le tri « recent » placerait en tête les diffusions
                // les plus lointaines du guide : bibliothèque d'abord, puis le guide
                // dans l'ordre chronologique.
                merged = SortFind(libMatches, "recent")
                    .Concat(epgMatches.OrderBy(x => x.Epg.StartDate ?? DateTimeOffset.MaxValue)).ToList();
            else
                merged = SortFind(libMatches.Concat(epgMatches).ToList(), sortBy);

            var page = merged.Skip(offset).Take(limit).ToList();

            var results = new List<object>();
            foreach (var r in page)
            {
                if (r.Lib != null)
                {
                    var i = r.Lib;
                    results.Add(new
                    {
                        id = i.InternalId.ToString(),
                        name = i.Name,
                        sources = new[] { "library" },
                        type = TypeLabel(i),
                        year = i.ProductionYear,
                        rating = i.CommunityRating,
                        // Vocabulaire curaté unique (biblio déjà curatisée :
                        // MapGenres est une identité dessus).
                        genres = GenreCleanerMap.MapGenres(i.Genres, LibSeriesCtx(i)),
                        // Classification canonique Classification Mapper.
                        classification = ClassificationMap.Normalize(i.OfficialRating),
                        overview = Truncate(i.Overview, 150),
                        // Départage des homonymes (path = DVR vs bibliothèque
                        // permanente ; provider_ids = fichée ou vierge) — chat
                        // ADMIN seulement, comme item_details (v2.23.2).
                        path = ParentalUser != null ? null : i.Path,
                        provider_ids = ParentalUser != null ? null : FindProviderIds(i),
                        image_url = ImageUrl(i.InternalId),
                        date_created = i.DateCreated,
                        // Dernier visionnage de l'usager du contexte : seule preuve
                        // qu'un tri date_played est bien un tri par visionnage.
                        last_played = LastPlayedOf(i)
                    });
                }
                else
                {
                    var p = r.Epg;
                    var title = !string.IsNullOrEmpty(p.SeriesName) ? p.SeriesName : p.Name;
                    results.Add(new
                    {
                        id = p.Id,
                        name = title,
                        sources = new[] { "epg" },
                        type = "program",
                        year = p.ProductionYear,
                        rating = p.CommunityRating,
                        genres = GenreCleanerMap.MapGenres(r.Genres, SeriesCtx(p)),
                        classification = ClassificationMap.Normalize(p.OfficialRating),
                        overview = Truncate(p.Overview, 200),
                        channel = p.ChannelName,
                        channel_number = p.ChannelNumber,
                        start = Local(p.StartDate),
                        end = Local(p.EndDate),
                        season = p.ParentIndexNumber,
                        episode = p.IndexNumber,
                        owned = r.Owned,
                        is_scheduled = r.IsScheduled
                    });
                }
            }

            _logger?.Info("[LLM_AI] find : source={0} lib={1} epg={2} → {3} résultat(s) (tri={4}, offset={5}).",
                source, libMatches.Count, epgMatches.Count, page.Count, sortBy, offset);
            // « searched » : une absence n'est interprétable que si on sait où on a
            // cherché (jambe EPG sautée ou bloquée = pas de réponse sur le guide).
            var searched = new List<string>();
            if (source != "epg") searched.Add("library");
            if (source != "library" && findEpgBlocked == null) searched.Add("epg");
            // Notes : EPG bloquée (droit TV en direct) + arguments non reconnus.
            return JsonSerializer.Serialize(new
            {
                total = merged.Count,
                searched,
                results,
                note = JoinNotes(findEpgBlocked, IgnoredArgsNote(args, s_findArgs),
                    byDatePlayed
                        ? (merged.Count == 0
                            ? "Aucun visionnement enregistré pour cet usager."
                            : "Éléments vus par l'usager, du visionnement le plus récent au plus ancien ; last_played = date du dernier visionnage (série : son dernier épisode vu), absent = vu sans date enregistrée, placé en dernier.")
                        : null)
            }, s_json);
        }

        /// <summary>
        /// Source effective de <c>find</c>. Sans <c>source</c>, « both » — comme le
        /// schéma le promet — sauf si l'appelant demande EXPLICITEMENT un tri
        /// « recent » ou « date_played » (concepts bibliothèque). Le tri par défaut
        /// n'est pas une demande : l'ancien code le traitait comme telle et
        /// n'interrogeait alors jamais le guide.
        /// </summary>
        internal static string ResolveFindSource(string source, string sortExplicit)
        {
            string s = source?.Trim().ToLowerInvariant();
            if (!string.IsNullOrEmpty(s)) return s;
            return sortExplicit == "recent" || sortExplicit == "date_played" ? "library" : "both";
        }

        private static readonly string[] s_findArgs =
        {
            "action", "query", "person", "genres", "classification", "source", "user", "watched",
            "favorites", "sort_by", "min_rating", "types", "type", "limit", "offset"
        };

        private static readonly string[] s_libraryArgs =
        {
            "action", "type", "query", "search", "genre", "sort_by", "min_rating", "limit", "offset"
        };

        /// <summary>
        /// Note listant les arguments que l'action ne lit pas, ou null. Un filtre
        /// ignoré en silence donne au modèle une liste complète qu'il croit filtrée.
        /// </summary>
        internal static string IgnoredArgsNote(JsonElement args, string[] allowed)
        {
            if (args.ValueKind != JsonValueKind.Object) return null;
            var ignored = args.EnumerateObject().Select(p => p.Name)
                .Where(n => !allowed.Contains(n, StringComparer.OrdinalIgnoreCase)).ToList();
            return ignored.Count == 0
                ? null
                : "argument(s) ignoré(s) par cette action : " + string.Join(", ", ignored) + ".";
        }

        private MediaBrowser.Controller.Library.IUserDataManager ResolveUserData()
        {
            try { return _host?.TryResolve<MediaBrowser.Controller.Library.IUserDataManager>(); }
            catch { return null; }
        }

        private const int MaxSeriesLastPlayedLookups = 2000;

        /// <summary>
        /// Date locale du dernier visionnage, ou null (jamais vu, gestionnaire
        /// indisponible, plafond de séries atteint). Une série ne porte pas de date
        /// elle-même : on prend celle de son dernier épisode vu (<paramref name="lookupEpisodes"/>).
        /// Ne lève jamais.
        /// </summary>
        private DateTimeOffset? LastPlayedLocal(MediaBrowser.Controller.Library.IUserDataManager userData,
            User user, BaseItem item, bool lookupEpisodes)
        {
            if (userData == null || user == null) return null;
            try
            {
                var lp = userData.GetUserData(user, item)?.LastPlayedDate;
                if (lp == null && lookupEpisodes && item is MediaBrowser.Controller.Entities.TV.Series)
                {
                    var episodes = _library.GetItemList(new InternalItemsQuery
                    {
                        User = user,
                        AncestorIds = new[] { item.InternalId },
                        IncludeItemTypes = new[] { "Episode" },
                        IsPlayed = true,
                        Recursive = true,
                        EnableTotalRecordCount = false
                        // NB : aucun autre filtre tableau assigné (piège InternalItemsQuery).
                    }) ?? Array.Empty<BaseItem>();
                    foreach (var ep in episodes)
                    {
                        var d = userData.GetUserData(user, ep)?.LastPlayedDate;
                        if (d.HasValue && (lp == null || d > lp)) lp = d;
                    }
                }
                return Local(lp);
            }
            catch { return null; }
        }

        /// <summary>Tri décroissant stable par date ; sans date en dernier.</summary>
        internal static List<T> OrderByLastPlayedDesc<T>(IEnumerable<T> items, Func<T, DateTimeOffset?> key)
            => items.OrderByDescending(x => key(x) ?? DateTimeOffset.MinValue).ToList();

        /// <summary>
        /// Message de refus si le profil demandé n'est pas l'usager connecté du chat
        /// externe, sinon null. Sans nom (ou son propre nom) : accepté. Le message dit
        /// quoi faire (omettre « user ») pour éviter au modèle de réessayer à l'aveugle.
        /// </summary>
        internal static string ForeignUserRefusal(string requested, string loggedName)
            => string.IsNullOrWhiteSpace(requested)
               || string.Equals(requested.Trim(), loggedName, StringComparison.OrdinalIgnoreCase)
                ? null
                : "vus/favoris d'un autre usager indisponibles depuis ce canal : omets « user », " +
                  "seul l'usager connecté est consulté";

        private static string JoinNotes(params string[] notes)
        {
            var n = string.Join(" ", notes.Where(x => !string.IsNullOrEmpty(x)));
            return n.Length == 0 ? null : n;
        }

        /// <summary>Tri C# des résultats find (hors date_played, trié côté SQL).</summary>
        private static List<FindResult> SortFind(List<FindResult> list, string sortBy)
        {
            switch (sortBy)
            {
                case "year":
                    return list.OrderByDescending(x => KeyInt(x, it => it.ProductionYear)).ToList();
                case "rating":
                    return list.OrderByDescending(x => KeyDouble(x, it => it.CommunityRating)).ToList();
                case "name":
                    return list.OrderBy(x => x.Lib != null ? x.Lib.Name : (x.Epg != null ? x.Epg.Name : ""),
                                       StringComparer.OrdinalIgnoreCase).ToList();
                default:   // recent : DateCreated biblio, repli StartDate EPG
                    return list.OrderByDescending(x => KeyDate(x)).ToList();
            }
        }

        private static int? KeyInt(FindResult x, Func<BaseItem, int?> f)
            => x.Lib != null ? f(x.Lib) : x.Epg?.ProductionYear;

        private static double? KeyDouble(FindResult x, Func<BaseItem, double?> f)
            => x.Lib != null ? f(x.Lib) : x.Epg?.CommunityRating;

        private static DateTime KeyDate(FindResult x)
        {
            // BaseItem.DateCreated est un DateTimeOffset sur cette build.
            if (x.Lib != null) return x.Lib.DateCreated.UtcDateTime;
            var sd = x.Epg?.StartDate;
            return sd.HasValue ? sd.Value.UtcDateTime : DateTime.MinValue;
        }

        private FindResult ToFindResult(BaseItem item, User user)
        {
            // Le tri date_played passe côté SQL (OrderBy sur la query) ; la date de
            // visionnage est lue à l'émission du résultat (LastPlayedLocal).
            return new FindResult { Lib = item };
        }

        /// <summary>
        /// Résout un nom de personne (acteur/réalisateur…) vers l'InternalId
        /// (long) de l'item Person correspondant — <c>InternalItemsQuery.PersonIds</c>
        /// est un <c>long[]</c> sur cette build (vérifié par compilation).
        /// Match par titre normalisé (<see cref="Norm"/>, accents pliés) en
        /// priorité, sinon premier résultat SearchTerm. Retourne null si
        /// aucune personne trouvée.
        /// </summary>
        private long[] ResolvePersonIds(string name)
        {
            var q = new InternalItemsQuery
            {
                IncludeItemTypes = new[] { "Person" },
                SearchTerm = name,
                Limit = 10,
                EnableTotalRecordCount = false
            };
            var items = _library.GetItemList(q) ?? Array.Empty<BaseItem>();
            if (items.Length == 0) return null;
            var norm = Norm(name);
            var best = items.FirstOrDefault(p => string.Equals(Norm(p.Name ?? ""), norm, StringComparison.Ordinal))
                       ?? items[0];
            return new[] { best.InternalId };
        }

        /// <summary>
        /// Résout un nom d'usager (paramètre) vers un <see cref="User"/> ;
        /// absent → premier usager de la liste. Retourne null si introuvable.
        /// </summary>
        private User ResolveUser(string name)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(name))
                {
                    var byName = _users.GetUserByName(name);
                    if (byName != null) return byName;
                    // Repli insensible à la casse (GetUserByName peut être strict).
                    return (_users.GetUserList(new UserQuery()) ?? new User[0])
                        .FirstOrDefault(u => string.Equals(u.Name, name, StringComparison.OrdinalIgnoreCase));
                }
                return (_users.GetUserList(new UserQuery()) ?? new User[0]).FirstOrDefault();
            }
            catch { return null; }
        }

        // ------------------------------------------------------------------
        //  genre_stats : censuses de genres du vu / favoris (profil de goûts)
        // ------------------------------------------------------------------

        /// <summary>
        /// Profil de goûts d'un usager : occurrences de genres (vocabulaire
        /// curaté) dans ce qui a été VU, dans les FAVORIS vus et les FAVORIS
        /// non vus. Les flags vus/favoris sont per-user et se requêtent
        /// directement (<c>InternalItemsQuery.User</c> + <c>IsPlayed</c>/
        /// <c>IsFavorite</c>) — pas besoin de <c>IUserDataManager</c>.
        /// <paramref name="user"/> absent → tous les usagers agrégés
        /// (dédup par item : un même item vu par deux usagers compte une fois).
        /// Sortie : top 15 de genres par bucket + totaux d'items.
        /// </summary>
        private string GenreStats(JsonElement args)
        {
            string userName = OptString(args, "user");
            List<User> users;
            // Chat externe : le foyer ne se dévoile pas (v2.20.7). Sans param,
            // on itérerait TOUS les usagers ; un profil externe ne voit que SES
            // stats, un autre nom = refus sans indice sur qui existe.
            if (ParentalUser != null)
            {
                if (!string.IsNullOrWhiteSpace(userName) &&
                    !string.Equals(userName.Trim(), ParentalUser.Name, StringComparison.OrdinalIgnoreCase))
                    return Err("statistiques d'un autre usager indisponibles depuis ce canal");
                users = new List<User> { ParentalUser };
            }
            else if (string.IsNullOrWhiteSpace(userName))
            {
                users = (_users.GetUserList(new UserQuery()) ?? new User[0])
                    .Where(u => u != null).ToList();
                if (users.Count == 0) return Err("aucun usager sur ce serveur");
            }
            else
            {
                var u = ResolveUser(userName);
                if (u == null) return Err($"usager introuvable : {userName}");
                users = new List<User> { u };
            }

            var seenWatched = new HashSet<string>();
            var seenFavW = new HashSet<string>();
            var seenFavU = new HashSet<string>();
            var watchedItems = new List<BaseItem>();
            var favWatchedItems = new List<BaseItem>();
            var favUnwatchedItems = new List<BaseItem>();

            foreach (var u in users)
            {
                CollectIds(new InternalItemsQuery
                {
                    User = u,
                    IsPlayed = true,
                    IncludeItemTypes = new[] { "Movie", "Episode" },
                    Recursive = true,
                    Limit = null,
                    EnableTotalRecordCount = false
                }, seenWatched, watchedItems);
                CollectIds(new InternalItemsQuery
                {
                    User = u,
                    IsPlayed = true,
                    IsFavorite = true,
                    IncludeItemTypes = new[] { "Movie", "Episode" },
                    Recursive = true,
                    Limit = null,
                    EnableTotalRecordCount = false
                }, seenFavW, favWatchedItems);
                CollectIds(new InternalItemsQuery
                {
                    User = u,
                    IsPlayed = false,
                    IsFavorite = true,
                    IncludeItemTypes = new[] { "Movie", "Episode" },
                    Recursive = true,
                    Limit = null,
                    EnableTotalRecordCount = false
                }, seenFavU, favUnwatchedItems);
            }

            var watchedCounts = CensusGenres(watchedItems);
            var favWatchedCounts = CensusGenres(favWatchedItems);
            var favUnwatchedCounts = CensusGenres(favUnwatchedItems);
            var favAll = favWatchedCounts.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);
            foreach (var kv in favUnwatchedCounts)
                favAll[kv.Key] = favAll.TryGetValue(kv.Key, out var n) ? n + kv.Value : kv.Value;

            _logger?.Info("[LLM_AI] genre_stats usagers={0} vus={1} fav={2} (fav vus={3} fav non vus={4}).",
                string.Join(",", users.Select(u => u.Name)),
                watchedItems.Count, favWatchedItems.Count + favUnwatchedItems.Count,
                favWatchedItems.Count, favUnwatchedItems.Count);

            var result = new
            {
                users = users.Select(u => u.Name),
                totals = new
                {
                    watched = watchedItems.Count,
                    favorites = favWatchedItems.Count + favUnwatchedItems.Count,
                    favorites_watched = favWatchedItems.Count,
                    favorites_unwatched = favUnwatchedItems.Count
                },
                watched = Top(watchedCounts),
                favorites = new
                {
                    all = Top(favAll),
                    watched = Top(favWatchedCounts),
                    unwatched = Top(favUnwatchedCounts)
                }
            };
            return JsonSerializer.Serialize(result, s_json);
        }

        /// <summary>
        /// Ajoute les items d'une requête à une liste en dédupliquant par
        /// InternalId (agrégation multi-usagers : un item vu par deux usagers
        /// ne compte qu'une fois).
        /// </summary>
        private void CollectIds(InternalItemsQuery q, HashSet<string> seen, List<BaseItem> into)
        {
            foreach (var it in _library.GetItemList(q) ?? Array.Empty<BaseItem>())
                if (seen.Add(it.InternalId.ToString()))
                    into.Add(it);
        }

        /// <summary>
        /// Compte les occurrences de genres (vocabulaire curaté
        /// <see cref="GenreCleanerMap.MapGenres"/>) d'une liste d'items.
        /// </summary>
        private static Dictionary<string, int> CensusGenres(List<BaseItem> items)
        {
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var it in items)
            {
                var ctx = LibSeriesCtx(it);
                foreach (var g in GenreCleanerMap.MapGenres(it.Genres, ctx))
                    counts[g] = counts.TryGetValue(g, out var n) ? n + 1 : 1;
            }
            return counts;
        }

        /// <summary>Top <paramref name="n"/> de genres triés par occurrences décroissantes.</summary>
        private static object[] Top(Dictionary<string, int> counts, int n = 15)
            => counts.OrderByDescending(kv => kv.Value)
                     .ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
                     .Take(n)
                     .Select(kv => (object)new { genre = kv.Key, count = kv.Value })
                     .ToArray();

        // ------------------------------------------------------------------
        //  EPG : programmes à venir absents de la bibliothèque (diff fait ici)
        //  Logique implémentée en C# in-process (pas de REST/jq).
        // ------------------------------------------------------------------

        /// <summary>
        /// Séries de l'EPG à venir. Trois modes :
        ///
        /// <list type="bullet">
        /// <item><c>premieres_only=true</c> :
        ///   S01E01 uniquement, exclut kids/news/documentary, exclut les séries
        ///   de la bibliothèque + series timers + single timers. Sert à détecter
        ///   les <b>nouvelles séries d'intérêt</b> pour la recommandation IA.</item>
        /// <item><c>new_seasons=true</c> :
        ///   garde les séries absentes <i>et</i> les nouvelles saisons de séries
        ///   déjà possédées (détectées via les Season de la biblio, marquées
        ///   <c>is_new_season=true</c>). N'exclut que les timers (pas la biblio).
        ///   Sert à la liste « séries absentes / nouvelles saisons ».</item>
        /// <item>défaut — séries à venir absentes de la biblio, exclusion simple
        ///   (séries biblio + series timers + single timers).</item>
        /// </list>
        /// </summary>
        private string EpgSeries(JsonElement args)
        {
            bool premieresOnly = OptBool(args, "premieres_only", false);
            bool newSeasons = OptBool(args, "new_seasons", false);

            // query = recherche ciblée par titre (v2.20.2). Elle BYPASSE les
            // filtres de curation (biblio/timers/drop list, whitelists, flags,
            // genres exclus, premieres_only/new_seasons) : la question est
            // factuelle (« ce titre passe-t-il bientôt ? »). Conservés : policy
            // parentale (EpgAllowed) + dédup par titre.
            string query = OptString(args, "query");
            bool targeted = !string.IsNullOrWhiteSpace(query);

            // Défaut des genres exclus : seulement en mode premieres_only
            // (exclut news + documentary). Sinon aucun.
            // Défauts bilingues : l'EPG émet souvent l'anglais, mais
            // un EPG français émet « Documentaire »/« Nouvelles » — et avec le
            // mapping GenreCleaner les genres deviennent français. On exclut
            // les deux formes (le matching essaie brute ET mappée).
            string[] defGenres = premieresOnly
                ? new[] { "documentary", "news", "documentaire", "nouvelles" }
                : Array.Empty<string>();
            var excludeGenres = NormGenreSet(OptStringArray(args, "exclude_genres") ?? defGenres);

            // Plafond dur côté serveur : le LLM peut demander moins (limit),
            // jamais plus que MaxSeriesBatch. Le pool Emby est plus large (POOL)
            // pour donner matière au pré-tri par pertinence avant le cap.
            var cfg = Plugin.Instance?.Configuration;
            int maxBatch = Math.Max(1, cfg?.MaxSeriesBatch ?? 40);
            int limit = Math.Min(OptInt(args, "limit", maxBatch), maxBatch);
            const int POOL = 300;

            // Flags orthogonaux (kids/news/sports) pour les séries — opt-in.
            var flags = LoadFlags(series: true);

            var q = new InternalItemsQuery
            {
                IsSeries = true,
                HasAired = false,          // à venir (équivalent EndDate > now)
                Limit = POOL
            };
            if (premieresOnly && !targeted)
            {
                // premieres_only : S01E01 uniquement. IsKids/IsNews exclus
                // SAUF si le flag correspondant est activé (sinon aucun kids/news
                // n'atteindrait jamais le post-filtre PassesFlags).
                q.IsKids = flags.Contains("kids") ? null : (bool?)false;
                q.IsNews = flags.Contains("news") ? null : (bool?)false;
                q.ParentIndexNumber = 1;
                q.IndexNumber = 1;
            }
            // new_seasons : pas de filtre Kids/News.

            var programs = (_liveTv.GetPrograms(q)?.Items) ?? Array.Empty<BaseItemDto>();

            // GetPrograms renvoie des DTO SANS Genres peuplé (l'API REST exige
            // Fields=Genres). On enrichit depuis les BaseItem (LiveTvProgram) en
            // une requête library : BuildGenreMap retourne Id -> Genres.
            var genreMap = BuildGenreMap(q);

            // Ensembles d'exclusion selon le mode (SAUF mode ciblé).
            HashSet<string> excluded = null;
            Dictionary<string, HashSet<int>> ownedSeasons = null;
            if (!targeted)
            {
                if (newSeasons)
                {
                    // new_seasons : on n'exclut QUE les timers (la biblio
                    // sert à détecter les nouvelles saisons, pas à exclure).
                    excluded = TimerNamesOnly();
                    ownedSeasons = OwnedSeasonsMap();
                }
                else
                {
                    // premieres_only / défaut : biblio Series + series timers + single timers.
                    excluded = ExcludedNames("Series", addSeriesTimers: true, addSingleTimers: true);
                }

                // Drop list persistante (bouton « Oublier » / page de config) : on retire
                // ces titres de la liste envoyée au LLM (épuration en amont).
                excluded.UnionWith(DroppedTitlesSet());
            }

            // is_scheduled en mode ciblé seulement (même sémantique qu'epg_tonight,
            // TimerNamesOnly). En mode pool les timers sont déjà exclus : le champ
            // y est structurellement false, donc pas de requêtes timers.
            var scheduled = targeted ? TimerNamesOnly() : null;

            // Whitelists chaînes/genres (inclusion) — set vide = pas de filtre.
            var wl = LoadWhitelists();
            if (LogGate.IsDebug(cfg, LogDomain.Epg))
            {
                _logger?.Info("[LLM_AI] [DEBUG] epg_series whitelists: channels={0} genres={1}",
                    wl.Channels?.Count ?? 0, wl.Genres?.Count ?? 0);
                if (wl.Any)
                    _logger?.Info("[LLM_AI] [DEBUG] epg_series wl channels=[{0}] genres=[{1}]",
                        wl.Channels == null ? "" : string.Join(",", wl.Channels),
                        wl.Genres == null ? "" : string.Join(",", wl.Genres));
            }

            var seen = new HashSet<string>();
            var kept = new List<(BaseItemDto p, bool? isNewSeason, string[] genres)>();
            int wlFiltered = 0, flagRejected = 0, wlRejected = 0;
            var flagSamples = new List<string>();
            var wlSamples = new List<string>();
            foreach (var p in programs.OrderBy(x => x.StartDate ?? DateTimeOffset.MaxValue))
            {
                var title = !string.IsNullOrEmpty(p.SeriesName) ? p.SeriesName : p.Name;
                if (string.IsNullOrEmpty(title)) continue;
                var key = Norm(title);
                if (!targeted && excluded.Contains(key)) continue;
                if (!seen.Add(key)) continue;              // dédupliquer par série
                if (!EpgAllowed(p)) continue;              // chat externe : policy parentale EPG
                var genres = GenreFor(p, genreMap);        // genres enrichis (BaseItem)
                // Mode ciblé : match de titre sur la série, le nom du
                // programme ET le titre d'épisode (accents pliés, casse
                // ignorée), puis on garde directement — le résultat porte
                // title + episode_title, le modèle ne peut plus confondre
                // la diffusion trouvée avec le titre demandé.
                if (targeted)
                {
                    if (!MatchesQuery(title, query) &&
                        !MatchesQuery(p.Name, query) &&
                        !MatchesQuery(p.EpisodeTitle, query)) continue;
                    kept.Add((p, null, genres));
                    continue;
                }
                if (IsExcludedGenre(genres, excludeGenres, series: true)) continue;
                if (wl.Any && !PassesWhitelists(p, genres, wl))
                {
                    wlFiltered++; wlRejected++;
                    if (wlSamples.Count < 8)
                        wlSamples.Add("{" + title + " ch=" + Norm(p.ChannelName ?? "") +
                                       " chId=" + (p.ChannelId ?? "?") +
                                       " g=[" + (genres == null ? "" : string.Join("/", genres)) + "]}");
                    continue;
                }
                if (!PassesFlags(p, flags))
                {
                    wlFiltered++; flagRejected++;
                    if (flagSamples.Count < 6)
                        flagSamples.Add("{" + title + " K=" + (p.IsKids == true) + " N=" + (p.IsNews == true) +
                                        " S=" + (p.IsSports == true) + " Ser=" + (p.IsSeries == true) + "}");
                    continue;
                }

                // Mode new_seasons : exclusion fine par saison possédée.
                bool? isNewSeason = null;
                if (newSeasons && ownedSeasons != null)
                {
                    int epSeason = p.ParentIndexNumber ?? 1;
                    if (ownedSeasons.TryGetValue(key, out var owned) && owned.Count > 0)
                    {
                        if (owned.Contains(epSeason)) continue;   // saison déjà possédée
                        isNewSeason = true;                        // nouvelle saison d'une série possédée
                    }
                    // sinon : série absente de la biblio -> gardée, is_new_season=null/false
                }
                kept.Add((p, newSeasons ? isNewSeason : null, genres));
            }

            // Pré-tri par pertinence (note + genre préféré + synopsis), cap,
            // puis re-tri chronologique pour la lisibilité.
            var picked = kept
                .OrderByDescending(t => RelevanceScore(t.p, t.genres, wl))
                .Take(limit)
                .OrderBy(t => t.p.StartDate ?? DateTimeOffset.MaxValue)
                .ToList();

            var results = new List<object>();
            foreach (var t in picked)
            {
                var p = t.p;
                var title = !string.IsNullOrEmpty(p.SeriesName) ? p.SeriesName : p.Name;
                results.Add(new
                {
                    title,
                    id = p.Id,
                    channel_id = p.ChannelId,
                    overview = Truncate(p.Overview, 300),
                    // Genres curatés (mapping GenreCleaner séries) : aligne le
                    // vocabulaire EPG sur celui de la bibliothèque.
                    genres = GenreCleanerMap.MapGenres(t.genres, true),
                    channel = p.ChannelName,
                    channel_number = p.ChannelNumber,
                    start = Local(p.StartDate),
                    end = Local(p.EndDate),
                    rating = p.CommunityRating,
                    year = p.ProductionYear,
                    season = p.ParentIndexNumber,
                    episode = p.IndexNumber,
                    episode_title = p.EpisodeTitle,
                    is_new_season = t.isNewSeason,
                    // false en mode pool (timers exclus), réel en mode ciblé.
                    is_scheduled = scheduled != null && scheduled.Contains(Norm(title))
                });
            }
            if (targeted)
                _logger?.Info("[LLM_AI] epg_series : recherche ciblée « {0} » → {1} diffusion(s) à venir (filtres de curation bypassés).",
                    query, results.Count);
            else
                _logger?.Info("[LLM_AI] epg_series : pool filtré {0} → cap {1} retenu(s) (whitelists/flags : {2} rejeté(s), plafond {3}).",
                    kept.Count, results.Count, wlFiltered, limit);
            if (LogGate.IsDebug(cfg, LogDomain.Epg) && wlRejected > 0)
                _logger?.Info("[LLM_AI] [DEBUG] epg_series wl rejetés={0}, échantillons : {1}",
                    wlRejected, string.Join(" | ", wlSamples));
            if (LogGate.IsDebug(cfg, LogDomain.Epg) && flagRejected > 0)
                _logger?.Info("[LLM_AI] [DEBUG] epg_series flags rejetés={0}, échantillons : {1}",
                    flagRejected, string.Join(" | ", flagSamples));

            // Capture mémoire réflexive — même rôle qu'epg_tonight
            // pour les runs d'enregistrement (runId posé par LlmScheduledTask).
            if (!string.IsNullOrEmpty(DecisionStore.ActiveRunId))
                foreach (var t in picked)
                {
                    var capTitle = !string.IsNullOrEmpty(t.p.SeriesName) ? t.p.SeriesName : t.p.Name;
                    var mapped = GenreCleanerMap.MapGenres(t.genres, true);
                    DecisionStore.CaptureCandidate("epg_series", t.p.Id.ToString(), capTitle,
                        t.p.ChannelName, t.p.StartDate, mapped);
                    EpgSnapshotStore.Upsert(t.p, mapped, _logger);
                }

            // Mode ciblé vide : note explicite, sinon le modèle comble le blanc
            // avec un autre programme (fausse attribution).
            if (targeted && results.Count == 0)
                return JsonSerializer.Serialize(new
                {
                    total = 0,
                    results,
                    note = "aucun programme EPG à venir ne correspond au titre demandé — ne présente aucun autre programme comme réponse à cette recherche"
                }, s_json);

            return JsonSerializer.Serialize(new { total = results.Count, results }, s_json);
        }

        /// <summary>
        /// Films de l'EPG à venir, absents de la bibliothèque et non déjà
        /// programmés (single timers) :
        /// IsMovie=true (pas de filtre Kids/News), aucun genre exclu par défaut,
        /// exclusion = films biblio + single timers, tri par date, dédupliquer.
        /// v2.20.2 : paramètre <c>query</c> = recherche ciblée par titre —
        /// même sémantique qu'<see cref="EpgSeries"/> (filtres de curation
        /// bypassés, policy parentale et dédup conservées).
        /// </summary>
        private string EpgMovies(JsonElement args)
        {
            // Aucun genre exclu par défaut.
            var excludeGenres = NormGenreSet(OptStringArray(args, "exclude_genres") ?? Array.Empty<string>());

            // Recherche ciblée par titre — cf. EpgSeries.
            string query = OptString(args, "query");
            bool targeted = !string.IsNullOrWhiteSpace(query);

            // Plafond dur côté serveur + pool élargi pour le pré-tri.
            var cfg = Plugin.Instance?.Configuration;
            int maxBatch = Math.Max(1, cfg?.MaxMovieBatch ?? 30);
            int limit = Math.Min(OptInt(args, "limit", maxBatch), maxBatch);
            const int POOL = 300;

            // Flags orthogonaux (kids/news/sports) pour les films — opt-in.
            var flags = LoadFlags(series: false);

            var q = new InternalItemsQuery
            {
                IsMovie = true,
                HasAired = false,
                Limit = POOL
            };
            var programs = (_liveTv.GetPrograms(q)?.Items) ?? Array.Empty<BaseItemDto>();
            // GetPrograms ne peuple pas Genres sur le DTO ; on enrichit depuis
            // les BaseItem (LiveTvProgram) via une requête library (Id -> Genres).
            var genreMap = BuildGenreMap(q);
            // Exclusions de curation (SAUF mode ciblé : un film déjà possédé
            // ou hors préférences qui repasse à l'antenne reste une info).
            HashSet<string> excluded = null;
            if (!targeted)
            {
                excluded = ExcludedNames("Movie", addSeriesTimers: false, addSingleTimers: true);
                // Drop list persistante : retire ces titres de la liste envoyée au LLM.
                excluded.UnionWith(DroppedTitlesSet());
            }

            // is_scheduled en mode ciblé seulement (cf. EpgSeries).
            var scheduled = targeted ? TimerNamesOnly() : null;

            // Whitelists chaînes/genres (inclusion) — set vide = pas de filtre.
            var wl = LoadWhitelists();
            if (LogGate.IsDebug(cfg, LogDomain.Epg))
            {
                _logger?.Info("[LLM_AI] [DEBUG] epg_movies whitelists: channels={0} genres={1}",
                    wl.Channels?.Count ?? 0, wl.Genres?.Count ?? 0);
                if (wl.Any)
                    _logger?.Info("[LLM_AI] [DEBUG] epg_movies wl channels=[{0}] genres=[{1}]",
                        wl.Channels == null ? "" : string.Join(",", wl.Channels),
                        wl.Genres == null ? "" : string.Join(",", wl.Genres));
            }

            var seen = new HashSet<string>();
            var kept = new List<(BaseItemDto p, string[] genres)>();
            int wlFiltered = 0, flagRejected = 0, wlRejected = 0;
            var flagSamples = new List<string>();
            var wlSamples = new List<string>();
            foreach (var p in programs.OrderBy(x => x.StartDate ?? DateTimeOffset.MaxValue))
            {
                var title = p.Name;
                if (string.IsNullOrEmpty(title)) continue;
                var key = Norm(title);
                if (!targeted && excluded.Contains(key)) continue;
                if (!seen.Add(key)) continue;
                if (!EpgAllowed(p)) continue;              // chat externe : policy parentale EPG
                var genres = GenreFor(p, genreMap);        // genres enrichis (BaseItem)
                // Mode ciblé : match de titre, pas de filtre de curation.
                if (targeted)
                {
                    if (!MatchesQuery(title, query) && !MatchesQuery(p.EpisodeTitle, query)) continue;
                    kept.Add((p, genres));
                    continue;
                }
                if (IsExcludedGenre(genres, excludeGenres, series: false)) continue;
                if (wl.Any && !PassesWhitelists(p, genres, wl))
                {
                    wlFiltered++; wlRejected++;
                    if (wlSamples.Count < 8)
                        wlSamples.Add("{" + title + " ch=" + Norm(p.ChannelName ?? "") +
                                       " chId=" + (p.ChannelId ?? "?") +
                                       " g=[" + (genres == null ? "" : string.Join("/", genres)) + "]}");
                    continue;
                }
                if (!PassesFlags(p, flags))
                {
                    wlFiltered++; flagRejected++;
                    if (flagSamples.Count < 6)
                        flagSamples.Add("{" + title + " K=" + (p.IsKids == true) + " N=" + (p.IsNews == true) +
                                        " S=" + (p.IsSports == true) + " M=" + (p.IsMovie == true) + "}");
                    continue;
                }
                kept.Add((p, genres));
            }
            if (LogGate.IsDebug(cfg, LogDomain.Epg) && wlRejected > 0)
                _logger?.Info("[LLM_AI] [DEBUG] epg_movies wl rejetés={0}, échantillons : {1}",
                    wlRejected, string.Join(" | ", wlSamples));
            if (LogGate.IsDebug(cfg, LogDomain.Epg) && flagRejected > 0)
                _logger?.Info("[LLM_AI] [DEBUG] epg_movies flags rejetés={0}, échantillons : {1}",
                    flagRejected, string.Join(" | ", flagSamples));

            // Pré-tri par pertinence, cap, puis re-tri chronologique.
            var picked = kept
                .OrderByDescending(t => RelevanceScore(t.p, t.genres, wl))
                .Take(limit)
                .OrderBy(t => t.p.StartDate ?? DateTimeOffset.MaxValue)
                .ToList();

            var results = new List<object>();
            foreach (var t in picked)
            {
                var p = t.p;
                results.Add(new
                {
                    title = p.Name,
                    id = p.Id,
                    channel_id = p.ChannelId,
                    overview = Truncate(p.Overview, 300),
                    // Genres curatés (mapping GenreCleaner films).
                    genres = GenreCleanerMap.MapGenres(t.genres, false),
                    channel = p.ChannelName,
                    channel_number = p.ChannelNumber,
                    start = Local(p.StartDate),
                    end = Local(p.EndDate),
                    rating = p.CommunityRating,
                    year = p.ProductionYear,
                    is_scheduled = scheduled != null && scheduled.Contains(Norm(p.Name))
                });
            }
            if (targeted)
                _logger?.Info("[LLM_AI] epg_movies : recherche ciblée « {0} » → {1} diffusion(s) à venir (filtres de curation bypassés).",
                    query, results.Count);
            else
                _logger?.Info("[LLM_AI] epg_movies : pool filtré {0} → cap {1} retenu(s) (whitelists/flags : {2} rejeté(s), plafond {3}).",
                    kept.Count, results.Count, wlFiltered, limit);

            // Capture mémoire réflexive — même rôle qu'epg_tonight
            // pour le run films (runId posé par LlmScheduledTask).
            if (!string.IsNullOrEmpty(DecisionStore.ActiveRunId))
                foreach (var t in picked)
                {
                    var mapped = GenreCleanerMap.MapGenres(t.genres, false);
                    DecisionStore.CaptureCandidate("epg_movies", t.p.Id.ToString(), t.p.Name,
                        t.p.ChannelName, t.p.StartDate, mapped);
                    EpgSnapshotStore.Upsert(t.p, mapped, _logger);
                }

            // Mode ciblé vide : note explicite (même contrat qu'epg_series).
            if (targeted && results.Count == 0)
                return JsonSerializer.Serialize(new
                {
                    total = 0,
                    results,
                    note = "aucun film EPG à venir ne correspond au titre demandé — ne présente aucun autre programme comme réponse à cette recherche"
                }, s_json);

            return JsonSerializer.Serialize(new { total = results.Count, results }, s_json);
        }

        /// <summary>
        /// Vrai si la diffusion <paramref name="a"/> porte un contenu PLUS récent
        /// que <paramref name="b"/> — déduplication par titre d'
        /// <see cref="EpgTonight"/> : n° de saison, puis n° d'épisode (une
        /// rediffusion porte un numéro INFÉRIEUR à l'épisode inédit), puis heure
        /// de début (égalité de contenu → diffusion la plus tardive ; films et
        /// EPG non numérotés). Absent de numérotation → -1 (passe après tout
        /// numéro réel).
        /// </summary>
        private static bool FresherAirContent(BaseItemDto a, BaseItemDto b)
        {
            int aSeason = a.ParentIndexNumber ?? -1, bSeason = b.ParentIndexNumber ?? -1;
            if (aSeason != bSeason) return aSeason > bSeason;
            int aEp = a.IndexNumber ?? -1, bEp = b.IndexNumber ?? -1;
            if (aEp != bEp) return aEp > bEp;
            return (a.StartDate ?? DateTimeOffset.MinValue) > (b.StartDate ?? DateTimeOffset.MinValue);
        }

        /// <summary>
        /// Programmes de l'EPG pour « ce soir » : fenêtre temporelle bornée par
        /// <see cref="PluginConfiguration.TonightWindowStart"/> /
        /// <see cref="PluginConfiguration.TonightWindowEnd"/> (défaut : maintenant
        /// → 23:59), en sémantique de CHEVAUCHEMENT — un programme déjà EN COURS
        /// est inclus (sa fin déborde dans la fenêtre), v1.13.21.1. Tous types
        /// confondus (séries ET films, pas de filtre IsSeries/IsMovie),
        /// <c>HasAired=false</c>. Contrairement à
        /// <see cref="EpgSeries"/>/<see cref="EpgMovies"/> :
        /// <list type="bullet">
        /// <item>la bibliothèque n'est PAS exclue (un film qu'on possède mais qui
        ///   passe ce soir = à regarder, pas à enregistrer — le LLM décidera).</item>
        /// <item>les timers ne sont pas exclus mais marqués <c>is_scheduled=true</c>
        ///   (un programme déjà enregistré reste recommandable « à regarder en
        ///   direct »).</item>
        /// <item>les flags Kids/News/Sports fusionnent séries + films (un programme
        ///   kid passe si l'un des deux flags est activé).</item>
        /// <item>déduplication par titre : la diffusion au CONTENU le plus récent
        ///   gagne (n° saison/épisode le plus haut — une rediffusion porte un
        ///   numéro INFÉRIEUR à l'épisode inédit ; repli sur la diffusion la plus
        ///   tardive pour les films/EPG non numérotés). Ne pas garder la première
        ///   diffusion : une rediffusion de 19 h masquerait l'épisode inédit de
        ///   21 h, seul visible du LLM.</item>
        /// </list>
        /// Même forme de retour que epg_series/epg_movies + <c>is_series</c>/
        /// <c>is_movie</c>/<c>is_scheduled</c> pour que le LLM positionne
        /// <c>kind</c> et que l'UI sache si un timer existe. Plafond
        /// <see cref="PluginConfiguration.MaxTonightBatch"/> après pré-tri par
        /// pertinence (chat externe : répartition sur toute la fenêtre, cf.
        /// le code de sélection).
        /// </summary>
        private string EpgTonight(JsonElement args, bool uncurated = false)
        {
            var excludeGenres = NormGenreSet(uncurated
                ? Array.Empty<string>()
                : (OptStringArray(args, "exclude_genres") ?? Array.Empty<string>()));

            var cfg = Plugin.Instance?.Configuration;
            int maxBatch = Math.Max(1, cfg?.MaxTonightBatch ?? 10);
            // Chat externe : plafond dur tool (indépendant de MaxTonightBatch)
            // pour que le LLM puisse couvrir toute la fenêtre, pas seulement
            // les premières heures.
            int hardCap = uncurated
                ? 40
                : (ParentalUser != null ? Math.Max(maxBatch, 40) : maxBatch);
            // epg_now (uncurated) : vue informative BRUTE, défaut généreux.
            int limit = Math.Min(OptInt(args, "limit", uncurated ? 30 : maxBatch), hardCap);
            const int POOL = 300;

            // Fenêtre temporelle « ce soir » (HH:mm, heure locale). Défaut :
            // maintenant → 23:59. MinStartDate/MaxStartDate sont DateTimeOffset?.
            DateTimeOffset minStart, maxStart;
            {
                var now = DateTimeOffset.Now;
                var today = now.Date;
                minStart = TonightService.TryParseHHmmWarned(cfg?.TonightWindowStart, "TonightWindowStart", _logger, out var st)
                    ? new DateTimeOffset(today.Add(st), now.Offset)
                    : now;
                // Fin de fenêtre : ce soir 23:59 (défaut), ou l'heure configurée.
                // Si l'heure de fin est avant l'heure de début (ex. 01:00 pour
                // veiller tard), on la reporte au lendemain.
                var endStr = cfg?.TonightWindowEnd;
                if (string.IsNullOrWhiteSpace(endStr)) endStr = "23:59";
                if (TonightService.TryParseHHmmWarned(endStr, "TonightWindowEnd", _logger, out var et))
                {
                    var endDt = today.Add(et);
                    if (endDt < minStart) endDt = endDt.AddDays(1);
                    maxStart = new DateTimeOffset(endDt, now.Offset);
                }
                else
                {
                    maxStart = new DateTimeOffset(today.AddHours(23).AddMinutes(59), now.Offset);
                }
            }

            // Flags fusionnés séries + films : un programme kid/news/sports passe
            // si l'un OU l'autre des flags catégorie est activé.
            var flags = LoadFlags(series: true);
            foreach (var f in LoadFlags(series: false))
                flags.Add(f);

            // CHEVAUCHEMENT (v1.13.21.1) : « ce soir » = finit après le début de
            // fenêtre ET commence avant sa fin (un programme déjà EN COURS
            // compte). HasAired=false écarte les terminés ; on ne borne donc que
            // le début par la fin de fenêtre, le filtre C# ci-dessous fait foi
            // (ce build ignore ou casse la fenêtre SQL).
            var q = new InternalItemsQuery
            {
                HasAired = false,
                MaxStartDate = maxStart,
                Limit = POOL
            };
            var programs = (_liveTv.GetPrograms(q)?.Items) ?? Array.Empty<BaseItemDto>();
            if (programs.Length == 0)
            {
                // Fallback mémoire : ce build n'honore pas MinStartDate/MaxStartDate
                // sur GetPrograms (0 résultat). On relance SANS fenêtre ; le filtre
                // de chevauchement + plafond POOL se font plus bas.
                var fq = new InternalItemsQuery { HasAired = false };
                programs = (_liveTv.GetPrograms(fq)?.Items) ?? Array.Empty<BaseItemDto>();
                _logger?.Info("[LLM_AI] epg_tonight : fenêtre SQL 0 résultat → fallback mémoire (pool brut {0}).",
                    programs.Length);
            }
            // Chevauchement [début de fenêtre, fin de fenêtre] : fin >= début de
            // fenêtre ET début <= fin de fenêtre (EndDate absent → repli
            // StartDate). Un programme déjà en cours (fini après « maintenant »)
            // passe ; un programme terminé est déjà écarté par HasAired=false.
            programs = programs
                .Where(p => p.StartDate.HasValue && p.StartDate <= maxStart
                            && (p.EndDate ?? p.StartDate) >= minStart)
                .OrderBy(p => p.StartDate)
                .Take(POOL)
                .ToArray();

            var genreMap = BuildGenreMap(q);

            // Drop list persistante : retire ces titres de la liste envoyée au
            // LLM. epg_now (vue informative) : bypass — pas une reco.
            var excluded = uncurated
                ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                : DroppedTitlesSet();
            // Timers : non exclus, mais marqués is_scheduled (recommandable en direct).
            var scheduled = TimerNamesOnly();

            var wl = LoadWhitelists();
            if (LogGate.IsDebug(cfg, LogDomain.Epg))
            {
                _logger?.Info(uncurated
                    ? "[LLM_AI] epg_now fenêtre {0:o} → {1:o} ; AUCUNE whitelist de préférence (vue informative brute)."
                    : "[LLM_AI] epg_tonight fenêtre {0:o} → {1:o} ; whitelists: channels={2} genres={3}",
                    minStart, maxStart, wl.Channels?.Count ?? 0, wl.Genres?.Count ?? 0);
            }

            // Dédup par titre : on garde la diffusion au CONTENU le plus récent
            // (FresherAirContent), pas la plus tôt — une rediffusion masquerait
            // l'épisode inédit.
            var best = new Dictionary<string, BaseItemDto>();
            foreach (var p in programs)
            {
                var t = !string.IsNullOrEmpty(p.SeriesName) ? p.SeriesName : p.Name;
                if (string.IsNullOrEmpty(t)) continue;
                var k = Norm(t);
                if (string.IsNullOrEmpty(k) || excluded.Contains(k)) continue;
                if (!best.TryGetValue(k, out var cur) || FresherAirContent(p, cur))
                    best[k] = p;
            }

            var kept = new List<(BaseItemDto p, string[] genres, bool isScheduled)>();
            int wlFiltered = 0, flagRejected = 0, wlRejected = 0;
            var flagSamples = new List<string>();
            var wlSamples = new List<string>();
            // Anti-privation (v2.3.3) : on ne collecte que les rejets par
            // exclude_genres du LLM (candidats à la ré-inclusion si le pool
            // affame) ; whitelists et flags restent DURS.
            var genreExcluded = new List<(BaseItemDto p, string[] genres, bool isScheduled)>();
            foreach (var p in best.Values.OrderBy(x => x.StartDate ?? DateTimeOffset.MaxValue))
            {
                var title = !string.IsNullOrEmpty(p.SeriesName) ? p.SeriesName : p.Name;
                var key = Norm(title);
                var genres = GenreFor(p, genreMap);
                if (!EpgAllowed(p)) continue;   // chat externe : policy parentale EPG
                if (uncurated)
                {
                    // epg_now : AUCUNE curation de préférence (whitelist
                    // genres/chaînes, flags, exclusion de genres) — le filtre
                    // PARENTAL ci-dessus reste appliqué.
                    kept.Add((p, genres, scheduled.Contains(key)));
                    continue;
                }
                if (IsExcludedGenre(genres, excludeGenres, SeriesCtx(p)))
                {
                    // Rejet de SES propres exclusions seulement — conservé pour
                    // la ré-inclusion anti-privation ci-dessous (whitelists et
                    // flags n'ont pas encore été évalués sur cet item).
                    genreExcluded.Add((p, genres, scheduled.Contains(key)));
                    continue;
                }
                if (wl.Any && !PassesWhitelists(p, genres, wl))
                {
                    wlFiltered++; wlRejected++;
                    if (wlSamples.Count < 8)
                        wlSamples.Add("{" + title + " ch=" + Norm(p.ChannelName ?? "") +
                                       " chId=" + (p.ChannelId ?? "?") +
                                       " g=[" + (genres == null ? "" : string.Join("/", genres)) + "]}");
                    continue;
                }
                if (!PassesFlags(p, flags))
                {
                    wlFiltered++; flagRejected++;
                    if (flagSamples.Count < 6)
                        flagSamples.Add("{" + title + " K=" + (p.IsKids == true) + " N=" + (p.IsNews == true) +
                                        " S=" + (p.IsSports == true) + "}");
                    continue;
                }
                kept.Add((p, genres, scheduled.Contains(key)));
            }
            if (LogGate.IsDebug(cfg, LogDomain.Epg) && wlRejected > 0)
                _logger?.Info("[LLM_AI] [DEBUG] epg_tonight wl rejetés={0}, échantillons : {1}",
                    wlRejected, string.Join(" | ", wlSamples));
            if (LogGate.IsDebug(cfg, LogDomain.Epg) && flagRejected > 0)
                _logger?.Info("[LLM_AI] [DEBUG] epg_tonight flags rejetés={0}, échantillons : {1}",
                    flagRejected, string.Join(" | ", flagSamples));

            // Anti-privation (v2.3.3) : pool curaté sous le minimum du run → on
            // ré-inclut les écartés par exclude_genres du LLM seulement, marqués
            // « hors_vos_genres » (le LLM reste juge). Whitelists et flags
            // restent DURS : leurs rejets ne sont JAMAIS ré-admis.
            int curatedCount = kept.Count;
            int minPool = Math.Max(1, cfg?.TonightMinRecommendations ?? 3);
            var horsGenresIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!uncurated && curatedCount < minPool && genreExcluded.Count > 0)
            {
                foreach (var g in genreExcluded)
                {
                    if (wl.Any && !PassesWhitelists(g.p, g.genres, wl)) continue;
                    if (!PassesFlags(g.p, flags)) continue;
                    kept.Add(g);
                    if (!string.IsNullOrEmpty(g.p.Id)) horsGenresIds.Add(g.p.Id);
                }
                if (horsGenresIds.Count > 0)
                    _logger?.Info("[LLM_AI] epg_tonight : pool curaté mince ({0} < min {1}) — {2} programme(s) écarté(s) par exclude_genres ré-inclu(s), marqués « hors_vos_genres ».",
                        curatedCount, minPool, horsGenresIds.Count);
            }

            // Pré-tri et cap. Chat externe (ParentalUser) : RÉPARTITION sur TOUTE
            // la fenêtre (« limit » tranches chronologiques, meilleur par
            // pertinence dans chacune) — un pré-tri global laisserait le cap
            // absorber le seul début de fenêtre. Autres chemins : pré-tri global.
            List<(BaseItemDto p, string[] genres, bool isScheduled)> picked;
            var ordered = kept.OrderBy(x => x.p.StartDate ?? DateTimeOffset.MaxValue).ToList();
            if (uncurated)
            {
                // epg_now : ordre chronologique strict, aucun pré-tri par
                // pertinence (c'est une liste d'information, pas une reco).
                picked = ordered.Take(limit).ToList();
            }
            else if (ParentalUser == null || ordered.Count <= limit)
            {
                picked = ordered
                    .OrderByDescending(t => RelevanceScore(t.p, t.genres, wl))
                    .Take(limit)
                    .OrderBy(t => t.p.StartDate ?? DateTimeOffset.MaxValue)
                    .ToList();
            }
            else
            {
                picked = new List<(BaseItemDto, string[], bool)>(limit);
                int n = ordered.Count;
                for (int i = 0; i < limit; i++)
                {
                    int from = i * n / limit;
                    int to = Math.Max(from + 1, (i + 1) * n / limit); // exclusive
                    var slice = ordered.Skip(from).Take(to - from);
                    picked.Add(slice.OrderByDescending(t => RelevanceScore(t.p, t.genres, wl)).First());
                }
                picked = picked.OrderBy(t => t.p.StartDate ?? DateTimeOffset.MaxValue).ToList();
            }

            var results = new List<object>();
            var nowLocal = DateTimeOffset.Now;
            foreach (var t in picked)
            {
                var p = t.p;
                var title = !string.IsNullOrEmpty(p.SeriesName) ? p.SeriesName : p.Name;
                // À l'antenne maintenant : commencé ET pas encore terminé —
                // utile au LLM pour « présentement ».
                var sd = p.StartDate ?? nowLocal;
                var ed = p.EndDate ?? sd;
                bool onAir = sd <= nowLocal && ed > nowLocal;
                results.Add(new
                {
                    title,
                    id = p.Id,
                    channel_id = p.ChannelId,
                    overview = Truncate(p.Overview, 200),
                    // Genres curatés (mapping GenreCleaner, table selon le type
                    // du programme) : même vocabulaire que le profil de goût
                    // de l'usager (bibliothèque, déjà curatée par GenreCleaner).
                    genres = GenreCleanerMap.MapGenres(t.genres, SeriesCtx(p)),
                    channel = p.ChannelName,
                    channel_number = p.ChannelNumber,
                    start = Local(p.StartDate),
                    end = Local(p.EndDate),
                    rating = p.CommunityRating,
                    year = p.ProductionYear,
                    season = p.ParentIndexNumber,
                    episode = p.IndexNumber,
                    episode_title = p.EpisodeTitle,
                    is_series = p.IsSeries == true,
                    is_movie = p.IsMovie == true,
                    is_scheduled = t.isScheduled,
                    is_onair = onAir,
                    // v2.3.3 anti-privation : programme ré-admis après rejet par
                    // les exclude_genres du LLM (pool curaté trop mince) — le
                    // LLM sait qu'il sort de SES critères de ce tour.
                    hors_vos_genres = horsGenresIds.Contains(p.Id)
                });
            }
            // Recensement des genres émis au LLM (post-mapping GenreCleaner),
            // pour vérifier dans le log que le mapping est actif.
            var emittedGenres = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in kept)
                foreach (var g in GenreCleanerMap.MapGenres(t.genres, SeriesCtx(t.p)))
                    emittedGenres.Add(g);
            _logger?.Info(uncurated
                    ? "[LLM_AI] epg_now : {0} genre(s) émis au LLM (pool de {1}) : {2}"
                    : "[LLM_AI] epg_tonight : {0} genre(s) émis au LLM (pool de {1}) : {2}",
                emittedGenres.Count, kept.Count,
                string.Join(", ", emittedGenres.OrderBy(x => x, StringComparer.OrdinalIgnoreCase)));
            if (uncurated)
                _logger?.Info("[LLM_AI] epg_now : pool de {0} → {1} retenu(s) (aucune curation de préférence — parental appliqué, plafond {2}).",
                    kept.Count, results.Count, limit);
            else
                _logger?.Info("[LLM_AI] epg_tonight : pool filtré {0} → cap {1} retenu(s) (whitelists/flags : {2} rejeté(s), plafond {3}).",
                    kept.Count, results.Count, wlFiltered, limit);

            // Capture mémoire réflexive : le menu émis est joint au run courant
            // (runId posé par TonightService) pour l'analyse hebdo. No-op hors
            // run ou flag off ; best-effort.
            if (!string.IsNullOrEmpty(DecisionStore.ActiveRunId))
                foreach (var t in picked)
                {
                    var capTitle = !string.IsNullOrEmpty(t.p.SeriesName) ? t.p.SeriesName : t.p.Name;
                    var mapped = GenreCleanerMap.MapGenres(t.genres, SeriesCtx(t.p));
                    DecisionStore.CaptureCandidate("epg", t.p.Id.ToString(), capTitle,
                        t.p.ChannelName, t.p.StartDate, mapped);
                    // Snapshot EPG : fige le programme (durée de
                    // diffusion → % du direct, description, genres).
                    EpgSnapshotStore.Upsert(t.p, mapped, _logger);
                }

            // Note d'anti-privation (v2.3.3) : informe le LLM de l'état réel
            // du pool — ré-inclusions marquées, ou maigreur persistante (il
            // doit alors s'appuyer sur enregistrements + réserve). Émise en
            // plus de « total » ; null quand le pool est sain.
            string note = null;
            if (!uncurated)
            {
                if (horsGenresIds.Count > 0)
                    note = "Pool mince ce soir (" + curatedCount + " programme(s) dans tes critères) : "
                         + horsGenresIds.Count + " programme(s) écartés par tes exclude_genres ont été "
                         + "ré-inclus (marqués hors_vos_genres=true) pour ne pas t'affamer — "
                         + "recommande-les seulement s'ils collent au profil de l'usager.";
                else if (kept.Count < minPool)
                    note = "Pool curaté mince ce soir (" + kept.Count + " programme(s) dans tes "
                         + "chaînes/genres préférés) — appuie-toi sur les ENREGISTREMENTS non "
                         + "visionnés et la RÉSERVE BIBLIOTHÈQUE pour compléter tes recommandations.";
            }
            return JsonSerializer.Serialize(new { total = results.Count, note, results }, s_json);
        }

        // ------------------------------------------------------------------
        //  Helpers EPG / diff / whitelists
        // ------------------------------------------------------------------

        /// <summary>
        /// Drop list persistante (config <see cref="PluginConfiguration.DroppedTitles"/>)
        /// → ensemble de noms normalisés à exclure des résultats epg_series/epg_movies
        /// (épuration en amont : ces titres ne sont jamais envoyés au LLM, qui ne peut
        /// donc plus les recommander). Alimentée par le bouton « Oublier » de la page
        /// de recommandations et par le champ éditable de la page de config.
        /// Tolère un JSON mal formé (renvoie un ensemble vide).
        /// </summary>
        internal static HashSet<string> DroppedTitlesSet()
        {
            var set = new HashSet<string>();
            var raw = Plugin.Instance?.Configuration?.DroppedTitles;
            if (string.IsNullOrWhiteSpace(raw)) return set;
            try
            {
                using (var doc = JsonDocument.Parse(raw))
                {
                    if (doc.RootElement.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var el in doc.RootElement.EnumerateArray())
                        {
                            if (el.ValueKind == JsonValueKind.String)
                            {
                                var n = Norm(el.GetString() ?? "");
                                if (!string.IsNullOrEmpty(n)) set.Add(n);
                            }
                        }
                    }
                }
            }
            catch { /* JSON invalide : on ignore (set vide) */ }
            return set;
        }

        /// <summary>
        /// Filtres d'inclusion (chaînes/genres) lus depuis la config
        /// (<see cref="PluginConfiguration.ChannelWhitelist"/>,
        /// <see cref="PluginConfiguration.GenreWhitelist"/>). Chaque set vide
        /// = pas de filtre sur cette dimension (on garde tout). Les flags
        /// orthogonaux Kids/News/Sports sont gérés séparément par
        /// <see cref="LoadFlags"/>/<see cref="PassesFlags"/> (opt-in par
        /// catégorie). Spécifiques à la tâche de recommandation.
        /// </summary>
        private readonly struct WhitelistFilter
        {
            public readonly HashSet<string> Channels; // Norm(ChannelName)
            public readonly HashSet<string> Genres;    // lowercase
            public WhitelistFilter(HashSet<string> ch, HashSet<string> ge)
            { Channels = ch; Genres = ge; }
            public bool Any => (Channels != null && Channels.Count > 0)
                            || (Genres != null && Genres.Count > 0);
        }

        private static WhitelistFilter LoadWhitelists()
        {
            var cfg = Plugin.Instance?.Configuration;
            return new WhitelistFilter(
                ParseNormSet(cfg?.ChannelWhitelist),
                ParseLowerSet(cfg?.GenreWhitelist));
        }

        /// <summary>
        /// Flags orthogonaux par catégorie (séries/films) : subset de
        /// {kids,news,sports} à INCLURE en plus de la fiction. Vide = fiction
        /// seulement (les programmes IsKids/IsNews/IsSports sont exclus).
        /// Modèle opt-in : la fiction pure (aucun de ces flags) passe toujours ;
        /// un programme marqué passe si son flag est activé. Les catégories
        /// series/films sont garanties par l'appel outil (epg_series/epg_movies),
        /// pas par un flag — d'où l'absence de series/films ici.
        /// </summary>
        private static HashSet<string> LoadFlags(bool series)
        {
            var cfg = Plugin.Instance?.Configuration;
            return ParseLowerSet(series ? cfg?.SeriesFlags : cfg?.MovieFlags);
        }

        private static bool PassesFlags(BaseItemDto p, HashSet<string> enabled)
        {
            bool kids = p.IsKids == true, news = p.IsNews == true, sports = p.IsSports == true;
            bool hasFlag = kids || news || sports;
            if (enabled == null || enabled.Count == 0)
                return !hasFlag;                       // vide = fiction seulement
            return !hasFlag                            // fiction pure : toujours OK
                || (kids   && enabled.Contains("kids"))
                || (news   && enabled.Contains("news"))
                || (sports && enabled.Contains("sports"));
        }

        /// <summary>Parse un tableau JSON de chaînes en HashSet normalisé (Norm).</summary>
        private static HashSet<string> ParseNormSet(string raw)
        {
            var set = new HashSet<string>();
            if (string.IsNullOrWhiteSpace(raw)) return set;
            try
            {
                using (var doc = JsonDocument.Parse(raw))
                {
                    if (doc.RootElement.ValueKind == JsonValueKind.Array)
                        foreach (var el in doc.RootElement.EnumerateArray())
                            if (el.ValueKind == JsonValueKind.String)
                            { var n = Norm(el.GetString() ?? ""); if (!string.IsNullOrEmpty(n)) set.Add(n); }
                }
            }
            catch { /* JSON invalide : set vide */ }
            return set;
        }

        /// <summary>Parse un tableau JSON de chaînes en HashSet lowercase.</summary>
        private static HashSet<string> ParseLowerSet(string raw)
        {
            var set = new HashSet<string>();
            if (string.IsNullOrWhiteSpace(raw)) return set;
            try
            {
                using (var doc = JsonDocument.Parse(raw))
                {
                    if (doc.RootElement.ValueKind == JsonValueKind.Array)
                        foreach (var el in doc.RootElement.EnumerateArray())
                            if (el.ValueKind == JsonValueKind.String)
                            { var s = (el.GetString() ?? "").ToLowerInvariant(); if (!string.IsNullOrEmpty(s)) set.Add(s); }
                }
            }
            catch { /* JSON invalide : set vide */ }
            return set;
        }

        /// <summary>
        /// Vrai si le programme passe les whitelists chaînes/genres (inclusion).
        /// Un set vide sur une dimension = pas de filtre sur cette dimension.
        /// Les flags orthogonaux Kids/News/Sports sont gérés séparément par
        /// <see cref="PassesFlags"/> (modèle opt-in par catégorie).
        /// </summary>
        private static bool PassesWhitelists(BaseItemDto p, string[] genres, WhitelistFilter f)
        {
            if (f.Channels != null && f.Channels.Count > 0)
                if (!f.Channels.Contains(Norm(p.ChannelName ?? ""))) return false;

            if (f.Genres != null && f.Genres.Count > 0)
            {
                // Clés brute + mappée (GenreCleaner) : une whitelist saisie
                // dans l'UI (vocabulaire EPG brut) continue de matcher après
                // activation du mapping, et vice versa.
                if (!GenreCleanerMap.GenreKeys(genres, SeriesCtx(p)).Overlaps(f.Genres))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Score de pertinence déterministe pour le pré-tri avant le cap :
        /// note communautaire (principal) + bonus si un genre fait partie de
        /// la whitelist de genres (préférence explicite) + léger bonus si un
        /// synopsis est disponible (meilleure matière à recommander).
        /// </summary>
        private static double RelevanceScore(BaseItemDto p, string[] genres, WhitelistFilter wl)
        {
            double s = (p.CommunityRating ?? 0) * 2.0;
            if (wl.Genres != null && wl.Genres.Count > 0 && genres != null)
            {
                if (GenreCleanerMap.GenreKeys(genres, SeriesCtx(p)).Overlaps(wl.Genres))
                    s += 2.0;
            }
            if (!string.IsNullOrWhiteSpace(p.Overview)) s += 0.5;
            return s;
        }

        /// <summary>
        /// Construit un dictionnaire <c>Id (Guid) -> Genres</c> des programmes
        /// LiveTv correspondant aux mêmes filtres que la requête <paramref name="src"/>.
        /// <see cref="ILiveTvManager.GetPrograms(InternalItemsQuery)"/> renvoie des
        /// <c>BaseItemDto</c> SANS le champ <c>Genres</c> peuplé (l'API REST exige
        /// Fields=Genres pour l'obtenir). En revanche, les <c>BaseItem</c>
        /// (LiveTvProgram) récupérés via <see cref="ILibraryManager.GetItemsResult"/>
        /// portent bien <c>Genres</c>. On fait donc une seconde requête library pour
        /// enrichir les genres, et on les recroise par Id avec les DTO de GetPrograms
        /// (qui portent canal/dates/flags/overview, non couverts par la requête library
        /// de la même façon). Aucune régression si un Id n'est pas retrouvé (fallback
        /// vide = comportement précédent).
        /// </summary>
        private Dictionary<string, string[]> BuildGenreMap(InternalItemsQuery src)
        {
            var map = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var gq = new InternalItemsQuery
                {
                    IncludeItemTypes = new[] { "Program" },
                    IsSeries = src.IsSeries,
                    IsMovie = src.IsMovie,
                    HasAired = src.HasAired,
                    IsKids = src.IsKids,
                    IsNews = src.IsNews,
                    IsSports = src.IsSports,
                    ParentIndexNumber = src.ParentIndexNumber,
                    IndexNumber = src.IndexNumber,
                    Limit = 1000
                };
                var items = _library.GetItemsResult(gq)?.Items ?? Array.Empty<BaseItem>();
                bool verbose = LogGate.IsDebug(Plugin.Instance?.Configuration, LogDomain.Epg);
                if (verbose)
                    _logger?.Info("[LLM_AI] [DEBUG] BuildGenreMap: {0} programmes (IsSeries={1} IsMovie={2} HasAired={3} IsKids={4} IsNews={5} IsSports={6})",
                        items.Length, gq.IsSeries, gq.IsMovie, gq.HasAired, gq.IsKids, gq.IsNews, gq.IsSports);
                int withGenres = 0;
                foreach (var it in items)
                {
                    // Le DTO.Id de GetPrograms est l'InternalId (Int64) exposé en
                    // string (EnableInternalIdsExternally), pas le Guid BaseItem.Id.
                    var id = it.InternalId.ToString();
                    if (!map.ContainsKey(id))
                        map[id] = it.Genres ?? Array.Empty<string>();
                    if (it.Genres != null && it.Genres.Length > 0) withGenres++;
                }
                if (verbose && items.Length > 0)
                    _logger?.Info("[LLM_AI] [DEBUG] BuildGenreMap sample: id={0} genres=[{1}] (avec genres: {2}/{3})",
                        items[0].InternalId.ToString(),
                        string.Join("/", items[0].Genres ?? Array.Empty<string>()),
                        withGenres, items.Length);
            }
            catch (Exception ex)
            {
                _logger?.ErrorException("[LLM_AI] [DEBUG] BuildGenreMap: {0}", ex);
            }
            return map;
        }

        /// <summary>
        /// Renvoie les genres enrichis d'un programme DTO : priorité au dictionnaire
        /// <see cref="BuildGenreMap"/> (genres réels du BaseItem), fallback au champ
        /// <c>p.Genres</c> du DTO (souvent vide car non peuplé par GetPrograms).
        /// </summary>
        private static string[] GenreFor(BaseItemDto p, Dictionary<string, string[]> map)
        {
            if (p?.Id == null) return Array.Empty<string>();
            if (map != null && map.TryGetValue(p.Id, out var g) && g != null)
                return g;
            return p.Genres ?? Array.Empty<string>();
        }

        /// <summary>
        /// Noms normalisés des items d'un type de la bibliothèque, optionnellement
        /// augmenté des series timers et/ou single timers programmés.
        /// (séries : biblio Series + series timers + single timers ;
        /// films : biblio Movie + single timers.)
        /// </summary>
        private HashSet<string> ExcludedNames(string libraryType, bool addSeriesTimers, bool addSingleTimers)
        {
            var set = new HashSet<string>();
            var q = new InternalItemsQuery
            {
                IncludeItemTypes = new[] { libraryType },
                Recursive = true,
                Limit = null,
                EnableTotalRecordCount = false
            };
            foreach (var n in (_library.GetItemList(q) ?? Array.Empty<BaseItem>()).Select(i => i.Name))
                set.Add(Norm(n));

            if (addSeriesTimers)
            {
                var st = _liveTv.GetSeriesTimers(new SeriesTimerQuery())?.Items;
                if (st != null)
                    foreach (var s in st)
                        if (!string.IsNullOrEmpty(s.Name)) set.Add(Norm(s.Name));
            }
            if (addSingleTimers)
            {
                // Single timers programmés : on prend SeriesName (séries) sinon Name (films).
                var tt = _liveTv.GetTimers(new TimerQuery { IsScheduled = true })?.Items;
                if (tt != null)
                    foreach (var t in tt)
                    {
                        var nm = t.ProgramInfo != null
                            ? (!string.IsNullOrEmpty(t.ProgramInfo.SeriesName) ? t.ProgramInfo.SeriesName : t.ProgramInfo.Name)
                            : null;
                        if (!string.IsNullOrEmpty(nm)) set.Add(Norm(nm));
                    }
            }
            return set;
        }

        /// <summary>
        /// Noms normalisés des timers uniquement (series timers + single timers),
        /// sans la bibliothèque — pour le mode <c>new_seasons</c>
        /// (qui n'exclut que les timers).
        /// </summary>
        private HashSet<string> TimerNamesOnly()
        {
            var set = new HashSet<string>();
            var st = _liveTv.GetSeriesTimers(new SeriesTimerQuery())?.Items;
            if (st != null)
                foreach (var s in st)
                    if (!string.IsNullOrEmpty(s.Name)) set.Add(Norm(s.Name));
            var tt = _liveTv.GetTimers(new TimerQuery { IsScheduled = true })?.Items;
            if (tt != null)
                foreach (var t in tt)
                {
                    var nm = t.ProgramInfo != null
                        ? (!string.IsNullOrEmpty(t.ProgramInfo.SeriesName) ? t.ProgramInfo.SeriesName : t.ProgramInfo.Name)
                        : null;
                    if (!string.IsNullOrEmpty(nm)) set.Add(Norm(nm));
                }
            return set;
        }

        /// <summary>
        /// Construit la map « nom de série normalisé → numéros de saisons
        /// possédées » à partir des Season de la bibliothèque
        /// (requête <c>IncludeItemTypes=Season</c>). Sert à détecter les nouvelles saisons.
        /// </summary>
        private Dictionary<string, HashSet<int>> OwnedSeasonsMap()
        {
            var map = new Dictionary<string, HashSet<int>>();
            var q = new InternalItemsQuery
            {
                IncludeItemTypes = new[] { "Season" },
                Recursive = true,
                Limit = null,
                EnableTotalRecordCount = false
            };
            foreach (var b in _library.GetItemList(q) ?? Array.Empty<BaseItem>())
            {
                // GetItemList retourne BaseItem[] : on caste vers le type dérivé
                // Season pour accéder à SeriesName (nom de la série parente).
                var s = b as MediaBrowser.Controller.Entities.TV.Season;
                var seriesName = s != null ? s.SeriesName : null;
                var key = Norm(!string.IsNullOrEmpty(seriesName) ? seriesName : b.Name);
                if (string.IsNullOrEmpty(key)) continue;
                if (!map.TryGetValue(key, out var set)) { set = new HashSet<int>(); map[key] = set; }
                if (b.IndexNumber.HasValue) set.Add(b.IndexNumber.Value);
            }
            return map;
        }

        /// <summary>
        /// Pliage d'accents vers l'ASCII : décomposition Unicode FormD puis
        /// retrait des marques combinantes, donc « é/è/ê » → « e », « ç » → « c »,
        /// « à » → « a »… Les lettres SANS décomposition FormD (ligatures et
        /// traits nordiques/germaniques) sont mappées à la main :
        /// « œ » → « oe », « æ » → « ae », « ø » → « o », « đ » → « d »,
        /// « ł » → « l », « ß » → « ss », « ð » → « d », « þ » → « th ».
        /// Casse et caractères non-alnum préservés tels quels — ce pliage ne
        /// fait QUE la translittération.
        /// </summary>
        /// <remarks>
        /// Indispensable à la comparaison EPG ↔ bibliothèque : l'EPG porte
        /// souvent le titre accentué (« leçons ») et la bibliothèque la variante
        /// non accentuée (« lecons »). Supprimer les diacritiques au lieu de les
        /// translittérer ferait rater l'exclusion d'un film déjà possédé
        /// (cf. <see cref="Norm"/>, <see cref="LlmRunner.NormTitle"/>).
        /// </remarks>
        internal static string FoldAscii(string s)
        {
            if (string.IsNullOrEmpty(s)) return s ?? string.Empty;
            string d;
            try { d = s.Normalize(NormalizationForm.FormD); }
            catch (ArgumentException) { return s; }   // caractère Unicode non mappable : tel quel
            var sb = new StringBuilder(d.Length);
            foreach (var c in d)
            {
                switch (c)
                {
                    // Non décomposables en FormD : translittération à la main.
                    case 'œ': case 'Œ': sb.Append("oe"); continue;
                    case 'æ': case 'Æ': sb.Append("ae"); continue;
                    case 'ø': case 'Ø': sb.Append("o"); continue;
                    case 'đ': case 'Đ': sb.Append("d"); continue;
                    case 'ł': case 'Ł': sb.Append("l"); continue;
                    case 'ß': sb.Append("ss"); continue;
                    case 'ð': case 'Ð': sb.Append("d"); continue;
                    case 'þ': case 'Þ': sb.Append("th"); continue;
                }
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
                sb.Append(c);
            }
            return sb.ToString();
        }

        /// <summary>
        /// Match de recherche ciblée par titre pour <c>epg_series</c>/
        /// <c>epg_movies</c> (paramètre <c>query</c>, v2.20.2) :
        /// containment accents pliés (<see cref="FoldAscii"/>) et casse
        /// ignorée. Le retrait d'article de <see cref="Norm"/> n'est PAS
        /// appliqué — la recherche doit matcher le titre TEL QUEL à l'EPG
        /// (« médecin malgré tout » matche « Médecin malgré tout », mais
        /// pas n'importe quel titre contenant « médecin »).
        /// </summary>
        private static bool MatchesQuery(string title, string query)
        {
            if (string.IsNullOrEmpty(title) || string.IsNullOrEmpty(query)) return false;
            return FoldAscii(title).ToLowerInvariant()
                .Contains(FoldAscii(query).ToLowerInvariant(), StringComparison.Ordinal);
        }

        /// <summary>
        /// Normalise un titre pour la comparaison : pliage d'accents
        /// (<see cref="FoldAscii"/> : « leçons » ≡ « lecons ») + minuscules +
        /// article de tête retiré + tout ce qui n'est pas a-z0-9 retiré.
        /// </summary>
        internal static string Norm(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            var lower = FoldAscii(s).ToLowerInvariant();
            // Retire un article de tête (FR/EN) : « Le suspect », « The Suspect »
            // et « Suspect » → « suspect » (titre localisé EPG vs original
            // biblio/timers, sinon une série possédée ressort en reco).
            // Articles à apostrophe (« l' ») : inutile, l'apostrophe tombe plus bas.
            // \b + \s+ évite d'écorcher « Device », « Dune », « United ».
            lower = s_ArticleRe.Replace(lower, "");
            return Regex.Replace(lower, "[^a-z0-9]", "");
        }

        private static readonly Regex s_ArticleRe = new Regex(
            @"^(?:le|la|les|un|une|des|du|de|the|a|an)\b\s+",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        /// <summary>
        /// Titre d'affichage d'un programme EPG pour les annonces à l'usager
        /// (toasts/cloches d'enregistrement <c>TonightRecordingService</c>,
        /// feedback d'activation <c>ActivateFeedback</c>). Le
        /// <see cref="MediaBrowser.Controller.Entities.BaseItem.Name"/> de
        /// l'entité programme est le titre d'<b>ÉPISODE</b> quand l'EPG en
        /// porte un — la série vit dans <c>SeriesName</c>, la numérotation
        /// dans <see cref="MediaBrowser.Controller.Entities.BaseItem.ParentIndexNumber"/>
        /// (saison) / <see cref="MediaBrowser.Controller.Entities.BaseItem.IndexNumber"/>
        /// (épisode).
        /// <para>Formes : épisode numéroté → « Série — S02E05 « Titre » » ;
        /// titre d'épisode absent/égal à la série → « Série — S02E05 » ;
        /// épisode sans numérotation → « Série — « Titre » » (ou
        /// « Série » si le titre se réduit à elle) ; sans série (film,
        /// magazine) → « Titre ». Jamais vide si <paramref name="name"/>
        /// ou <paramref name="seriesName"/> est non vide.</para>
        /// </summary>
        internal static string ProgramDisplayTitle(string name, string seriesName,
            int? seasonNumber, int? episodeNumber)
        {
            name = (name ?? string.Empty).Trim();
            seriesName = (seriesName ?? string.Empty).Trim();
            if (seriesName.Length == 0)
                return name.Length > 0 ? "« " + name + " »" : string.Empty;
            if (name.Length == 0)
                return "« " + seriesName + " »";

            // Titre d'épisode « égal » à la série (certaines grilles répètent
            // le nom de série en titre d'épisode) : comparaison normalisée,
            // pas de doublon « Série — S01E01 « Série » ». Un titre dégénéré
            // (normalise vide) n'est pas prouvé « différent » → forme courte.
            bool differs = Norm(name).Length > 0
                && !string.Equals(Norm(name), Norm(seriesName), StringComparison.Ordinal);

            if (seasonNumber.HasValue && episodeNumber.HasValue)
            {
                // Convention « S00E00 » du plugin (annotations de stock
                // TonightService) — ToString("00") garde 3 chiffres intacts.
                string se = "S" + seasonNumber.Value.ToString("00", CultureInfo.InvariantCulture)
                         + "E" + episodeNumber.Value.ToString("00", CultureInfo.InvariantCulture);
                return differs ? seriesName + " — " + se + " « " + name + " »"
                               : seriesName + " — " + se;
            }
            return differs ? seriesName + " — « " + name + " »"
                           : "« " + seriesName + " »";
        }

        private static HashSet<string> NormGenreSet(string[] genres)
        {
            var set = new HashSet<string>();
            if (genres != null)
                foreach (var g in genres) set.Add((g ?? "").ToLowerInvariant());
            return set;
        }

        private static bool IsExcludedGenre(string[] genres, HashSet<string> exclude, bool? series = null)
        {
            if (genres == null || exclude.Count == 0) return false;
            // Clés brute + mappée (GenreCleaner) : l'exclusion attrape le genre
            // tel que l'EPG l'émet ET sa forme curatée française.
            return GenreCleanerMap.GenreKeys(genres, series).Overlaps(exclude);
        }

        /// <summary>
        /// Vrai si les genres d'un item (biblio OU EPG) recoupent les genres
        /// demandés : matching par <see cref="GenreCleanerMap.GenreKeys"/>
        /// (clés brute + mappée) — un genre demandé « comédie » matche l'EPG
        /// « Comedy » ET la biblio « Comédie », dans les deux sens. Set vide =
        /// pas de filtre.
        /// </summary>
        private static bool MatchesGenres(string[] itemGenres, HashSet<string> wanted, bool? seriesCtx)
        {
            if (wanted == null || wanted.Count == 0) return true;
            if (itemGenres == null || itemGenres.Length == 0) return false;
            return GenreCleanerMap.GenreKeys(itemGenres, seriesCtx).Overlaps(wanted);
        }

        /// <summary>
        /// Vrai si la classification d'un item (biblio OU EPG) normalisée
        /// (<see cref="ClassificationMap.Normalize"/>) égale la classification
        /// demandée — « 13+ » (demandé) matche « PG-13 »/« TV-14 » (EPG) et
        /// « CA-14A » (biblio réécrite). Vide = pas de filtre.
        /// </summary>
        private static bool MatchesClassification(string officialRating, string wanted)
        {
            if (string.IsNullOrWhiteSpace(wanted)) return true;
            var a = ClassificationMap.Normalize(officialRating);
            var b = ClassificationMap.Normalize(wanted);
            return !string.IsNullOrEmpty(a)
                && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Contexte de type d'un item biblio pour les tables de mapping
        /// GenreCleaner (série/épisode = table séries, film = table films).
        /// NB : Movie est dans le namespace <c>Entities.Movies</c> (pas
        /// <c>Entities</c>), comme Series/Episode dans <c>Entities.TV</c>.
        /// </summary>
        private static bool? LibSeriesCtx(BaseItem i)
        {
            if (i is MediaBrowser.Controller.Entities.TV.Episode
                || i is MediaBrowser.Controller.Entities.TV.Series) return true;
            if (i is MediaBrowser.Controller.Entities.Movies.Movie) return false;
            return null;
        }

        /// <summary>
        /// Contexte de type d'un programme EPG pour les tables de mapping
        /// GenreCleaner (les mappings diffèrent entre films et séries : « Kids »
        /// → « Enfant » côté séries, « Children » → « Familial » côté films).
        /// </summary>
        private static bool? SeriesCtx(BaseItemDto p)
        {
            if (p == null) return null;
            if (p.IsSeries == true) return true;
            if (p.IsMovie == true) return false;
            return null;
        }

        // ------------------------------------------------------------------
        //  Helpers
        // ------------------------------------------------------------------

        /// <summary>Compte les items d'un type via TotalRecordCount (fetch 1).</summary>
        private int Count(string embyType)
        {
            try
            {
                var q = new InternalItemsQuery
                {
                    IncludeItemTypes = new[] { embyType },
                    Recursive = true,
                    Limit = 1,
                    EnableTotalRecordCount = true
                };
                return _library.GetItemsResult(q)?.TotalRecordCount ?? 0;
            }
            catch
            {
                return 0;
            }
        }

        private static BaseItem[] SortItems(BaseItem[] items, string sortBy)
        {
            switch (sortBy)
            {
                case "year":   return items.OrderByDescending(i => i.ProductionYear ?? 0).ToArray();
                case "rating": return items.OrderByDescending(i => i.CommunityRating ?? 0).ToArray();
                case "name":   return items.OrderBy(i => i.SortName ?? i.Name ?? "").ToArray();
                default:       return items.OrderByDescending(i => i.DateCreated).ToArray(); // recent
            }
        }

        /// <summary>Mappe un libellé court du LLM vers un IncludeItemTypes Emby.</summary>
        private static string MapType(string label)
        {
            if (string.IsNullOrEmpty(label)) return "Movie";
            switch (label.ToLowerInvariant())
            {
                case "movie":   return "Movie";
                case "series":  return "Series";
                case "episode": return "Episode";
                case "audio":
                case "song":    return "Audio";
                case "album":   return "MusicAlbum";
                case "book":    return "Book";
                default:        return char.ToUpperInvariant(label[0]) + label.Substring(1);
            }
        }

        private static string TypeLabel(BaseItem item)
        {
            var n = item.GetType().Name;
            return n.ToLowerInvariant();
        }

        private string ImageUrl(long internalId)
        {
            var base_ = EmbyUrl;
            return string.IsNullOrEmpty(base_) ? null : base_.TrimEnd('/') + "/Items/" + internalId + "/Images/Primary";
        }

        private static string Err(string msg) => JsonSerializer.Serialize(new { error = msg }, s_json);

        private static string Truncate(string s, int max) =>
            string.IsNullOrEmpty(s) ? s : (s.Length <= max ? s : s.Substring(0, max) + "…");

        /// <summary>
        /// Conversion d'un horaire EPG en heure locale du serveur, AU MOMENT
        /// de la projection (v1.13.21.1). Emby sert les dates en UTC : brutes
        /// (« Z »), le LLM les prenait pour l'heure locale. Seul l'affichage
        /// change, le filtre de fenêtre est déjà correct.
        /// </summary>
        private static DateTimeOffset? Local(DateTimeOffset? t) => t?.ToLocalTime();

        // --- Lecture optionnelle des arguments JSON -----------------------

        private static string OptString(JsonElement e, string name)
        {
            if (e.ValueKind != JsonValueKind.Object) return null;
            return e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
        }

        // Args LLM : garde ValueKind AVANT TryGetInt32 (il lève sur une
        // chaîne, cf. TmdbLookupTool.IntN) + tolère "20" encodé en chaîne.
        private static int OptInt(JsonElement e, string name, int dflt)
        {
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var p)) return dflt;
            if (p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out var v)) return v;
            if (p.ValueKind == JsonValueKind.String && int.TryParse(p.GetString(), out var vs)) return vs;
            return dflt;
        }

        private static bool OptBool(JsonElement e, string name, bool dflt)
        {
            if (e.ValueKind != JsonValueKind.Object) return dflt;
            if (!e.TryGetProperty(name, out var p)) return dflt;
            if (p.ValueKind == JsonValueKind.True) return true;
            if (p.ValueKind == JsonValueKind.False) return false;
            return dflt;
        }

        /// <summary>
        /// Tri-état : absent/mal formé → null (pas de filtre), true/false →
        /// filtre explicite (contrairement à <see cref="OptBool"/>, qui ne
        /// distingue pas absent de false).
        /// </summary>
        private static bool? OptBoolTri(JsonElement e, string name)
        {
            if (e.ValueKind != JsonValueKind.Object) return null;
            if (!e.TryGetProperty(name, out var p)) return null;
            if (p.ValueKind == JsonValueKind.True) return true;
            if (p.ValueKind == JsonValueKind.False) return false;
            return null;
        }

        // Même garde pour les doubles : TryGetDouble lève sur une valeur non
        // numérique (chaîne LLM incluse) ; "7.5" encodé en chaîne est accepté.
        private static double? OptDouble(JsonElement e, string name)
        {
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var p)) return null;
            if (p.ValueKind == JsonValueKind.Number && p.TryGetDouble(out var v)) return v;
            if (p.ValueKind == JsonValueKind.String && double.TryParse(p.GetString(), out var vs)) return vs;
            return null;
        }

        private static string[] OptStringArray(JsonElement e, string name)
        {
            if (e.ValueKind != JsonValueKind.Object) return null;
            if (!e.TryGetProperty(name, out var p) || p.ValueKind != JsonValueKind.Array) return null;
            return p.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() : null)
                                       .Where(s => !string.IsNullOrEmpty(s)).ToArray();
        }
    }
}