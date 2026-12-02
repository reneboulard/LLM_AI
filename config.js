// Page de configuration LLM_AI — module AMD chargé par le dashboard Emby via
// data-controller="__plugin/LLMAIConfigPageJS". Reçoit `view` (l'élément page)
// et branche load/save sur l'événement de cycle de vie `viewshow`.
// (Un <script> inline dans le HTML injecté par innerHTML n'est jamais exécuté
//  par le dashboard moderne — d'où ce module séparé. Cf. Emby.ComSkipper.)
define(["loading"], function (loading) {
    "use strict";

    // Cache-busting : compare la version du build qui a servi ce JS à celle
    // du serveur (module généré asset_version.js, chargé via require() comme
    // LLMAII18n). Tâche de fond non bloquante : si le JS servi est périmé
    // (cache disque), les entrées de cache HTTP sont réécrites puis la page
    // rechargée — une seule fois par session (voir asset_version_template.js).
    // Toute erreur est silencieuse : la page reste pleinement fonctionnelle.

    // Jeton de bust de cache PAR SESSION navigateur. Emby sert
    // web/ConfigurationPage avec Cache-Control: public, sans max-age ni
    // Last-Modified, et un ETag NON dérivé du contenu (même ETag pour des
    // ressources de contenus différents) : la revalidation peut répondre
    // 304 sur un contenu périmé. Le jeton rend l'URL distincte à chaque
    // session → lecture réseau garantie au moins une fois par session,
    // sans dépendre de l'ETag (v1.13.4.3).
    function bustToken() {
        try {
            var k = sessionStorage.getItem("LLMAI.bust");
            if (!k) {
                k = Date.now().toString(36) + Math.random().toString(36).slice(2, 8);
                sessionStorage.setItem("LLMAI.bust", k);
            }
            return k;
        } catch (e) { return String(Date.now()); }
    }
    function resourceUrl(name) {
        return ApiClient.getUrl("web/ConfigurationPage", { name: name, v: bustToken() });
    }

    (function checkAssetVersion() {
        try {
            var url = resourceUrl("LLMAIAssetVersion");
            require([url], function (av) {
                if (av && typeof av.checkForUpdate === "function") av.checkForUpdate(ApiClient);
            }, function () { /* module absent : silencieux */ });
        } catch (e) { /* require/ApiClient indisponible : silencieux */ }
    })();

    var pluginId = "e7d3dee6-ef19-46a9-985f-06318b682e60";

    // Config chargée depuis le serveur au viewshow. Servira à carry-forward
    // les champs non édités par le formulaire (ex. StrmSecret, auto-généré
    // côté serveur et qu'il ne faut pas écraser lors d'un Enregistrer).
    var loadedCfg = null;

    // Module i18n (FR/EN). Chargé comme ressource plugin via require() sur
    // l'URL « web/ConfigurationPage?name=LLMAII18n » — C'EST LE MÊME mécanisme
    // que celui par lequel le viewmanager charge ce module config.js lui-même
    // (getConfigurationResourceUrl -> require([url])). On n'utilise PAS une
    // dépendance AMD « __plugin/LLMAII18n » : RequireJS ne mappe pas ce
    // préfixe comme id de module (il n'est géré que pour data-controller).
    // `i18n` est renseigné avant toute utilisation de t()/translateView().
    var i18n = null;
    var _i18nPromise = null;
    function i18nReady() {
        if (i18n) return Promise.resolve(i18n);
        if (_i18nPromise) return _i18nPromise;
        var url = resourceUrl("LLMAII18n");
        _i18nPromise = new Promise(function (resolve, reject) {
            require([url], function (mod) { i18n = mod; resolve(mod); }, reject);
        });
        return _i18nPromise;
    }

    // DroppedTitles est stocké côté C# comme un tableau JSON (string).
    // La page de config l'affiche/édite comme un textarea « un titre par ligne » :
    // on convertit array↔texte multiligne au chargement et à la sauvegarde.
    function droppedArrayToText(raw) {
        if (!raw) return "";
        try {
            var arr = JSON.parse(raw);
            if (Array.isArray(arr)) return arr.join("\n");
        } catch (e) { /* valeur corrompue : on affiche le brut */ }
        return raw;
    }

    function droppedTextToArray(text) {
        var lines = (text || "").split(/\r?\n/).map(function (l) { return l.trim(); })
            .filter(function (l) { return l.length > 0; });
        return JSON.stringify(lines);
    }

    // --- Filtres EPG (chaînes / genres / flags opt-in) -----------------------

    function parseJsonArray(raw) {
        if (!raw) return [];
        try {
            var a = JSON.parse(raw);
            if (Array.isArray(a)) return a.filter(function (x) { return typeof x === "string"; });
        } catch (e) { /* corrompu */ }
        return [];
    }

    function arrayToJson(arr) { return JSON.stringify(arr || []); }

    // Rend une boîte de cases à cocher. items = [{value,label}].
    // Structure imposée par emby-checkbox : <label><input is="emby-checkbox">
    // <span class="checkboxLabel"><span class="wlText">…</span></span></label>.
    // Le CSS d'emby-checkbox masque l'<input> natif (z-index -1, transparent)
    // et dessine la case via .checkboxLabel::before/::after — qui n'existent
    // QUE si le <span> est le frère direct de l'input. Sans ce <span>, aucune
    // case ne s'affiche et l'input reste invisible (cf. emby-checkbox.js/css).
    // Le span texte intérieur (.wlText) porte l'ellipsis : le dessin de la
    // case (::before) dépasse volontairement AU-DESSUS de son label
    // (margin-top:-.18em) — un overflow:hidden sur le label ou l'item tranche
    // son bord supérieur.
    function renderChecklist(host, items, selectedSet) {
        if (!host) return;
        if (!items || items.length === 0) {
            host.innerHTML = '<div class="wlEmpty">' + esc(i18n.t("cfg.wl.empty")) + '</div>';
            return;
        }
        var html = items.map(function (it) {
            var v = esc(it.value);
            var l = esc(it.label || it.value);
            var checked = selectedSet && selectedSet[it.value] ? "checked" : "";
            return '<label class="emby-checkbox-label wlItem">'
                + '<input type="checkbox" is="emby-checkbox" '
                + 'class="wlCheck" data-wl-value="' + v + '" ' + checked + ' />'
                + '<span class="checkboxLabel"><span class="wlText">' + l + '</span></span>'
                + '</label>';
        }).join("");
        host.innerHTML = html;
    }

    function collectChecked(host) {
        var checks = host.querySelectorAll(".wlCheck");
        var out = [];
        checks.forEach(function (c) {
            if (c.checked) {
                var v = c.getAttribute("data-wl-value") || "";
                if (v) out.push(v);
            }
        });
        return out;
    }

    function fetchJson(url) {
        return new Promise(function (resolve, reject) {
            ApiClient.ajax({ url: ApiClient.getUrl(url), type: "GET" })
                .then(function (data) { resolve(data); }, function (err) { reject(err); });
        });
    }

    // Flags orthogonaux opt-in (par catégorie séries/films) : on AJOUTE ces
    // types à la fiction. Les catégories series/films ne figurent pas ici —
    // elles sont garanties par l'appel outil (epg_series vs epg_movies).
    // Libellés i18n : résolus dans populateWhitelists (après i18n.init()) ;
    // seules les values brutes ("kids"/"news"/"sports") sont stockées.
    var FLAG_ITEMS = [
        { value: "kids",   key: "cfg.flag.kids" },
        { value: "news",    key: "cfg.flag.news" },
        { value: "sports", key: "cfg.flag.sports" }
    ];

    function toSet(arr) {
        var s = {};
        (arr || []).forEach(function (v) { if (v) s[v] = true; });
        return s;
    }

    // Peuple les filtres : flags opt-in par catégorie (fixes) + chaînes et genres (fetch API).
    function populateWhitelists(cfg, view) {
        var chSet = toSet(parseJsonArray(cfg.ChannelWhitelist));
        var geSet = toSet(parseJsonArray(cfg.GenreWhitelist));
        var seSet = toSet(parseJsonArray(cfg.SeriesFlags).map(function (v) { return (v || "").toLowerCase(); }));
        var moSet = toSet(parseJsonArray(cfg.MovieFlags).map(function (v) { return (v || "").toLowerCase(); }));

        var flagItems = FLAG_ITEMS.map(function (f) { return { value: f.value, label: i18n.t(f.key) }; });
        renderChecklist(view.querySelector("#wlSeriesFlags"), flagItems, seSet);
        renderChecklist(view.querySelector("#wlMovieFlags"), flagItems, moSet);

        // Chaînes vivantes (LiveTv/Channels).
        // dataType:"json" est OBLIGATOIRE : sans lui, ApiClient.fetch renvoie
        // l'objet Response brut (pas de .json()) et data.Items est undefined.
        ApiClient.ajax({ url: ApiClient.getUrl("LiveTv/Channels", { EnableImages: false }), type: "GET", dataType: "json" })
            .then(function (data) {
                var items = (data && data.Items ? data.Items : [])
                    .map(function (c) { return c.Name; })
                    .filter(function (n) { return !!n; })
                    .sort(function (a, b) { return a.localeCompare(b); })
                    .map(function (n) { return { value: n, label: n }; });
                renderChecklist(view.querySelector("#wlChannels"), items, chSet);
            }, function () {
                renderChecklist(view.querySelector("#wlChannels"), [], null);
            });

        // Genres EPG (depuis les programmes LiveTv). On PEUPLE DEPUIS L'EPG —
        // pas l'endpoint /Genres de la bibliothèque — car le filtre C#
        // (GetEmbyInfoTool) s'applique aux genres des programmes EPG (p.Genres).
        // On scanne les programmes et on collecte les genres distincts.
        // NB: l'endpoint REST n'inclut Genres QUE si Fields=Genres est demandé
        // (l'outil C# in-process lit le DTO directement, sans cette contrainte).
        // Pas de fenêtre de temps : on veut juste le vocabulaire des genres.
        ApiClient.ajax({ url: ApiClient.getUrl("LiveTv/Programs", {
            UserId: ApiClient.getCurrentUserId(),
            Fields: "Genres",
            EnableImages: false,
            ImageTypeLimit: 0,
            EnableUserData: false,
            EnableTotalRecordCount: false,
            SortBy: "StartDate",
            Limit: 1000
        }), type: "GET", dataType: "json" })
            .then(function (data) {
                var seen = {};
                var list = [];
                (data && data.Items ? data.Items : []).forEach(function (p) {
                    (p && p.Genres ? p.Genres : []).forEach(function (g) {
                        if (g && !seen[g]) { seen[g] = true; list.push(g); }
                    });
                });
                list.sort(function (a, b) { return a.localeCompare(b); });
                var items = list.map(function (n) { return { value: n, label: n }; });
                renderChecklist(view.querySelector("#wlGenres"), items, geSet);
            }, function () {
                renderChecklist(view.querySelector("#wlGenres"), [], null);
            });
    }

    // ----------------------------------------------------------------
    //  Gestion bibliothèque (v2.16.1) — sélecteur de médiathèques exclues.
    //  Même pattern que populateWhitelists/collectChecked : le rendu vit au
    //  scope module, rempli depuis la config + la liste live de l'endpoint,
    //  et collect() relit les cases au moment de la sauvegarde.
    // ----------------------------------------------------------------

    // Rend le sélecteur « Médiathèques évaluées » : liste live
    // (GET /Plugins/LLMAI/LibReviewLibraries), cases cochées selon
    // LibReviewExcludedLibraries (JSON d'ItemId). Les exclusions AUTO
    // (type non vidéo, .strm, racine DVR) sont cochées ET désactivées :
    // elles ne sont jamais stockées en config (recalculées à chaque run).
    function populateLibReviewLibraries(cfg, view) {
        var host = view.querySelector("#librevLibsList");
        if (!host) return;
        var manual = toSet(parseJsonArray(cfg && cfg.LibReviewExcludedLibraries));
        ApiClient.ajax({
            url: ApiClient.getUrl("Plugins/LLMAI/LibReviewLibraries"),
            type: "GET"
        }).then(function (r) { return r.json(); }).then(function (data) {
            var libs = (data && data.Libraries) || [];
            if (!libs.length) {
                host.innerHTML = '<div class="wlEmpty">' + esc(i18n.t("cfg.libreview.libs.empty")) + '</div>';
                return;
            }
            var html = libs.map(function (lib) {
                var v = esc(lib.ItemId || "");
                var auto = !!lib.ExcludedAuto;
                var typeTag = lib.Type ? " [" + lib.Type + "]" : " [mixte]";
                var label = esc((lib.Name || lib.ItemId) + typeTag);
                if (auto) label += ' — <span class="wlText">' +
                    esc(i18n.t("cfg.libreview.libs.auto." + (lib.AutoReasonCode || "type"))) + '</span>';
                return '<label class="emby-checkbox-label wlItem' + (auto ? ' librevLibAuto' : '') + '">' +
                    '<input type="checkbox" is="emby-checkbox" class="librevLibCheck" ' +
                    'data-lib-item-id="' + v + '" ' +
                    (auto || manual[lib.ItemId] ? "checked" : "") + ' ' +
                    (auto ? "disabled" : "") + ' />' +
                    '<span class="checkboxLabel"><span class="wlText">' + label + '</span></span>' +
                    '</label>';
            }).join("");
            host.innerHTML = html;
        }, function () {
            host.innerHTML = '<div class="wlEmpty">' + esc(i18n.t("cfg.libreview.libs.err")) + '</div>';
        });
    }

    // ItemIds des médiathèques cochées MANUELLEMENT (les cases auto,
    // disabled, ne sont jamais sérialisées — recalcul serveur à chaque run).
    function collectLibReviewLibraries(view) {
        var host = view.querySelector("#librevLibsList");
        var out = [];
        if (!host) return out;
        host.querySelectorAll(".librevLibCheck").forEach(function (c) {
            if (!c.checked || c.disabled) return;
            var v = c.getAttribute("data-lib-item-id") || "";
            if (v) out.push(v);
        });
        return out;
    }

    // ----------------------------------------------------------------
    //  Backends LLM (repli par priorité)
    // ----------------------------------------------------------------

    function nextPriority(list) {
        // Prochaine priorité suggérée pour un nouveau backend = max+1, ou 1.
        var max = 0;
        (list || []).forEach(function (b) {
            var p = parseInt(b && b.Priority, 10);
            if (!isNaN(p) && p > max) max = p;
        });
        return max + 1;
    }

    function seedBackends(cfg) {
        // Depuis LlmBackends ; repli legacy si la liste est vide mais qu'un
        // LlmUrl est présent (migration d'une vieille config).
        if (cfg.LlmBackends && cfg.LlmBackends.length > 0) return cfg.LlmBackends;
        if (cfg.LlmUrl) {
            return [{ Provider: "ollama_local", Url: cfg.LlmUrl, Model: cfg.ModelName || "", Enabled: true, Priority: 1 }];
        }
        // Rien configuré : on pré-remplit un backend local pour guider.
        return [{ Provider: "ollama_local", Url: "", Model: "", Enabled: true, Priority: 1 }];
    }

    function esc(s) {
        return String(s == null ? "" : s)
            .replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;")
            .replace(/"/g, "&quot;");
    }

    // Mini-rendu Markdown -> HTML sûr pour le rapport d'audit. On échappe
    // d'abord tout le texte, puis on convertit les constructions supportées
    // (titres #/##/###, listes -/*, gras **…**, `code` inline, paragraphes,
    // lignes de code séparées). Pas de dépendance externe ; volontairement
    // minimal — le rapport est produit par notre propre agent.
    function renderMarkdown(md) {
        var lines = String(md == null ? "" : md).replace(/\r\n?/g, "\n").split("\n");
        var out = [];
        var inUl = false;
        var para = [];
        function flushPara() {
            if (para.length) {
                out.push("<p>" + para.join(" ") + "</p>");
                para = [];
            }
        }
        function closeUl() {
            if (inUl) { out.push("</ul>"); inUl = false; }
        }
        function inline(s) {
            // inline : **bold** et `code` (après escape global déjà fait sur
            // la ligne entière, on ne réintroduit aucun balisage utilisateur).
            var h = esc(s);
            h = h.replace(/\*\*([^*]+)\*\*/g, "<strong>$1</strong>");
            h = h.replace(/`([^`]+)`/g, "<code>$1</code>");
            return h;
        }
        for (var i = 0; i < lines.length; i++) {
            var raw = lines[i];
            var line = raw.replace(/^\s+|\s+$/g, "");
            if (!line) { flushPara(); closeUl(); continue; }
            var h = /^(#{1,3})\s+(.*)$/.exec(line);
            if (h) { flushPara(); closeUl(); var lvl = h[1].length; out.push("<h" + lvl + ">" + inline(h[2]) + "</h" + lvl + ">"); continue; }
            if (/^[-*]\s+/.test(line)) { flushPara(); if (!inUl) { out.push("<ul>"); inUl = true; } out.push("<li>" + inline(line.replace(/^[-*]\s+/, "")) + "</li>"); continue; }
            // Citation > ou ligne « tableau » (|…|) : rendue en monospace brut.
            if (/^>|^\|/.test(line)) { flushPara(); closeUl(); out.push("<p><code>" + esc(line) + "</code></p>"); continue; }
            para.push(inline(line));
        }
        flushPara();
        closeUl();
        return out.join("\n");
    }

    var PROVIDER_DEFAULTS = {
        "ollama_local": { url: "http://localhost:11434", model: "gemma4:26b" },
        "ollama_cloud": { url: "https://ollama.com",         model: "gemma4:31b" },
        "gemini":       { url: "",                           model: "gemini-2.5-flash" },
        "openai_compat": { url: "http://localhost:1234",     model: "" }
    };

    function providerOptions(selected) {
        var opts = [
            { v: "ollama_local", l: i18n.t("cfg.backend.provider.local") },
            { v: "ollama_cloud", l: i18n.t("cfg.backend.provider.cloud") },
            { v: "gemini",       l: i18n.t("cfg.backend.provider.gemini") },
            { v: "openai_compat", l: i18n.t("cfg.backend.provider.openai") }
        ];
        return opts.map(function (o) {
            var sel = o.v === selected ? "selected" : "";
            return '<option value="' + o.v + '" ' + sel + '>' + o.l + '</option>';
        }).join("");
    }

    function backendRowHtml(b, index) {
        var provider = (b && b.Provider) || "ollama_local";
        var url = esc(b && b.Url);
        var model = esc(b && b.Model);
        var apiKey = esc(b && b.ApiKey);
        var prio = parseInt(b && b.Priority, 10);
        if (isNaN(prio)) prio = "";
        var enabled = b && b.Enabled !== false; // true par défaut
        var checked = enabled ? "checked" : "";
        return ''
            + '<div class="llmBackendRow" data-backend>'
            +   '<div class="backendHeader">'
            +     '<span>' + i18n.t("cfg.backend.num", (index + 1)) + '</span>'
            +     '<span class="backendActions">'
            +       '<button is="emby-button" type="button" class="btnTestBackend" title="' + esc(i18n.t("cfg.backend.test.title")) + '">' + i18n.t("cfg.backend.test") + '</button>'
            +       '<button is="emby-button" type="button" class="btnRemoveBackend">' + i18n.t("cfg.backend.remove") + '</button>'
            +     '</span>'
            +   '</div>'
            +   '<div class="backendTestResult"></div>'
            +   '<div class="backendFields">'
            +     '<div class="inputContainer providerField">'
            +       '<select is="emby-select" class="beProvider" label="' + esc(i18n.t("cfg.backend.provider.label")) + '">'
            +         providerOptions(provider)
            +       '</select>'
            +     '</div>'
            +     '<div class="inputContainer">'
            +       '<input is="emby-input" type="text" class="beUrl" '
            +             'label="' + esc(i18n.t("cfg.backend.url.label")) + '" placeholder="http://localhost:11434" value="' + url + '" />'
            +     '</div>'
            +     '<div class="inputContainer">'
            +       '<input is="emby-input" type="text" class="beModel" '
            +             'label="' + esc(i18n.t("cfg.backend.model.label")) + '" placeholder="gemma4:26b" value="' + model + '" />'
            +     '</div>'
            +     '<div class="inputContainer beKeyField"' + (provider === "openai_compat" ? '' : ' hidden') + '>'
            +       '<input is="emby-input" type="password" class="beApiKey" autocomplete="off" '
            +             'label="' + esc(i18n.t("cfg.backend.apikey.label")) + '" value="' + apiKey + '" />'
            +     '</div>'
            +     '<div class="inputContainer priorityField">'
            +       '<input is="emby-input" type="number" class="bePriority" '
            +             'label="' + esc(i18n.t("cfg.backend.prio.label")) + '" min="1" value="' + prio + '" />'
            +     '</div>'
            +     '<label class="enabledField">'
            +       '<input type="checkbox" class="beEnabled" ' + checked + ' /> ' + esc(i18n.t("cfg.backend.enabled"))
            +     '</label>'
            +   '</div>'
            + '</div>';
    }

    function renderBackends(list, view) {
        var host = view.querySelector("#llmBackends");
        if (!host) return;
        var arr = list || [];
        var html = arr.map(function (b, i) { return backendRowHtml(b, i); }).join("");
        host.innerHTML = html;
    }

    function collectBackends(view) {
        var rows = view.querySelectorAll("#llmBackends .llmBackendRow");
        var out = [];
        rows.forEach(function (row) {
            var provider = (row.querySelector(".beProvider") || {}).value || "ollama_local";
            var url = (row.querySelector(".beUrl") || {}).value || "";
            var model = (row.querySelector(".beModel") || {}).value || "";
            var prioRaw = (row.querySelector(".bePriority") || {}).value;
            var prio = parseInt(prioRaw, 10);
            if (isNaN(prio) || prio < 1) prio = 1;
            var enabled = !!(row.querySelector(".beEnabled") || {}).checked;
            var apiKey = (row.querySelector(".beApiKey") || {}).value || "";
            // Serveurs locaux (ollama_local, openai_compat) : URL exigée ;
            // cloud/gemini l'acceptent vide (défaut appliqué côté serveur).
            var needsUrl = provider === "ollama_local" || provider === "openai_compat";
            if (needsUrl && url.trim() === "") return;
            if (!needsUrl && url.trim() === "" && model.trim() === "") return;
            out.push({
                Provider: provider,
                Url: url.trim(),
                Model: model.trim(),
                ApiKey: provider === "openai_compat" ? apiKey.trim() : "",
                Enabled: enabled,
                Priority: prio
            });
        });
        return out;
    }

    // ----------------------------------------------------------------
    //  Câblage unique (v1.15.0.4)
    // ----------------------------------------------------------------

    // Le ViewManager du dashboard CACHE les vues : chaque retour sur la page
    // re-tire « viewshow » sur le MÊME élément DOM (tryRestoreView). Tout le
    // câblage vivant dans le handler viewshow, chaque ré-affichage ajoutait
    // Le ViewManager du dashboard cache les vues : chaque retour sur la page
    // ré-exécute le handler `viewshow` sur le même élément DOM.
    // Sans la garde `once()`, chaque ré-affichage ajouterait
    // un listener de plus par élément (confirmations et POST ×N à chaque
    // sauvegarde ou clic de bouton). `once()` branche UN listener par
    // élément+événement pour la durée de vie de l'élément (WeakMap : zéro
    // fuite, un dialogue recréé repart propre).
    //
    // Les chargements (données, états) restent exécutés à chaque `viewshow`
    // pour que la vue soit fraîche. Seul le branchement d'événements
    // devient unique.
    var onceMap = new WeakMap();
    function once(el, ev, fn) {
        if (!el) return;
        var evs = onceMap.get(el);
        if (!evs) { evs = {}; onceMap.set(el, evs); }
        if (evs[ev]) return;
        evs[ev] = true;
        el.addEventListener(ev, fn);
    }

    // Pré-remplit l'URL et le modèle par défaut quand l'utilisateur change de
    // provider sur une ligne vide (pour guider la saisie des 3 choix).
    function wireProviderChange(host) {
        once(host, "change", function (e) {
            var sel = e.target.closest ? e.target.closest(".beProvider") : null;
            if (!sel) return;
            var row = e.target.closest ? e.target.closest(".llmBackendRow") : null;
            if (!row) return;
            var d = PROVIDER_DEFAULTS[sel.value] || PROVIDER_DEFAULTS["ollama_local"];
            var urlInput = row.querySelector(".beUrl");
            var modelInput = row.querySelector(".beModel");
            if (urlInput && urlInput.value.trim() === "") urlInput.value = d.url;
            if (modelInput && modelInput.value.trim() === "") modelInput.value = d.model;
            var keyField = row.querySelector(".beKeyField");
            if (keyField) keyField.hidden = sel.value !== "openai_compat";
        });
    }

    // Test d'un backend : POST /Plugins/LLMAI/TestLlm avec les valeurs
    // ÉDITÉES de la ligne (testable avant enregistrement — les clés globales
    // ne sont pas postées, le serveur les relit depuis la config enregistrée ;
    // seule la clé propre à la ligne openai_compat part avec la requête).
    // Résultat inline sous l'en-tête de la ligne : OK + latence ou échec.
    function testBackend(row, btn) {
        var provider = ((row.querySelector(".beProvider") || {}).value) || "ollama_local";
        var url = ((row.querySelector(".beUrl") || {}).value) || "";
        var model = ((row.querySelector(".beModel") || {}).value) || "";
        var apiKey = provider === "openai_compat" ? (((row.querySelector(".beApiKey") || {}).value) || "") : "";
        var resultEl = row.querySelector(".backendTestResult");

        btn.disabled = true;
        var prevLabel = btn.textContent;
        btn.textContent = i18n.t("cfg.backend.testing");
        if (resultEl) resultEl.textContent = i18n.t("cfg.backend.testing");

        ApiClient.ajax({
            url: ApiClient.getUrl("Plugins/LLMAI/TestLlm"),
            type: "POST",
            data: JSON.stringify({ Provider: provider, Url: url, Model: model, ApiKey: apiKey }),
            contentType: "application/json",
            dataType: "json"
        }).then(function (data) {
            btn.disabled = false;
            btn.textContent = prevLabel;
            data = data || {};
            if (!resultEl) return;
            resultEl.textContent = data.Ok
                ? i18n.t("cfg.backend.test.ok", data.Ms || 0, (data.Reply || "").trim())
                : i18n.t("cfg.backend.test.fail", data.Error || "?");
        }, function (err) {
            btn.disabled = false;
            btn.textContent = prevLabel;
            if (resultEl) {
                resultEl.textContent = i18n.t("cfg.backend.test.fail",
                    (err && err.statusText ? err.statusText : err));
            }
        });
    }

    // Tests de connexion TMDB / TVDB / SearXNG : même modèle que le test
    // d'un serveur LLM — POST du service correspondant, résultat inline
    // sous le champ (OK + latence et résumé, ou l'erreur exacte). Les clés
    // ne sont pas postées : le serveur teste la clé ENREGISTRÉE ; seule
    // l'URL SearXNG part telle qu'éditée (testable avant enregistrement).
    function testExternalService(btn, resultEl, endpoint, payload) {
        btn.disabled = true;
        var prevLabel = btn.textContent;
        btn.textContent = i18n.t("cfg.backend.testing");
        if (resultEl) {
            resultEl.style.display = "block";
            resultEl.textContent = i18n.t("cfg.backend.testing");
        }

        ApiClient.ajax({
            url: ApiClient.getUrl(endpoint),
            type: "POST",
            data: JSON.stringify(payload || {}),
            contentType: "application/json",
            dataType: "json"
        }).then(function (data) {
            btn.disabled = false;
            btn.textContent = prevLabel;
            data = data || {};
            if (!resultEl) return;
            resultEl.textContent = data.Ok
                ? i18n.t("cfg.backend.test.ok", data.Ms || 0, (data.Reply || "").trim())
                : i18n.t("cfg.backend.test.fail", data.Error || "?");
        }, function (err) {
            btn.disabled = false;
            btn.textContent = prevLabel;
            if (resultEl) {
                resultEl.textContent = i18n.t("cfg.backend.test.fail",
                    (err && err.statusText ? err.statusText : err));
            }
        });
    }

    // Test des sources new_releases : POST /Plugins/LLMAI/TestNewReleaseSources
    // avec le CONTENU ÉDITÉ du champ (testable avant enregistrement — aucune
    // écriture de config, aucun impact sur le cache 24h du run). Une ligne
    // par résultat : OK + décompte + aperçu, 0 item (ligne inadaptée), ou
    // l'erreur exacte. Les aperçus viennent du web : TEXTCONTENT uniquement.
    // NB : fonction module-scope comme les autres helpers ci-dessus — `view`
    // est passé explicitement par le caller (pas dans cette portée).
    function testNewReleaseSources(view, btn, resultEl) {
        var text = (view.querySelector("#txtNewReleaseSources") || {}).value || "";

        btn.disabled = true;
        var prevLabel = btn.textContent;
        btn.textContent = i18n.t("cfg.newreleases.testing");
        if (resultEl) {
            resultEl.style.display = "block";
            resultEl.textContent = i18n.t("cfg.newreleases.testing");
        }

        ApiClient.ajax({
            url: ApiClient.getUrl("Plugins/LLMAI/TestNewReleaseSources"),
            type: "POST",
            data: JSON.stringify({ Sources: text }),
            contentType: "application/json",
            dataType: "json"
        }).then(function (data) {
            btn.disabled = false;
            btn.textContent = prevLabel;
            data = data || {};
            if (!resultEl) return;
            if (data.Error) {
                resultEl.textContent = i18n.t("cfg.newreleases.test.fail", data.Error);
                return;
            }
            var lines = (data.Results || []).map(function (r) {
                if (r.Error) return i18n.t("cfg.newreleases.test.line_err", r.Source || "?", r.Error || "?");
                if (!r.Count) return i18n.t("cfg.newreleases.test.line_zero", r.Source || "?", r.Mode || "?");
                var samples = (r.Samples || []).filter(function (s) { return s; })
                    .map(function (s) { return "« " + s + " »"; }).join(", ");
                return i18n.t("cfg.newreleases.test.line_ok",
                    r.Source || "?", r.Mode || "?", r.Count, samples ? " — " + samples : "");
            });
            if (data.Note) lines.push(data.Note);
            resultEl.textContent = lines.join("\n");
        }, function (err) {
            btn.disabled = false;
            btn.textContent = prevLabel;
            if (resultEl) {
                resultEl.textContent = i18n.t("cfg.newreleases.test.fail",
                    (err && err.statusText ? err.statusText : err));
            }
        });
    }

    // ----------------------------------------------------------------
    //  Bouton « Réinitialiser » des prompts/directives
    // ----------------------------------------------------------------

    // Prompts par défaut (langue configurée) — GET /Plugins/LLMAI/DefaultPrompts.
    // PAS de cache : le tableau de bord Emby est une SPA — config.js survit aux
    // redémarrages du serveur (déploiement d'une nouvelle version), et une
    // réponse mise en cache servirait l'ANCIEN prompt après un déploy au lieu
    // du nouveau. Le fetch n'a lieu qu'au clic : coût négligeable.
    function fetchDefaultPrompts() {
        return ApiClient.ajax({
            url: ApiClient.getUrl("Plugins/LLMAI/DefaultPrompts"),
            type: "GET",
            dataType: "json"
        });
    }

    function wireResetPromptButtons(view) {
        view.querySelectorAll(".btnResetPrompt").forEach(function (btn) {
            once(btn, "click", function () {
                var targetId = btn.getAttribute("data-reset-target") || "";
                var key = btn.getAttribute("data-default-key") || "";
                if (!targetId || !key) return;
                var target = view.querySelector("#" + targetId);
                if (!target) return;
                fetchDefaultPrompts().then(function (d) {
                    if (!d || d.Error) {
                        if (typeof Dashboard !== "undefined" && Dashboard.alert) {
                            Dashboard.alert(i18n.t("cfg.reset.error", (d && d.Error) || "?"));
                        }
                        return;
                    }
                    // Remplit le textarea (non enregistré tant que l'admin
                    // n'a pas cliqué « Enregistrer »).
                    target.value = d[key] != null ? d[key] : "";
                    // Aperçu de planification : la tête de planification
                    // vient de changer — resynchroniser le libellé dérivé.
                    updateSchedPreview(view, target);
                }, function (err) {
                    if (typeof Dashboard !== "undefined" && Dashboard.alert) {
                        Dashboard.alert(i18n.t("cfg.reset.error",
                            (err && err.statusText ? err.statusText : err)));
                    }
                });
            });
        });
    }

    // ----------------------------------------------------------------
    //  Fiche mémoire réflexive — consultation + édition admin
    // ----------------------------------------------------------------

    // GET /Plugins/LLMAI/MemoryCard : version, date, texte de la fiche
    // courante (version 0 = pas encore rédigée). Best-effort : échec →
    // message discret, jamais bloquant pour le reste de la page.
    function loadMemoryCardCard(view) {
        var txt = view.querySelector("#txtMemoryCard");
        var meta = view.querySelector("#lblMemoryCardMeta");
        if (!txt) return;
        ApiClient.ajax({
            url: ApiClient.getUrl("Plugins/LLMAI/MemoryCard"),
            type: "GET",
            dataType: "json"
        }).then(function (data) {
            data = data || {};
            if (data.Error) return; // non-admin (ne devrait pas arriver ici)
            txt.value = data.Text || "";
            txt.disabled = false;
            if (meta) {
                meta.textContent = data.Version > 0
                    ? i18n.t("cfg.memory.cardview.meta", data.Version, data.Updated || "?", data.HistoryCount || 0)
                    : i18n.t("cfg.memory.cardview.empty");
            }
        }, function (err) {
            txt.disabled = true;
            if (meta) {
                meta.textContent = i18n.t("cfg.memory.cardview.error",
                    (err && err.statusText ? err.statusText : "?"));
            }
        });
    }

    // POST /Plugins/LLMAI/MemoryCard : enregistre le texte édité par
    // l'admin (version et historique inchangés côté serveur).
    function wireSaveMemoryCardButton(view) {
        var btn = view.querySelector("#btnSaveMemoryCard");
        if (!btn) return;
        once(btn, "click", function () {
            var txt = view.querySelector("#txtMemoryCard");
            var saved = view.querySelector("#lblMemoryCardSaved");
            if (!txt) return;
            btn.disabled = true;
            var prevLabel = btn.textContent;
            btn.textContent = i18n.t("cfg.memory.cardview.saving");
            ApiClient.ajax({
                url: ApiClient.getUrl("Plugins/LLMAI/MemoryCard"),
                type: "POST",
                data: JSON.stringify({ Text: txt.value || "" }),
                contentType: "application/json",
                dataType: "json"
            }).then(function (data) {
                btn.disabled = false;
                btn.textContent = prevLabel;
                data = data || {};
                if (saved) saved.textContent = data.Error
                    ? i18n.t("cfg.memory.cardview.savefail", data.Error)
                    : i18n.t("cfg.memory.cardview.saved");
            }, function (err) {
                btn.disabled = false;
                btn.textContent = prevLabel;
                if (saved) {
                    saved.textContent = i18n.t("cfg.memory.cardview.savefail",
                        (err && err.statusText ? err.statusText : "?"));
                }
            });
        });
    }

    // ----------------------------------------------------------------
    //  État localStorage (préférence du navigateur admin). Peut jeter selon
    //  le contexte — tout accès est gardé.
    // ----------------------------------------------------------------

    function lsGet(key) {
        try { return window.localStorage.getItem(key); } catch (e) { return null; }
    }
    function lsSet(key, value) {
        try { window.localStorage.setItem(key, value); } catch (e) { /* silencieux */ }
    }

    // ----------------------------------------------------------------
    //  Onglets de navigation
    // ----------------------------------------------------------------

    // Regroupement fixe des h3.sectionTitle en onglets. Chaque entrée :
    // id du panneau, clé i18n du libellé de l'onglet, clés data-i18n des h3
    // du groupe. Un h3 hors de tout groupe reste rattaché au groupe courant.
    var TAB_GROUPS = [
        { id: "tab-llm",     i18n: "cfg.tab.llm",     heads: ["cfg.backends.h", "cfg.apikeys.h", "cfg.prompts.h", "cfg.logzone.h"] },
        { id: "tab-guide",   i18n: "cfg.tab.guide",   heads: ["cfg.filters.h", "cfg.autorec.h", "cfg.display.h", "cfg.feedback.h"] },
        { id: "tab-tonight", i18n: "cfg.tab.tonight", heads: ["cfg.tonight.h", "cfg.tonight.out.h", "cfg.tonight.ctx.h", "cfg.tonight.engine.h", "cfg.tonight.binge.h"] },
        { id: "tab-media",   i18n: "cfg.tab.media",   heads: ["cfg.notifs.h", "cfg.strmlib.h", "cfg.orphan.h", "cfg.crosskind.h"] },
        { id: "tab-memory",  i18n: "cfg.tab.memory",  heads: ["cfg.memory.h", "cfg.memory.rec.h", "cfg.memory.card.h", "cfg.i18n.h"] },
        { id: "tab-chat",    i18n: "cfg.tab.chat",    heads: ["cfg.chat.h", "cfg.chat.mem.h", "cfg.chat.act.h", "cfg.chat.prm.h", "cfg.chat.ext.h", "cfg.chat.voice.h"] },
        // Onglet OUTIL (v2.9.0) : panneau préexistant HORS du <form>
        // (pas un réglage). `tool: true` = makeTabs ne le déplace pas, il
        // le référencie tel quel ; au premier affichage, config.js charge
        // le module AMD LLMAIChatPageJS (lazy) et appelle init(panneau) ;
        // le pied sticky « Enregistrer » est masqué sur cet onglet.
        { id: "tab-chatlive", i18n: "cfg.tab.chatlive", tool: true },
        { id: "tab-audit",   i18n: "cfg.tab.audit",   heads: ["cfg.audit.h", "cfg.audit.act.h", "cfg.audit.prm.h", "cfg.audit.run.h"] },
        { id: "tab-libreview", i18n: "cfg.tab.libreview", heads: ["cfg.libreview.h", "cfg.libreview.prm.h", "cfg.libreview.eval.h", "cfg.libreview.run.h"] }
    ];
    var TAB_KEY = "llmai.cfg.tab"; // onglet actif persisté (préférence navigateur admin)
    // Onglets outils : le pied « Enregistrer » n'a pas de sens (pas de
    // champ de formulaire dans le panneau) — masqué quand l'un est actif.
    var TOOL_TABS = { "tab-chatlive": true };

    // Assemble la navigation par onglets : une <nav class="tab-nav"> est
    // placée à #tabNavAnchor, chaque groupe de h3+champs est déplacé dans un
    // div.tab-pane. Le .footer-actions (bouton « Enregistrer ») reste hors
    // des panneaux : toujours visible (sticky). UN SEUL <form> : les
    // panneaux inactifs restent dans le DOM (display:none), leurs champs
    // sont tous soumis et tous les querySelector("#id") existants continuent
    // de fonctionner. Idempotent (viewshow multiple).
    function makeTabs(view) {
        var container = view.querySelector(".verticalSection");
        if (!container) return;
        if (view._llmaiTabs) return; // déjà assemblé

        var saveDiv = container.querySelector(".footer-actions");
        var anchor = view.querySelector("#tabNavAnchor");

        function groupOf(h) {
            var key = h.getAttribute("data-i18n") || "";
            for (var i = 0; i < TAB_GROUPS.length; i++) {
                // Entrées "tool" (v2.9.0) : pas de heads — le panneau
                // existe déjà hors du form, aucun h3 ne les vise.
                if (!TAB_GROUPS[i].heads) continue;
                if (TAB_GROUPS[i].heads.indexOf(key) !== -1) return TAB_GROUPS[i];
            }
            return null; // sous-section : rattachée au groupe courant
        }

        // Découpe le contenu plat de .verticalSection en panneaux, un par
        // groupe rencontré (le h3 du groupe reste en tête de son panneau).
        var paneByGroup = {};
        var current = null;
        var nodes = [];
        function flush() {
            if (current && nodes.length) {
                var pane = paneByGroup[current.id];
                if (!pane) {
                    pane = document.createElement("div");
                    pane.className = "tab-pane";
                    pane.id = current.id;
                    pane.setAttribute("role", "tabpanel");
                    paneByGroup[current.id] = pane;
                }
                nodes.forEach(function (n) { pane.appendChild(n); });
            }
            nodes = [];
        }
        var child = container.firstChild;
        while (child) {
            var next = child.nextSibling;
            if (child === saveDiv || child === anchor) { child = next; continue; } // hors des panneaux
            if (child.nodeType === 1 && child.tagName === "H3" && child.classList.contains("sectionTitle")) {
                var g = groupOf(child);
                if (g) { flush(); current = g; }
                // h3 sans groupe connu : reste dans le groupe courant
            }
            nodes.push(child);
            child = next;
        }
        flush();

        // Barre d'onglets + boutons (roving tabindex, flèches clavier).
        // Onglets outils (tool: true) : le panneau existe déjà hors du
        // .verticalSection (hors du <form>, dans .content-primary) — on le
        // référencie depuis la vue, on ne le déplace PAS (sinon il
        // retomberait dans le form et ses champs seraient soumis).
        TAB_GROUPS.forEach(function (g) {
            if (g.tool && !paneByGroup[g.id]) {
                var existing = view.querySelector("#" + g.id);
                if (existing) paneByGroup[g.id] = existing;
            }
        });

        var nav = document.createElement("nav");
        nav.className = "tab-nav";
        nav.setAttribute("role", "tablist");
        nav.setAttribute("aria-label", i18n.t("cfg.tab.nav.aria"));
        var buttons = [];
        TAB_GROUPS.forEach(function (g, gi) {
            var pane = paneByGroup[g.id];
            if (!pane) return;
            var b = document.createElement("button");
            b.type = "button";
            b.className = "tab-button";
            b.id = "tabbtn-" + g.id;
            b.setAttribute("role", "tab");
            b.setAttribute("data-tab", g.id);
            b.setAttribute("aria-controls", g.id);
            b.setAttribute("aria-selected", "false");
            b.tabIndex = -1;
            b.textContent = i18n.t(g.i18n);
            // Titres courts (une seule ligne) : l'infobulle donne le nom complet quand elle existe.
            var tip = i18n.t(g.i18n + ".tip");
            if (tip && tip !== g.i18n + ".tip") b.title = tip;
            var badge = document.createElement("span");
            badge.className = "tab-badge";
            badge.textContent = "●";
            b.appendChild(badge);
            b.addEventListener("click", function () {
                activate(g.id);
                // Onglet outil : on remonte le panneau sous la nav sticky
                // (scroll-margin-top en CSS) pour libérer toute la hauteur.
                if (g.tool && paneByGroup[g.id]) {
                    try { paneByGroup[g.id].scrollIntoView({ block: "start" }); }
                    catch (e) { paneByGroup[g.id].scrollIntoView(); }
                }
            });
            b.addEventListener("keydown", function (e) {
                var idx = null;
                if (e.key === "ArrowRight") idx = (gi + 1) % TAB_GROUPS.length;
                else if (e.key === "ArrowLeft") idx = (gi - 1 + TAB_GROUPS.length) % TAB_GROUPS.length;
                else if (e.key === "Home") idx = 0;
                else if (e.key === "End") idx = TAB_GROUPS.length - 1;
                if (idx !== null) {
                    e.preventDefault();
                    var tgt = TAB_GROUPS[idx].id;
                    if (paneByGroup[tgt]) activate(tgt);
                }
            });
            nav.appendChild(b);
            buttons.push({ btn: b, pane: pane, tool: !!g.tool });
        });
        if (anchor && anchor.parentNode) anchor.parentNode.replaceChild(nav, anchor);
        else container.insertBefore(nav, container.firstChild);
        // Panneaux "form" insérés avant le footer, dans l'ordre de
        // TAB_GROUPS ; les panneaux outils restent à leur place (hors form).
        TAB_GROUPS.forEach(function (g) {
            var pane = paneByGroup[g.id];
            if (pane && !g.tool) container.insertBefore(pane, saveDiv || null);
        });

        // Pied sticky « Enregistrer » : masqué sur les onglets outil (hors
        // form — rien à soumettre). La pastille « non enregistré » n'y a
        // pas de sens non plus (aucun champ du form dans le panneau).
        // v2.9.0 : sur un onglet outil, le chrome de la page (titre h2, lien
        // doc, bandeau de mise à jour) est aussi replié (classe
        // .tool-active sur .content-primary, CSS dans config.html) et la
        // hauteur du panneau est affinée pour remplir le viewport sous la
        // barre d'onglets.
        function syncFooter(id) {
            var isTool = !!TOOL_TABS[id];
            if (saveDiv) saveDiv.style.display = isTool ? "none" : "";
            // .content-primary = form > .verticalSection → 2 niveaux au-dessus.
            var cp = container.parentNode && container.parentNode.parentNode;
            if (cp && cp.classList && cp.classList.contains("content-primary")) {
                cp.classList.toggle("tool-active", isTool);
            }
            if (isTool) {
                var pane = paneByGroup[id];
                if (pane) {
                    // Mesure APRÈS application de .active (display:flex) et
                    // du masquage du chrome : top = bas de la nav sticky.
                    var top = pane.getBoundingClientRect().top;
                    var h = Math.max(320, (window.innerHeight || 800) - top - 8);
                    pane.style.height = h + "px";
                }
            } else {
                TAB_GROUPS.forEach(function (g) {
                    if (g.tool && paneByGroup[g.id]) paneByGroup[g.id].style.height = "";
                });
            }
        }
        // Recalcul de la hauteur du panneau outil actif au resize.
        once(window, "resize", function () {
            var active = buttons.filter(function (x) {
                return x.btn.getAttribute("aria-selected") === "true";
            })[0];
            if (active && active.tool) syncFooter(active.pane.id);
        });

        // Chargement lazy du chat embarqué (v2.9.0) : le module AMD
        // LLMAIChatPageJS n'est require() qu'au premier affichage de
        // l'onglet outil (pas au chargement de la page de config).
        var chatModulePromise = null;
        function lazyInitChat(pane) {
            if (!pane) return;
            if (!chatModulePromise) {
                chatModulePromise = new Promise(function (resolve, reject) {
                    try {
                        require([resourceUrl("LLMAIChatPageJS")], resolve, reject);
                    } catch (e) { reject(e); }
                });
            }
            chatModulePromise.then(function (mod) {
                if (mod && typeof mod.init === "function") mod.init(pane);
            }, function () { /* module indisponible : onglet reste inerte */ });
        }

        function activate(id, opts) {
            opts = opts || {};
            buttons.forEach(function (x) {
                var on = x.pane.id === id;
                x.btn.setAttribute("aria-selected", on ? "true" : "false");
                x.btn.tabIndex = on ? 0 : -1;
                x.pane.classList.toggle("active", on);
                if (on) x.pane.removeAttribute("hidden"); else x.pane.setAttribute("hidden", "");
            });
            syncFooter(id);
            if (!opts.silent) {
                lsSet(TAB_KEY, id);
                try { history.replaceState(null, "", "#" + id); } catch (e) { /* silencieux */ }
            }
            var cur = null;
            buttons.forEach(function (x) { if (x.pane.id === id) cur = x; });
            if (cur) {
                if (cur.tool) lazyInitChat(cur.pane);
                if (!opts.noFocus) {
                    try { cur.btn.focus({ preventScroll: true }); } catch (e) { cur.btn.focus(); }
                }
            }
        }
        view._llmaiActivateTab = activate;
        view._llmaiTabs = buttons;

        // Onglet initial : hash (#tab-…), ?tab=…, deep-link historique
        // « &section=crosskind » (cloche « fiche croisée » → onglet médias),
        // puis localStorage, défaut = premier onglet.
        var initial = TAB_GROUPS[0].id;
        try {
            var hash = (location.hash || "").replace(/^#/, "");
            var q = null;
            try { q = new URLSearchParams(location.search).get("tab"); } catch (e2) { /* silencieux */ }
            if (/[?&]section=crosskind(&|$)/.test(location.hash + location.search)) {
                initial = "tab-media";
            } else if (hash && paneByGroup[hash]) {
                initial = hash;
            } else if (q && paneByGroup["tab-" + q]) {
                initial = "tab-" + q;
            } else {
                var saved = lsGet(TAB_KEY);
                if (saved && paneByGroup[saved]) initial = saved;
            }
        } catch (e) { /* silencieux */ }
        activate(initial, { silent: true, noFocus: true });

        // Pastille « non enregistré » par onglet + bandeau du pied sticky.
        var dirtyHint = view.querySelector("#dirtyHint");
        var form = view.querySelector("form.LLMAIConfigForm");
        if (form) {
            once(form, "input", function (e) {
                var pane = e.target && e.target.closest ? e.target.closest(".tab-pane") : null;
                if (!pane) return;
                buttons.forEach(function (x) { if (x.pane === pane) x.btn.classList.add("dirty"); });
                if (dirtyHint) dirtyHint.classList.add("show");
            });
        }
        view._llmaiClearDirty = function () {
            buttons.forEach(function (x) { x.btn.classList.remove("dirty"); });
            if (dirtyHint) dirtyHint.classList.remove("show");
        };
    }


    // ----------------------------------------------------------------
    //  Aperçu de planification (v2.15.0)
    // ----------------------------------------------------------------
    // Sous les deux champs à tête de planification (txtScheduleTask,
    // txtLibReviewTask), un libellé humain DÉRIVÉ des nombres
    // (« 10 5 * * 0 » → « Chaque dimanche à 05:10 »). Pattern
    // valeur/libellé d'Emby (le dialogue « Tâches planifiées » affiche
    // « dimanche » pour value="Sunday") : le libellé est CALCULÉ au
    // rendu — jamais stocké, jamais traduit par l'atelier — les noms de
    // jours viennent du dictionnaire i18n, la donnée reste des nombres.
    // Miroir du parseur serveur (LlmScheduledTask.ParseTriggers) :
    // cron restreint d'abord, ancienne syntaxe Daily/Weekly/Hourly/
    // Interval ensuite (toujours acceptée). Divergence volontaire :
    // le serveur est tolérant (WEEKLY sans heure → 01:00), l'aperçu est
    // STRICT — son rôle est de pousser vers une forme valide, le Warn
    // serveur couvre ce qui passe quand même.

    var SCHED_DAY_KEYS = ["cfg.sched.day.0", "cfg.sched.day.1", "cfg.sched.day.2",
        "cfg.sched.day.3", "cfg.sched.day.4", "cfg.sched.day.5", "cfg.sched.day.6"];
    var SCHED_LEGACY_DAYS = { SUNDAY: 0, MONDAY: 1, TUESDAY: 2, WEDNESDAY: 3,
        THURSDAY: 4, FRIDAY: 5, SATURDAY: 6 };

    function schedHeadOf(text) {
        var s = text || "";
        var bar = s.indexOf("|");
        return (bar >= 0 ? s.substring(0, bar) : s).trim();
    }

    function schedTime(str) {
        var m = /^(\d{1,2}):(\d{1,2})$/.exec(str || "");
        if (!m) return null;
        var h = parseInt(m[1], 10);
        var mi = parseInt(m[2], 10);
        if (h > 23 || mi > 59) return null;
        return { h: h, m: mi };
    }

    function schedNum(s) { return /^\d+$/.test(s) ? parseInt(s, 10) : null; }

    // Tête de planification → { kind: "daily"|"weekly"|"interval"|"bad",
    // h, m, day, n } — null quand vide.
    function parseSchedHead(head) {
        var parts = (head || "").split(/\s+/).filter(function (p) { return p.length > 0; });
        if (parts.length === 0) return null;
        if (parts.length === 5) {
            var mo = schedNum(parts[0]);
            var bad = mo === null || mo < 0 || mo > 59 || parts[2] !== "*" || parts[3] !== "*";
            if (!bad && parts[1].indexOf("*/") === 0) {
                if (mo === 0 && parts[4] === "*") {
                    var n = schedNum(parts[1].substring(2));
                    if (n !== null && n >= 1) return { kind: "interval", n: n };
                }
                return { kind: "bad" };
            }
            var hh = schedNum(parts[1]);
            if (!bad && hh !== null && hh >= 0 && hh <= 23) {
                if (parts[4] === "*") return { kind: "daily", h: hh, m: mo };
                var d = schedNum(parts[4]);
                if (d !== null && d >= 0 && d <= 6) return { kind: "weekly", day: d, h: hh, m: mo };
            }
            return { kind: "bad" };
        }
        var kw = (parts[0] || "").toUpperCase();
        if (kw === "HOURLY") return { kind: "interval", n: 1 };
        if (kw === "INTERVAL") {
            var hrs = parts.length >= 2 ? schedNum(parts[1]) : null;
            return { kind: "interval", n: (hrs !== null && hrs >= 1) ? hrs : 1 };
        }
        if (kw === "DAILY") {
            var t = parts.length >= 2 ? schedTime(parts[1]) : null;
            return t ? { kind: "daily", h: t.h, m: t.m } : { kind: "bad" };
        }
        if (kw === "WEEKLY") {
            var day = parts.length >= 2 ? SCHED_LEGACY_DAYS[parts[1].toUpperCase()] : null;
            var t2 = day !== null && parts.length >= 3 ? schedTime(parts[2]) : null;
            return (day !== null && t2) ? { kind: "weekly", day: day, h: t2.h, m: t2.m } : { kind: "bad" };
        }
        // Heure seule « 03:00 » → quotidien à cette heure (comme le serveur).
        var t3 = schedTime(head);
        return t3 ? { kind: "daily", h: t3.h, m: t3.m } : { kind: "bad" };
    }

    function renderSchedHead(head) {
        var r = parseSchedHead(head);
        if (!r) return "";
        var pad = function (n) { return (n < 10 ? "0" : "") + n; };
        if (r.kind === "daily") return i18n.t("cfg.sched.preview.daily", pad(r.h) + ":" + pad(r.m));
        if (r.kind === "weekly")
            return i18n.t("cfg.sched.preview.weekly", i18n.t(SCHED_DAY_KEYS[r.day]), pad(r.h) + ":" + pad(r.m));
        if (r.kind === "interval")
            return r.n === 1 ? i18n.t("cfg.sched.preview.hourly") : i18n.t("cfg.sched.preview.interval", r.n);
        return i18n.t("cfg.sched.preview.bad");
    }

    function updateSchedPreview(view, ta) {
        var prevId = ta.getAttribute("data-sched-preview");
        var prev = prevId ? view.querySelector("#" + prevId) : null;
        if (prev) prev.textContent = renderSchedHead(schedHeadOf(ta.value));
    }

    function wireSchedPreviews(view) {
        view.querySelectorAll("textarea[data-sched-preview]").forEach(function (ta) {
            once(ta, "input", function () { updateSchedPreview(view, ta); });
            updateSchedPreview(view, ta);
        });
    }

    function fill(cfg, view) {
        view.querySelector("#txtEmbyPublicUrl").value = cfg.EmbyPublicUrl || "";
        view.querySelector("#selResponseLanguage").value = cfg.ResponseLanguage || "";
        view.querySelector("#txtTmdbApiKey").value = cfg.TmdbApiKey || "";
        view.querySelector("#txtTmdbLanguage").value = cfg.TmdbLanguage || "";
        view.querySelector("#txtTmdbLangPriority").value = cfg.TmdbLangPriority || "";
        view.querySelector("#txtTvdbApiKey").value = cfg.TvdbApiKey || "";
        view.querySelector("#txtOllamaApiKey").value = cfg.OllamaApiKey || "";
        view.querySelector("#txtSearXngUrl").value = cfg.SearXngUrl || "";
        view.querySelector("#txtSearXngEngines").value = cfg.SearXngEngines || "";
        view.querySelector("#txtGeminiApiKey").value = cfg.GeminiApiKey || "";
        // Sources de l'outil new_releases — le getter serveur migre
        // automatiquement l'ancienne paire ShowbizzUrl/ShowbizzPattern :
        // la page affiche et sauvegarde la liste migrée telle quelle.
        view.querySelector("#txtNewReleaseSources").value = cfg.NewReleaseSources || "";
        view.querySelector("#txtRagDirectives").value = cfg.RagDirectives || "";
        // Ancienne case cochée sans niveau enregistré = « trace » (même comportement qu'avant).
        var lvl = function (v) { v = (v || "").toLowerCase(); return (v === "normal" || v === "debug" || v === "trace") ? v : ""; };
        view.querySelector("#selLogLevel").value = lvl(cfg.LogLevel) || (cfg.DebugVerbose ? "trace" : "normal");
        view.querySelector("#selLogLevelLlm").value = lvl(cfg.LogLevelLlm);
        view.querySelector("#selLogLevelOrphan").value = lvl(cfg.LogLevelOrphan);
        view.querySelector("#selLogLevelEpg").value = lvl(cfg.LogLevelEpg);
        view.querySelector("#chkWebFetchDirect").checked = cfg.WebFetchDirect !== false;
        view.querySelector("#txtScheduleTask").value = cfg.ScheduleTask || "";
        view.querySelector("#txtScheduleTaskMovies").value = cfg.ScheduleTaskMovies || "";
        var msb = parseInt(cfg.MaxSeriesBatch, 10);
        view.querySelector("#numMaxSeriesBatch").value = isNaN(msb) ? 40 : msb;
        var mmb = parseInt(cfg.MaxMovieBatch, 10);
        view.querySelector("#numMaxMovieBatch").value = isNaN(mmb) ? 30 : mmb;
        var lmc = parseInt(cfg.LlmMaxConcurrentTasks, 10);
        view.querySelector("#numLlmMaxConcurrent").value = isNaN(lmc) ? 1 : Math.max(1, lmc);
        view.querySelector("#txtDroppedTitles").value = droppedArrayToText(cfg.DroppedTitles);
        view.querySelector("#chkTonightEnabled").checked = cfg.TonightEnabled !== false;
        view.querySelector("#chkTonightGenreTagEnabled").checked = !!cfg.TonightGenreTagEnabled;
        view.querySelector("#chkTonightCollectionEnabled").checked = !!cfg.TonightCollectionEnabled;
        view.querySelector("#chkTonightPlaylistEnabled").checked = !!cfg.TonightPlaylistEnabled;
        view.querySelector("#chkTonightFavoritesEnabled").checked = !!cfg.TonightFavoritesEnabled;
        view.querySelector("#txtTonightUserName").value = cfg.TonightUserName || "";
        view.querySelector("#txtTonightIgnoredUsers").value = cfg.TonightIgnoredUsers || "";
        view.querySelector("#txtTonightWindowStart").value = cfg.TonightWindowStart || "";
        view.querySelector("#txtTonightWindowEnd").value = cfg.TonightWindowEnd || "23:59";
        view.querySelector("#txtTonightProductionWindow").value = cfg.TonightProductionWindow || "";
        view.querySelector("#txtTonightPrompt").value = cfg.TonightPrompt || "";
        var tnb = parseInt(cfg.MaxTonightBatch, 10);
        view.querySelector("#numTonightBatch").value = isNaN(tnb) ? 10 : tnb;
        var tch = parseInt(cfg.TonightCacheHours, 10);
        view.querySelector("#numTonightCache").value = isNaN(tch) ? 4 : tch;
        var trd = parseInt(cfg.TonightRecordingsDays, 10);
        view.querySelector("#numTonightRecDays").value = isNaN(trd) ? 7 : trd;
        var tmr = parseInt(cfg.TonightMinRecommendations, 10);
        view.querySelector("#numTonightMinRec").value = isNaN(tmr) ? 3 : tmr;
        view.querySelector("#chkTonightBingeEnabled").checked = !!cfg.TonightBingeEnabled;
        var tbt = parseInt(cfg.TonightBingeThreshold, 10);
        view.querySelector("#numTonightBingeThreshold").value = isNaN(tbt) ? 4 : tbt;
        var tbad = parseInt(cfg.TonightBingeActiveDays, 10);
        view.querySelector("#numTonightBingeActiveDays").value = isNaN(tbad) ? 14 : tbad;
        // Boucle de rétroaction (opt-in) — directive éditable par l'admin.
        view.querySelector("#chkRecoFeedbackEnabled").checked = !!cfg.RecoFeedbackEnabled;
        view.querySelector("#txtPromptDirectives").value = cfg.PromptDirectives || "";
        // Mémoire réflexive (opt-in) : décisions + télémétrie.
        view.querySelector("#chkDecisionLogEnabled").checked = !!cfg.DecisionLogEnabled;
        view.querySelector("#chkPlaybackTelemetryEnabled").checked = !!cfg.PlaybackTelemetryEnabled;
        view.querySelector("#chkMemoryCardEnabled").checked = !!cfg.MemoryCardEnabled;
        loadMemoryCardCard(view);
        view.querySelector("#chkAutoProgram").checked = !!cfg.AutoProgram;
        var rdg = parseInt(cfg.RecordingDiskThresholdGb, 10);
        view.querySelector("#numRecordingDiskThresholdGb").value = isNaN(rdg) ? 25 : rdg;
        view.querySelector("#chkRecordingTaggingEnabled").checked = !!cfg.RecordingTaggingEnabled;
        // Badge « AI » (opt-out, non destructif — défaut coché).
        view.querySelector("#chkAiBadgeEnabled").checked = cfg.AiBadgeEnabled !== false;
        view.querySelector("#chkAiOwnedBadgeEnabled").checked = cfg.AiOwnedBadgeEnabled !== false;
        // Recherche « Identifier » assistée (opt-out, non destructif — défaut coché).
        view.querySelector("#chkIdentifyAiSearchEnabled").checked = cfg.IdentifyAiSearchEnabled !== false;
        view.querySelector("#chkLoginPopup").checked = cfg.LoginPopup !== false;
        view.querySelector("#chkTonightRecordingToast").checked = cfg.TonightRecordingToast !== false;
        view.querySelector("#chkNotifyRecommendations").checked = cfg.NotifyRecommendationsEnabled !== false;
        var lps = parseInt(cfg.LoginPopupSeconds, 10);
        view.querySelector("#numLoginPopupSeconds").value = isNaN(lps) ? 8 : lps;
        // Instances miroirs du tableau de bord « Notifications & messages à
        // l'écran » : mêmes clés de config, chargées en même temps (la
        // synchronisation interactive vit dans wireMirrorPairs).
        view.querySelector("#chkLoginPopupN").checked = cfg.LoginPopup !== false;
        view.querySelector("#chkTonightRecordingToastN").checked = cfg.TonightRecordingToast !== false;
        view.querySelector("#chkNotifyRecommendationsN").checked = cfg.NotifyRecommendationsEnabled !== false;
        view.querySelector("#numLoginPopupSecondsN").value = isNaN(lps) ? 8 : lps;
        view.querySelector("#chkStrmLibraryEnabled").checked = !!cfg.StrmLibraryEnabled;
        view.querySelector("#txtStrmLibraryName").value = cfg.StrmLibraryName || "";
        // Identification des orphelins — opt-in (modifie des enregistrements), dry-run par défaut pour les premiers runs.
        view.querySelector("#chkOrphanIdentifyEnabled").checked = !!cfg.OrphanIdentifyEnabled;
        view.querySelector("#chkOrphanIdentifyDryRun").checked = !!cfg.OrphanIdentifyDryRun;
        view.querySelector("#chkOrphanSearXngEnabled").checked = cfg.OrphanSearXngEnabled !== false;
        view.querySelector("#chkOrphanRetryNeedsReview").checked = !!cfg.OrphanRetryNeedsReview;
        view.querySelector("#chkOrphanEmbyFirstPass").checked = cfg.OrphanEmbyFirstPass !== false;
        view.querySelector("#chkOrphanValidateOnRecordingEnd").checked = !!cfg.OrphanValidateOnRecordingEnd;
        view.querySelector("#chkOrphanAuditTaggedIds").checked = !!cfg.OrphanAuditTaggedIds;
        view.querySelector("#txtOrphanExcludedTitles").value = cfg.OrphanExcludedTitles || "";
        // Audit santé — Lecture seule par défaut, remédiation opt-in.
        view.querySelector("#chkAuditEnabled").checked = cfg.AuditEnabled !== false;
        view.querySelector("#chkAuditRemediationEnabled").checked = !!cfg.AuditRemediationEnabled;
        // Mode d'exécution de l'audit : single (boucle agent) | deterministic (rassemblement C# + synthèse).
        view.querySelector("#selAuditMode").value = cfg.AuditMode === "deterministic" ? "deterministic" : "single";
        view.querySelector("#txtAuditPrompt").value = cfg.AuditPrompt || "";
        // Atelier de langues — dernier code saisi (confort de reprise).
        view.querySelector("#txtI18nLang").value = cfg.I18nGenerateLang || "";
        view.querySelector("#txtAuditFocus").value = "";
        // Gestion bibliothèque (v2.10.0)
        view.querySelector("#chkLibReviewEnabled").checked = !!cfg.LibReviewEnabled;
        view.querySelector("#txtLibReviewTask").value = cfg.LibReviewTask || "";
        view.querySelector("#txtLibReviewTaskSeries").value = cfg.LibReviewTaskSeries || "";
        view.querySelector("#txtLibReviewBrief").value = cfg.LibReviewBrief || "";
        view.querySelector("#txtLibReviewRunBrief").value = "";
        var lrb = parseInt(cfg.LibReviewMaxBatch, 10);
        view.querySelector("#numLibReviewMaxBatch").value = isNaN(lrb) ? 60 : lrb;
        var lud = parseInt(cfg.LibReviewUnplayedMinDays, 10);
        view.querySelector("#numLibReviewUnplayedMinDays").value = isNaN(lud) ? 365 : lud;
        view.querySelector("#chkLibReviewTasteProfile").checked = cfg.LibReviewTasteProfile !== false;
        view.querySelector("#txtLibReviewTasteUser").value = cfg.LibReviewTasteUser || "";
        // v2.16.1 — sélecteur de médiathèques exclues (pattern whitelists :
        // rendu au scope module, liste live + cases selon la config).
        populateLibReviewLibraries(cfg, view);
        // Chat interactif : plus de flag d'activation (v2.9.0 — l'onglet
        // « Chat en direct » de cette page, admin-only comme la page).
        view.querySelector("#chkChatMemoryEnabled").checked = !!cfg.ChatMemoryEnabled;
        // Couche d'action du chat (v1.13) : budget par tour (0 = lecture
        // seule), plafond par conversation. run_tonight_run : toujours
        // proposable depuis v1.13.30 (la carte d'approbation remplace l'opt-in).
        var cab = parseInt(cfg.ChatActionBudget, 10);
        view.querySelector("#numChatActionBudget").value = isNaN(cab) ? 10 : cab;
        var cac = parseInt(cfg.ChatActionConversationCap, 10);
        view.querySelector("#numChatActionCap").value = isNaN(cac) ? 30 : cac;
        // Édition de prompts par le chat (v1.13.8, opt-in) : tool
        // plugin_prompts avec approbation deux phases.
        view.querySelector("#chkChatPrompts").checked = !!cfg.ChatPromptsEnabled;
        // Chat externe (v1.13.21) : app compagnon — opt-in, secret dédié,
        // liste blanche d'usagers Emby.
        view.querySelector("#chkExternalChatEnabled").checked = !!cfg.ExternalChatEnabled;
        view.querySelector("#txtExternalChatSecret").value = cfg.ExternalChatSecret || "";
        view.querySelector("#txtExternalChatUsers").value = Array.isArray(cfg.ExternalChatUsers)
            ? cfg.ExternalChatUsers.join("\n") : (cfg.ExternalChatUsers || "");
        // Anti-spam (v1.13.21.2) : 0 = illimité est légitime — parseInt puis
        // borné, jamais `|| défaut` (qui avalerait le 0).
        var ecm = parseInt(cfg.ExternalChatMaxPerMinute, 10);
        view.querySelector("#numExternalChatPerMinute").value = isNaN(ecm) ? 5 : Math.max(0, ecm);
        var ecd = parseInt(cfg.ExternalChatMaxPerDay, 10);
        view.querySelector("#numExternalChatPerDay").value = isNaN(ecd) ? 150 : Math.max(0, ecd);
        // Enregistrements à la voix (v1.13.23) : opt-in + liste dédiée +
        // quota de créations/jour (0 = illimité, préservé au save).
        view.querySelector("#chkExternalChatRecordings").checked = !!cfg.ExternalChatRecordingsEnabled;
        view.querySelector("#txtExternalChatRecordingUsers").value = Array.isArray(cfg.ExternalChatRecordingUsers)
            ? cfg.ExternalChatRecordingUsers.join("\n") : (cfg.ExternalChatRecordingUsers || "");
        var ecr = parseInt(cfg.ExternalChatRecordingMaxPerDay, 10);
        view.querySelector("#numExternalChatRecordingMaxPerDay").value = isNaN(ecr) ? 3 : Math.max(0, ecr);
        renderBackends(seedBackends(cfg), view);
        populateWhitelists(cfg || {}, view);

        // Aperçu de planification (v2.15.0) : rendu initial APRÈS le
        // remplissage (le branchement input est dédoublonné par once()).
        wireSchedPreviews(view);
    }

    function collect(view) {
        var backends = collectBackends(view);
        // Cohérence legacy : on renseigne LlmUrl/ModelName avec le backend
        // activé le plus prioritaire (priorité la plus basse), pour qu'un
        // lecteur legacy trouve encore quelque chose.
        var firstEnabled = backends.filter(function (b) { return b.Enabled; })
            .sort(function (a, b) { return a.Priority - b.Priority; })[0];
        return {
            LlmBackends: backends,
            LlmUrl: firstEnabled ? firstEnabled.Url : (backends[0] ? backends[0].Url : ""),
            ModelName: firstEnabled ? firstEnabled.Model : (backends[0] ? backends[0].Model : ""),
            EmbyPublicUrl: view.querySelector("#txtEmbyPublicUrl").value,
            ResponseLanguage: view.querySelector("#selResponseLanguage").value,
            TmdbApiKey: view.querySelector("#txtTmdbApiKey").value,
            TmdbLanguage: view.querySelector("#txtTmdbLanguage").value,
            TmdbLangPriority: view.querySelector("#txtTmdbLangPriority").value.trim(),
            TvdbApiKey: view.querySelector("#txtTvdbApiKey").value,
            OllamaApiKey: view.querySelector("#txtOllamaApiKey").value,
            SearXngUrl: view.querySelector("#txtSearXngUrl").value.trim(),
            SearXngEngines: view.querySelector("#txtSearXngEngines").value.trim(),
            GeminiApiKey: view.querySelector("#txtGeminiApiKey").value,
            // new_releases : sources multi-lignes (legacy ShowbizzUrl/Pattern
            // abandonnés — non postés, ils se vident à la première sauvegarde
            // puisque la liste migrée vit désormais dans NewReleaseSources).
            NewReleaseSources: view.querySelector("#txtNewReleaseSources").value,
            RagDirectives: view.querySelector("#txtRagDirectives").value,
            // DebugVerbose suit « trace » pour qu'une version antérieure relise le même comportement.
            DebugVerbose: view.querySelector("#selLogLevel").value === "trace",
            LogLevel: view.querySelector("#selLogLevel").value,
            LogLevelLlm: view.querySelector("#selLogLevelLlm").value,
            LogLevelOrphan: view.querySelector("#selLogLevelOrphan").value,
            LogLevelEpg: view.querySelector("#selLogLevelEpg").value,
            WebFetchDirect: view.querySelector("#chkWebFetchDirect").checked,
            ScheduleTask: view.querySelector("#txtScheduleTask").value,
            ScheduleTaskMovies: view.querySelector("#txtScheduleTaskMovies").value,
            MaxSeriesBatch: parseInt(view.querySelector("#numMaxSeriesBatch").value, 10) || 40,
            MaxMovieBatch: parseInt(view.querySelector("#numMaxMovieBatch").value, 10) || 30,
            LlmMaxConcurrentTasks: Math.max(1, parseInt(view.querySelector("#numLlmMaxConcurrent").value, 10) || 1),
            DroppedTitles: droppedTextToArray(view.querySelector("#txtDroppedTitles").value),
            TonightEnabled: view.querySelector("#chkTonightEnabled").checked,
            TonightGenreTagEnabled: view.querySelector("#chkTonightGenreTagEnabled").checked,
            TonightCollectionEnabled: view.querySelector("#chkTonightCollectionEnabled").checked,
            TonightPlaylistEnabled: view.querySelector("#chkTonightPlaylistEnabled").checked,
            TonightFavoritesEnabled: view.querySelector("#chkTonightFavoritesEnabled").checked,
            TonightUserName: view.querySelector("#txtTonightUserName").value.trim(),
            TonightIgnoredUsers: view.querySelector("#txtTonightIgnoredUsers").value,
            TonightWindowStart: view.querySelector("#txtTonightWindowStart").value.trim(),
            TonightWindowEnd: view.querySelector("#txtTonightWindowEnd").value.trim(),
            TonightProductionWindow: view.querySelector("#txtTonightProductionWindow").value.trim(),
            TonightPrompt: view.querySelector("#txtTonightPrompt").value,
            MaxTonightBatch: parseInt(view.querySelector("#numTonightBatch").value, 10) || 10,
            TonightCacheHours: parseInt(view.querySelector("#numTonightCache").value, 10) || 4,
            TonightRecordingsDays: parseInt(view.querySelector("#numTonightRecDays").value, 10) || 7,
            TonightMinRecommendations: parseInt(view.querySelector("#numTonightMinRec").value, 10) || 3,
            TonightBingeEnabled: view.querySelector("#chkTonightBingeEnabled").checked,
            TonightBingeThreshold: parseInt(view.querySelector("#numTonightBingeThreshold").value, 10) || 4,
            TonightBingeActiveDays: parseInt(view.querySelector("#numTonightBingeActiveDays").value, 10) || 14,
            // Boucle de rétroaction (opt-in). PromptDirectives est éditable
            // ici (l'admin peut corriger/vider) — pas de carry-forward, la
            // valeur affichée fait foi. RecoLog, lui, est maintenu côté
            // serveur (journal roulant) : carry-forward obligatoire, la config
            // est POSTée en remplacement intégral.
            RecoFeedbackEnabled: view.querySelector("#chkRecoFeedbackEnabled").checked,
            PromptDirectives: view.querySelector("#txtPromptDirectives").value || "",
            RecoLog: (loadedCfg && loadedCfg.RecoLog) || "",
            // Mémoire réflexive (opt-in) : les stores vivent dans des
            // fichiers JSON du répertoire de config du plugin (decisions.json,
            // run_pool.json, playback.json) maintenus côté serveur — aucun
            // champ de config à porter ici (le carry-forward s'applique aux
            // clés XML, pas à ces fichiers).
            DecisionLogEnabled: view.querySelector("#chkDecisionLogEnabled").checked,
            PlaybackTelemetryEnabled: view.querySelector("#chkPlaybackTelemetryEnabled").checked,
            MemoryCardEnabled: view.querySelector("#chkMemoryCardEnabled").checked,
            // Carry-forward : BingeNotified est le gate anti-spam maintenu côté
            // serveur (séries déjà signalées) — on le renvoie tel quel pour ne
            // pas l'écraser (même contrainte que StrmSecret).
            BingeNotified: (loadedCfg && loadedCfg.BingeNotified) || "",
            AutoProgram: view.querySelector("#chkAutoProgram").checked,
            // 0 = gate désactivée (champ vidé = désactivé, définitif).
            RecordingDiskThresholdGb: parseInt(view.querySelector("#numRecordingDiskThresholdGb").value, 10) || 0,
            RecordingTaggingEnabled: view.querySelector("#chkRecordingTaggingEnabled").checked,
            AiBadgeEnabled: view.querySelector("#chkAiBadgeEnabled").checked,
            AiOwnedBadgeEnabled: view.querySelector("#chkAiOwnedBadgeEnabled").checked,
            // Recherche « Identifier » assistée (opt-out, non destructif).
            IdentifyAiSearchEnabled: view.querySelector("#chkIdentifyAiSearchEnabled").checked,
            // Carry-forward : AiBadgeProgramIds est réécrit côté serveur par la
            // tâche planifiée (registre du badge) — on le renvoie tel quel pour
            // ne pas l'écraser (même contrainte que StrmSecret).
            AiBadgeProgramIds: (loadedCfg && loadedCfg.AiBadgeProgramIds) || [],
            LoginPopup: view.querySelector("#chkLoginPopup").checked,
            LoginPopupSeconds: parseInt(view.querySelector("#numLoginPopupSeconds").value, 10) || 8,
            TonightRecordingToast: view.querySelector("#chkTonightRecordingToast").checked,
            NotifyRecommendationsEnabled: view.querySelector("#chkNotifyRecommendations").checked,
            StrmLibraryEnabled: view.querySelector("#chkStrmLibraryEnabled").checked,
            StrmLibraryName: (view.querySelector("#txtStrmLibraryName").value || "").trim(),
            // Carry-forward : StrmSecret est auto-généré côté serveur et n'est
            // pas édité ici — on le renvoie tel quel pour éviter de l'écraser.
            StrmSecret: (loadedCfg && loadedCfg.StrmSecret) || "",
            // Identification des enregistrements orphelins (opt-in + dry-run).
            OrphanIdentifyEnabled: view.querySelector("#chkOrphanIdentifyEnabled").checked,
            OrphanIdentifyDryRun: view.querySelector("#chkOrphanIdentifyDryRun").checked,
            OrphanSearXngEnabled: view.querySelector("#chkOrphanSearXngEnabled").checked,
            OrphanRetryNeedsReview: view.querySelector("#chkOrphanRetryNeedsReview").checked,
            OrphanEmbyFirstPass: view.querySelector("#chkOrphanEmbyFirstPass").checked,
            OrphanValidateOnRecordingEnd: view.querySelector("#chkOrphanValidateOnRecordingEnd").checked,
            OrphanAuditTaggedIds: view.querySelector("#chkOrphanAuditTaggedIds").checked,
            OrphanExcludedTitles: view.querySelector("#txtOrphanExcludedTitles").value,
            ChannelWhitelist: arrayToJson(collectChecked(view.querySelector("#wlChannels"))),
            GenreWhitelist: arrayToJson(collectChecked(view.querySelector("#wlGenres"))),
            SeriesFlags: arrayToJson(collectChecked(view.querySelector("#wlSeriesFlags"))),
            MovieFlags: arrayToJson(collectChecked(view.querySelector("#wlMovieFlags"))),
            // Audit santé — prompt éditable (textarea + bouton « Réinitialiser »
            // via /Plugins/LLMAI/DefaultPrompts) : on enregistre le champ tel quel.
            AuditEnabled: view.querySelector("#chkAuditEnabled").checked,
            AuditRemediationEnabled: view.querySelector("#chkAuditRemediationEnabled").checked,
            AuditMode: (view.querySelector("#selAuditMode").value === "deterministic") ? "deterministic" : "single",
            AuditPrompt: view.querySelector("#txtAuditPrompt").value,
            // Gestion bibliothèque (v2.10.0) — LibReviewKeptIds est maintenu
            // côté serveur (bouton « Conserver ») : carry-forward obligatoire.
            LibReviewEnabled: view.querySelector("#chkLibReviewEnabled").checked,
            LibReviewTask: view.querySelector("#txtLibReviewTask").value,
            LibReviewTaskSeries: view.querySelector("#txtLibReviewTaskSeries").value,
            LibReviewBrief: (view.querySelector("#txtLibReviewBrief").value || "").trim(),
            LibReviewMaxBatch: Math.max(10, parseInt(view.querySelector("#numLibReviewMaxBatch").value, 10) || 60),
            LibReviewUnplayedMinDays: Math.max(0, parseInt(view.querySelector("#numLibReviewUnplayedMinDays").value, 10) || 0),
            LibReviewTasteProfile: view.querySelector("#chkLibReviewTasteProfile").checked,
            LibReviewTasteUser: (view.querySelector("#txtLibReviewTasteUser").value || "").trim(),
            LibReviewExcludedLibraries: arrayToJson(collectLibReviewLibraries(view)),
            LibReviewKeptIds: (loadedCfg && loadedCfg.LibReviewKeptIds) || "",
            // Atelier de langues — dernier code de langue utilisé (confort :
            // le panneau rouvre sur le même code).
            I18nGenerateLang: (view.querySelector("#txtI18nLang").value || "").trim().toLowerCase(),
            // Chat interactif : plus de flag ChatEnabled (v2.9.0, onglet
            // embarqué dans cette page — admin-only comme la page).
            // Mémoire de conversation (opt-in) — les sessions vivent dans
            // chat_memory.json côté serveur, comme les autres stores JSON.
            ChatMemoryEnabled: view.querySelector("#chkChatMemoryEnabled").checked,
            // Couche d'action du chat (v1.13).
            ChatActionBudget: parseInt(view.querySelector("#numChatActionBudget").value, 10) || 0,
            ChatActionConversationCap: parseInt(view.querySelector("#numChatActionCap").value, 10) || 30,
            // Édition de prompts par le chat (v1.13.8, opt-in).
            ChatPromptsEnabled: view.querySelector("#chkChatPrompts").checked,
            // Chat externe (v1.13.21) — secret édité ici (l'admin peut le
            // remplacer ; vide = chat externe inopérant même activé).
            ExternalChatEnabled: view.querySelector("#chkExternalChatEnabled").checked,
            ExternalChatSecret: (view.querySelector("#txtExternalChatSecret").value || "").trim(),
            ExternalChatUsers: (view.querySelector("#txtExternalChatUsers").value || "")
                .split(/\r?\n/).map(function (s) { return s.trim(); }).filter(Boolean),
            ExternalChatMaxPerMinute: (function (v) {
                var n = parseInt(v, 10); return isNaN(n) ? 5 : Math.max(0, Math.min(60, n));
            })(view.querySelector("#numExternalChatPerMinute").value),
            ExternalChatMaxPerDay: (function (v) {
                var n = parseInt(v, 10); return isNaN(n) ? 150 : Math.max(0, Math.min(2000, n));
            })(view.querySelector("#numExternalChatPerDay").value),
            // Enregistrements à la voix (v1.13.23) : 0 = illimité est légitime.
            ExternalChatRecordingsEnabled: view.querySelector("#chkExternalChatRecordings").checked,
            ExternalChatRecordingUsers: (view.querySelector("#txtExternalChatRecordingUsers").value || "")
                .split(/\r?\n/).map(function (s) { return s.trim(); }).filter(Boolean),
            ExternalChatRecordingMaxPerDay: (function (v) {
                var n = parseInt(v, 10); return isNaN(n) ? 3 : Math.max(0, Math.min(100, n));
            })(view.querySelector("#numExternalChatRecordingMaxPerDay").value)
        };
    }

    return function (view) {
        view.addEventListener("viewshow", function () {
            // i18n : charge le module, résout la langue (globalize) puis traduit
            // le DOM statique avant de remplir / brancher. Les chaînes dynamiques
            // (lignes de backend, options, alerts) passent par i18n.t() au moment
            // de leur construction — toujours après init() (donc langue connue).
            i18nReady().then(function () {
                return i18n.init();
            }).then(function () {
                i18n.translateView(view);

                // Charge la config existante et remplit les champs.
                ApiClient.getPluginConfiguration(pluginId).then(function (cfg) {
                    loadedCfg = cfg || {};
                    fill(loadedCfg, view);
                    // v2.13.3 — resynchronise le bouton « Lancer l'évaluation »
                    // dès le chargement : le _llmaiSyncLrvBtn() synchrone plus
                    // bas a tourné avec loadedCfg=null (appel réseau pas encore
                    // revenu), le bouton restait désactivé jusqu'à une
                    // sauvegarde manuelle.
                    if (typeof view._llmaiSyncLrvBtn === "function") view._llmaiSyncLrvBtn();
                });

                // Bandeau « nouvelle version disponible » : GET /Plugins/LLMAI/Update
                // (le serveur interroge l'API GitHub releases/latest, cache 1 h).
                // Silencieux en cas d'échec réseau — un bandeau absent n'est pas
                // une erreur à signaler à l'usager.
                ApiClient.ajax({ url: ApiClient.getUrl("Plugins/LLMAI/Update"), type: "GET" })
                    .then(function (resp) { return resp.json(); })
                    .then(function (data) {
                        var banner = view.querySelector("#updateBanner");
                        if (!banner || !data || !data.Available || !data.Latest) return;
                        banner.innerHTML = "🆕 " +
                            esc(i18n.t("cfg.update.available", data.Latest, data.Current || "?")) +
                            ' <a href="' + esc(data.ReleaseUrl || "#") + '" target="_blank" rel="noopener">' +
                            esc(i18n.t("cfg.update.link")) + "</a>" +
                            // L'ETag des pages plugin dépend de id+version : un F5
                            // post-installation suffit (pas de hard-reload).
                            " — " + esc(i18n.t("cfg.update.hint"));
                        banner.style.display = "flex";
                    }, function () { /* silencieux : pas de bandeau */ });

            // Secret du chat externe : générer un jeton aléatoire (32 hex)
            // dans le champ — l'admin le copie ensuite dans la config de
            // l'app compagnon (chat-external/config.json).
            var extSecretBtn = view.querySelector("#btnExternalChatSecretGen");
            if (extSecretBtn) {
                once(extSecretBtn, "click", function () {
                    var buf = new Uint8Array(16);
                    (window.crypto || window.msCrypto).getRandomValues(buf);
                    var hex = "";
                    for (var i = 0; i < buf.length; i++) hex += (buf[i] + 0x100).toString(16).slice(1);
                    view.querySelector("#txtExternalChatSecret").value = hex;
                });
            }

            // Ajouter un backend.
            var addBtn = view.querySelector("#btnAddBackend");
            if (addBtn) {
                once(addBtn, "click", function () {
                    var current = collectBackends(view);
                    var host = view.querySelector("#llmBackends");
                    var idx = host ? host.querySelectorAll(".llmBackendRow").length : 0;
                    var blank = { Url: "", Model: "", Enabled: true, Priority: nextPriority(current) };
                    var div = document.createElement("div");
                    div.innerHTML = backendRowHtml(blank, idx);
                    if (host) host.appendChild(div.firstChild);
                });
            }

            // Supprimer / tester un backend (délégation sur le conteneur).
            var host = view.querySelector("#llmBackends");
            if (host) {
                once(host, "click", function (e) {
                    var btn = e.target.closest ? e.target.closest(".btnRemoveBackend, .btnTestBackend") : null;
                    if (!btn) return;
                    var row = e.target.closest ? e.target.closest(".llmBackendRow") : null;
                    if (!row) return;
                    if (btn.classList.contains("btnTestBackend")) {
                        testBackend(row, btn);
                        return;
                    }
                    if (row.parentNode) row.parentNode.removeChild(row);
                });
                // Pré-remplit URL/modèle par défaut quand on change de provider.
                wireProviderChange(host);
            }

            // Boutons de test TMDB / TVDB / SearXNG (section « Clés API »).
            [["btnTestTmdb", "tmdbTestResult", "Plugins/LLMAI/TestTmdb", {}],
             ["btnTestTvdb", "tvdbTestResult", "Plugins/LLMAI/TestTvdb", {}],
             ["btnTestSearxng", "searxngTestResult", "Plugins/LLMAI/TestSearxng",
              function (v) { return { Url: ((v.querySelector("#txtSearXngUrl") || {}).value || "").trim(),
                                       Engines: ((v.querySelector("#txtSearXngEngines") || {}).value || "").trim() }; }]
            ].forEach(function (spec) {
                var btn = view.querySelector("#" + spec[0]);
                var res = view.querySelector("#" + spec[1]);
                if (!btn) return;
                var payloadSpec = spec[3];
                once(btn, "click", function () {
                    var payload = typeof payloadSpec === "function" ? payloadSpec(view) : payloadSpec;
                    testExternalService(btn, res, spec[2], payload);
                });
            });

            // Navigation par onglets + boutons « Réinitialiser » des prompts.
            // Indépendants de la config chargée — branchés dès le viewshow
            // (idempotents).
            makeTabs(view);
            wireResetPromptButtons(view);
            wireSaveMemoryCardButton(view);

            // Paires miroir du tableau de bord « Notifications & messages à
            // l'écran » : un même réglage (clé unique) affiché dans SA
            // section d'origine ET dans le tableau de bord. Chaque côté suit
            // l'autre en direct — « change » pour les cases, « input » pour
            // les champs numériques (la frappe compte même sans blur avant
            // sauvegarde, qui lit l'instance d'origine, toujours à jour).
            [["#chkNotifyRecommendations", "#chkNotifyRecommendationsN"],
             ["#chkLoginPopup", "#chkLoginPopupN"],
             ["#numLoginPopupSeconds", "#numLoginPopupSecondsN"],
             ["#chkTonightRecordingToast", "#chkTonightRecordingToastN"]
            ].forEach(function (pair) {
                var a = view.querySelector(pair[0]);
                var b = view.querySelector(pair[1]);
                if (!a || !b) return;
                var copy = function (src, dst) {
                    if (src.type === "checkbox") dst.checked = src.checked;
                    else dst.value = src.value;
                };
                var evs = a.type === "checkbox" ? ["change"] : ["input"];
                evs.forEach(function (ev) {
                    once(a, ev, function () { copy(a, b); });
                    once(b, ev, function () { copy(b, a); });
                });
            });

            // Filtre de recherche de la liste des chaînes.
            var chFilter = view.querySelector("#wlChannelsFilter");
            if (chFilter) {
                once(chFilter, "input", function () {
                    var q = (chFilter.value || "").toLowerCase();
                    var box = view.querySelector("#wlChannels");
                    if (!box) return;
                    box.querySelectorAll(".wlItem").forEach(function (item) {
                        var label = item.textContent || "";
                        item.style.display = (!q || label.toLowerCase().indexOf(q) >= 0) ? "" : "none";
                    });
                });
            }

            // Audit santé (v1.14.2 — run DÉTACHÉ) : le GET sans paramètre
            // démarre l'audit en tâche de fond et répond immédiatement
            // (Running=true). La page interroge ?Status=true toutes les 5 s et
            // affiche la progression (« Dose 3/7 — … ») ; quand le run
            // termine, la réponse Status porte le rapport frais (Outcome=ok)
            // ou l'erreur (Outcome=error). Fermer ou quitter la page
            // n'annule PLUS le run ; le single-flight côté serveur
            // absorbe les clics en rafale (un clic pendant un run renvoie
            // l'état en cours — la page reprend simplement le polling).
            var fmtAuditDate = function (iso) {
                if (!iso) return "";
                try { return new Date(iso).toLocaleString(); } catch (e) { return iso; }
            };
            var auditModeLabel = function (m) {
                return m === "deterministic"
                    ? i18n.t("cfg.audit.mode.deterministic")
                    : i18n.t("cfg.audit.mode.single");
            };
            // État de polling PORTÉ PAR LA VUE (expando) : le câblage est
            // unique (once) mais chaque ré-affichage recrée ces closures —
            // un timer armé par le chargement du N-ième affichage doit
            // rester arrêtable par le stopPolling branché au premier. Sans
            // ça, once() laisserait fuir les timers des affichages
            // suivants (le viewbeforehide du 1er ne voit que SES
            // variables de closure).
            var auditStopPolling = function () {
                if (view._llmaiAuditTimer) { clearInterval(view._llmaiAuditTimer); view._llmaiAuditTimer = null; }
            };
            // Quitter la vue coupe le POLLING, pas le run (détaché). Le fil
            // reprend au prochain chargement de la page (?Last=true porte
            // aussi l'état Running).
            once(view, "viewbeforehide", auditStopPolling);
            var auditSetBusy = function (busy) {
                var b = view.querySelector("#btnRunAudit");
                if (!b) return;
                b.disabled = busy;
                b.textContent = busy ? i18n.t("cfg.audit.running") : i18n.t("cfg.audit.run");
            };
            var auditShowMeta = function (text) {
                var el = view.querySelector("#auditReport");
                if (!el) return;
                el.style.display = "block";
                el.innerHTML = '<div class="auditMeta">' + esc(text) + '</div>';
            };
            var auditApplyStatus = function (st) {
                if (!st) return;
                var el = view.querySelector("#auditReport");
                if (st.Running) {
                    auditSetBusy(true);
                    auditShowMeta(i18n.t("cfg.audit.running") +
                        (st.Progress ? " — " + st.Progress : ""));
                    return;
                }
                // Terminé (ou jamais lancé) : couper le polling puis rendre.
                auditStopPolling();
                auditSetBusy(false);
                if (!el) return;
                if (st.Outcome === "ok" && st.LastReport) {
                    el.style.display = "block";
                    el.innerHTML = '<div class="auditMeta">' +
                        esc(i18n.t("cfg.audit.last",
                            fmtAuditDate(st.LastGeneratedAt),
                            auditModeLabel(st.LastMode))) +
                        '</div>' + renderMarkdown(st.LastReport);
                } else if (st.Outcome === "error") {
                    auditShowMeta(i18n.t("cfg.audit.failed") +
                        (st.Error ? " — " + st.Error : ""));
                }
                // Outcome null = aucun run détaché terminé : rien à faire
                // (la page affiche déjà le dernier rapport via ?Last=true).
            };
            var auditStartPolling = function () {
                view._llmaiAuditFails = 0;
                auditStopPolling();
                view._llmaiAuditTimer = setInterval(function () {
                    ApiClient.ajax({
                        url: ApiClient.getUrl("Plugins/LLMAI/Audit", { Status: "true" }),
                        type: "GET"
                    }).then(function (resp) {
                        return resp.json();
                    }).then(function (st) {
                        view._llmaiAuditFails = 0;
                        auditApplyStatus(st);
                    }, function () {
                        // Tolérance réseau : le run continue côté serveur ;
                        // après 5 échecs consécutifs on arrête l'interrogation (le
                        // rapport sera quand même persisté — rechargement de
                        // page pour le voir).
                        if (++view._llmaiAuditFails >= 5) auditStopPolling();
                    });
                }, 5000);
            };

            var runAuditBtn = view.querySelector("#btnRunAudit");
            if (runAuditBtn) {
                once(runAuditBtn, "click", function () {
                    var focus = (view.querySelector("#txtAuditFocus").value || "").trim();
                    var url = ApiClient.getUrl("Plugins/LLMAI/Audit", focus ? { Focus: focus } : {});

                    // Le run est détaché : le bouton repasse actif quand le
                    // polling voit la fin — l'usager peut naviguer sans tuer
                    // l'audit.
                    auditSetBusy(true);
                    auditShowMeta(i18n.t("cfg.audit.running"));

                    ApiClient.ajax({ url: url, type: "GET" }).then(function (resp) {
                        return resp.json();
                    }).then(function (data) {
                        if (!data || data.Enabled === false) {
                            auditSetBusy(false);
                            auditShowMeta(i18n.t("cfg.audit.disabled"));
                            return;
                        }
                        if (data.Error && !data.Running) {
                            // ex. accès non-admin
                            auditSetBusy(false);
                            auditShowMeta(data.Error);
                            return;
                        }
                        if (data.Running) {
                            // Démarré (ou déjà en cours — single-flight) : la
                            // progression puis le rapport arrivent par polling.
                            auditApplyStatus(data);
                            auditStartPolling();
                            return;
                        }
                        auditSetBusy(false);
                    }, function (err) {
                        auditSetBusy(false);
                        auditShowMeta(i18n.t("cfg.alert.saveError",
                            (err && err.statusText ? err.statusText : err)));
                    });
                });

                // Dernier rapport persisté : affiché PAR DÉFAUT au chargement
                // (GET ?Last=true, zéro LLM) ; le bouton ci-dessus
                // régénère et écrase. La réponse porte
                // AUSSI l'état du run détaché : un rechargement pendant un
                // audit reprend le fil (bouton occupé + polling). Best-effort :
                // échec réseau ou rapport absent = la zone reste masquée.
                var lastEl = view.querySelector("#auditReport");
                if (lastEl) {
                    ApiClient.ajax({
                        url: ApiClient.getUrl("Plugins/LLMAI/Audit", { Last: "true" }),
                        type: "GET"
                    }).then(function (resp) {
                        return resp.json();
                    }).then(function (data) {
                        if (!data) return;
                        if (data.Running) {
                            auditApplyStatus(data);
                            auditStartPolling();
                            return;
                        }
                        if (!data.LastReport) return;
                        lastEl.style.display = "block";
                        lastEl.innerHTML = '<div class="auditMeta">' +
                            esc(i18n.t("cfg.audit.last",
                                fmtAuditDate(data.LastGeneratedAt),
                                auditModeLabel(data.LastMode))) +
                            '</div>' + renderMarkdown(data.LastReport);
                    }, function () { /* pas de rapport : état d'origine */ });
                }
            }

            // Gestion bibliothèque (v2.10.0) : évaluation LLM des suppressions.
            // Même gabarit que l'audit : run DÉTACHÉ (single-flight serveur),
            // polling ?Status=true toutes les 5 s, quitter la page coupe le
            // polling pas le run. Les cartes sont revalidées côté serveur au
            // GET ?Last=true (chaque id re-résolu ; effacé/conservé = exclu).

            // (v2.16.1 — sélecteur de médiathèques exclues : le rendu vit au
            // scope module, pattern populateWhitelists — voir
            // populateLibReviewLibraries / collectLibReviewLibraries.)

            var lrvStopPolling = function () {
                if (view._llmaiLrvTimer) { clearInterval(view._llmaiLrvTimer); view._llmaiLrvTimer = null; }
            };
            once(view, "viewbeforehide", lrvStopPolling);
            var lrvSetBusy = function (busy) {
                var b = view.querySelector("#btnRunLibReview");
                if (!b) return;
                b.disabled = busy;
                b.textContent = busy ? i18n.t("cfg.libreview.running") : i18n.t("cfg.libreview.run");
            };
            var lrvShowStatus = function (text) {
                var el = view.querySelector("#libreviewStatus");
                if (!el) return;
                el.style.display = text ? "block" : "none";
                el.textContent = text || "";
            };
            var lrvFmtDate = function (iso) {
                if (!iso) return "";
                try { return new Date(iso).toLocaleString(); } catch (e) { return iso; }
            };
            // Rend les cartes à partir de la réponse (Items = DTO validés serveur).
            var lrvRenderCards = function (data) {
                var grid = view.querySelector("#librevGrid");
                var empty = view.querySelector("#librevEmpty");
                if (!grid) return;
                grid.innerHTML = "";
                var items = (data && data.Items) || [];
                // v2.12.0 — classement 3 sections : ordre delete → can_delete → keep
                // (rétro-compat : sans section = rapport < 2.12.0 → delete).
                var secOrder = { delete: 0, can_delete: 1, keep: 2 };
                var secOf = function (it) {
                    return secOrder[it.Section] != null ? it.Section : "delete";
                };
                items = items.slice().sort(function (a, b) {
                    return secOrder[secOf(a)] - secOrder[secOf(b)];
                });
                var secCounts = { delete: 0, can_delete: 0, keep: 0 };
                var secGo = { delete: 0, can_delete: 0, keep: 0 };
                items.forEach(function (it) {
                    secCounts[secOf(it)]++;
                    secGo[secOf(it)] += (it.SizeGb || 0);
                });
                if (empty) empty.style.display = items.length ? "none" : "block";
                // v2.13.0 — en-têtes de section : titre
                // numéroté + compteur + total Go (le « gain de place » réel de
                // chaque verdict) + règle en sous-texte grisé. Insérés au
                // changement de section (items déjà triés par secOf).
                var lastSec = null;
                items.forEach(function (it) {
                    var sec = secOf(it);
                    if (sec !== lastSec) {
                        lastSec = sec;
                        var sh = document.createElement("div");
                        sh.className = "librevSectionHeader librevSectionHeader-" + sec;
                        sh.setAttribute("data-sec-h", sec);
                        sh.textContent = i18n.t("cfg.libreview.sec.h." + sec, secCounts[sec], secGo[sec].toFixed(1));
                        var sd = document.createElement("div");
                        sd.className = "librevSectionDesc";
                        sd.setAttribute("data-sec-h", sec);
                        sd.textContent = i18n.t("cfg.libreview.sec.desc." + sec);
                        grid.appendChild(sh);
                        grid.appendChild(sd);
                    }
                    var card = document.createElement("div");
                    card.className = "librevCard";
                    card.setAttribute("data-id", it.Id || "");
                    card.setAttribute("data-sec", sec);
                    var kindBadge = it.Kind === "series" ? "📺" : (it.Kind === "movie" ? "🎬" : "🎞️");
                    var meta2 = (it.Kind === "series")
                        ? i18n.t("cfg.libreview.card.seriesMeta", it.EpisodeCount || 0, (it.SizeGb || 0).toFixed(1))
                        : ((it.SizeGb || 0).toFixed(1) + " Go · " + (it.DateAdded || ""));
                    // v2.11.2 — badge « jamais vu » / « vu le … » sur les films.
                    if (it.Kind === "movie") {
                        if (it.Unwatched) meta2 += " · " + i18n.t("cfg.libreview.card.unwatched");
                        else if (it.LastPlayed) meta2 += " · " + i18n.t("cfg.libreview.card.playedOn", it.LastPlayed);
                    }
                    if (it.Series) meta2 = it.Series + " · " + meta2;
                    // v2.10.6 — motifs (rating, année,
                    // statut, genres) sous la ligne méta.
                    var motifs = [];
                    if (it.CommunityRating != null) motifs.push("⭐ " + Number(it.CommunityRating).toFixed(1));
                    if (it.ProductionYear) motifs.push(String(it.ProductionYear));
                    if (it.Status) motifs.push(it.Status === "Ended" ? i18n.t("cfg.libreview.card.ended") : it.Status);
                    if (it.Genres && it.Genres.length) motifs.push(it.Genres.slice(0, 3).join(", "));
                    var top = document.createElement("div");
                    top.className = "librevTop";
                    if (it.ImageUrl) {
                        var img = document.createElement("img");
                        img.src = it.ImageUrl; img.alt = ""; img.loading = "lazy";
                        top.appendChild(img);
                    }
                    var head = document.createElement("div");
                    var t = document.createElement("div");
                    t.className = "librevTitle";
                    t.textContent = kindBadge + " " + (it.Name || "");
                    // v2.12.0 — pastille du verdict de classement (delete / can_delete / keep).
                    var chip = document.createElement("span");
                    chip.className = "librevChip librevChip-" + secOf(it);
                    chip.textContent = i18n.t("cfg.libreview.section." + secOf(it));
                    t.appendChild(chip);
                    var m = document.createElement("div");
                    m.className = "librevMeta2";
                    m.textContent = meta2;
                    head.appendChild(t); head.appendChild(m);
                    if (motifs.length) {
                        var mo = document.createElement("div");
                        mo.className = "librevMotifs";
                        mo.textContent = motifs.join(" · ");
                        head.appendChild(mo);
                    }
                    top.appendChild(head);
                    card.appendChild(top);
                    var r = document.createElement("div");
                    r.className = "librevReason";
                    r.textContent = "🤖 " + (it.Reason || "");
                    card.appendChild(r);
                    var actions = document.createElement("div");
                    actions.className = "librevActions";
                    var bDel = document.createElement("button");
                    bDel.type = "button";
                    bDel.className = "raised emby-button";
                    bDel.setAttribute("is", "emby-button");
                    bDel.textContent = i18n.t("cfg.libreview.card.delete");
                    var bKeep = document.createElement("button");
                    bKeep.type = "button";
                    bKeep.className = "raised emby-button";
                    bKeep.setAttribute("is", "emby-button");
                    bKeep.textContent = i18n.t("cfg.libreview.card.keep");
                    actions.appendChild(bDel); actions.appendChild(bKeep);
                    card.appendChild(actions);
                    grid.appendChild(card);

                    var fadeOut = function () {
                        card.classList.add("fading");
                        setTimeout(function () {
                            if (card.parentNode) card.parentNode.removeChild(card);
                            // v2.13.0 : purge l'en-tête d'une section vidée
                            // (dernière carte de la section supprimée/conservée).
                            var goneSec = card.getAttribute("data-sec");
                            if (goneSec && !grid.querySelector('.librevCard[data-sec="' + goneSec + '"]')) {
                                var heads = grid.querySelectorAll('[data-sec-h="' + goneSec + '"]');
                                for (var i = 0; i < heads.length; i++) {
                                    if (heads[i].parentNode) heads[i].parentNode.removeChild(heads[i]);
                                }
                            }
                            if (!grid.querySelector(".librevCard") && empty) empty.style.display = "block";
                        }, 420);
                    };
                    once(bDel, "click", function () {
                        bDel.disabled = true; bKeep.disabled = true;
                        ApiClient.ajax({
                            url: ApiClient.getUrl("Plugins/LLMAI/LibReviewDelete"),
                            type: "POST",
                            data: JSON.stringify({ ItemId: it.Id }),
                            contentType: "application/json"
                        }).then(function (resp) { return resp.json(); }).then(function (res) {
                            if (res && res.Status === "ok") { fadeOut(); lrvToast(i18n.t("cfg.libreview.deleted", it.Name || "")); }
                            else { bDel.disabled = false; bKeep.disabled = false; lrvToast((res && res.Error) || i18n.t("cfg.libreview.deleteFailed")); }
                        }, function () {
                            bDel.disabled = false; bKeep.disabled = false;
                            lrvToast(i18n.t("cfg.libreview.deleteFailed"));
                        });
                    });
                    once(bKeep, "click", function () {
                        bDel.disabled = true; bKeep.disabled = true;
                        ApiClient.ajax({
                            url: ApiClient.getUrl("Plugins/LLMAI/LibReviewKeep"),
                            type: "POST",
                            data: JSON.stringify({ ItemId: it.Id }),
                            contentType: "application/json"
                        }).then(function (resp) { return resp.json(); }).then(function (res) {
                            if (res && (res.Added || res.Added === false) && !res.Error) {
                                fadeOut(); lrvToast(i18n.t("cfg.libreview.kept", it.Name || ""));
                                // v2.13.5 — met à jour le compteur de l'onglet « Liste Conserver ».
                                if (res.Added && typeof view._llmaiLrvSetKeptCount === "function")
                                    view._llmaiLrvSetKeptCount((view._llmaiLrvKeptCount || 0) + 1);
                            }
                            else { bDel.disabled = false; bKeep.disabled = false; lrvToast((res && res.Error) || i18n.t("cfg.libreview.keepFailed")); }
                        }, function () {
                            bDel.disabled = false; bKeep.disabled = false;
                            lrvToast(i18n.t("cfg.libreview.keepFailed"));
                        });
                    });
                });
                if (data && data.GeneratedAt) {
                    lrvShowStatus(i18n.t("cfg.libreview.last",
                        lrvFmtDate(data.GeneratedAt),
                        items.length,
                        data.Candidates || 0,
                        data.KeptCount || 0) +
                        (items.length
                            ? " · " + i18n.t("cfg.libreview.sections", secCounts.delete, secCounts.can_delete, secCounts.keep)
                            : ""));
                }
            };
            var lrvToast = function (msg) {
                // Toast éphémère minimal (Dashboard.showToast si dispo, sinon status line).
                try {
                    if (window.Dashboard && typeof window.Dashboard.showToast === "function") {
                        window.Dashboard.showToast(msg);
                        return;
                    }
                } catch (e) { /* repli ci-dessous */ }
                lrvShowStatus(msg);
            };
            var lrvApplyStatus = function (st) {
                if (!st) return;
                if (st.Running) {
                    lrvSetBusy(true);
                    lrvShowStatus(st.Progress ? (i18n.t("cfg.libreview.running") + " — " + st.Progress) : i18n.t("cfg.libreview.running"));
                    return;
                }
                lrvStopPolling();
                lrvSetBusy(false);
                // v2.13.5 — le Status porte aussi KeptCount : resynchronise
                // le compteur de l'onglet « Liste Conserver ».
                if (typeof st.KeptCount === "number" && typeof view._llmaiLrvSetKeptCount === "function")
                    view._llmaiLrvSetKeptCount(st.KeptCount);
                if (st.Outcome === "ok") {
                    if (st.Items && st.Items.length !== undefined) {
                        lrvRenderCards(st);
                    } else {
                        // Le Status porte le rapport via FillLast côté serveur :
                        // s'il est vide, relire ?Last=true.
                        ApiClient.ajax({
                            url: ApiClient.getUrl("Plugins/LLMAI/LibReview", { Last: "true" }),
                            type: "GET"
                        }).then(function (resp) { return resp.json(); }).then(function (d) {
                            if (d && d.Items) lrvRenderCards(d);
                        }, function () { /* silencieux */ });
                    }
                } else if (st.Outcome === "error") {
                    lrvShowStatus(i18n.t("cfg.libreview.failed") + (st.Error ? " — " + st.Error : ""));
                }
            };
            var lrvStartPolling = function () {
                view._llmaiLrvFails = 0;
                lrvStopPolling();
                view._llmaiLrvTimer = setInterval(function () {
                    ApiClient.ajax({
                        url: ApiClient.getUrl("Plugins/LLMAI/LibReview", { Status: "true" }),
                        type: "GET"
                    }).then(function (resp) { return resp.json(); }).then(function (st) {
                        view._llmaiLrvFails = 0;
                        lrvApplyStatus(st);
                    }, function () {
                        if (++view._llmaiLrvFails >= 5) lrvStopPolling();
                    });
                }, 5000);
            };

            var runLrvBtn = view.querySelector("#btnRunLibReview");
            // Le bouton n'est actif que si la fonction est activée ET
            // enregistrée (on lit loadedCfg — resynchronisé à chaque
            // sauvegarde réussie, voir le handler submit plus bas — pas la
            // case courante du formulaire).
            view._llmaiSyncLrvBtn = function () {
                if (!runLrvBtn) return;
                // v2.13.3 — ne pas éteindre le bouton si un run est en cours
                // (lrvSetBusy l'a mis en « occupé » ; la resynchro post-charge
                // ne doit pas écraser cet état).
                if (view._llmaiLrvTimer) return;
                var on = !!(loadedCfg && loadedCfg.LibReviewEnabled);
                runLrvBtn.disabled = !on;
                runLrvBtn.title = on ? "" : i18n.t("cfg.libreview.disabled");
            };
            view._llmaiSyncLrvBtn();
            if (runLrvBtn) {
                once(runLrvBtn, "click", function () {
                    var brief = (view.querySelector("#txtLibReviewRunBrief").value || "").trim();
                    var url = ApiClient.getUrl("Plugins/LLMAI/LibReview", brief ? { Brief: brief } : {});
                    lrvSetBusy(true);
                    lrvShowStatus(i18n.t("cfg.libreview.running"));
                    ApiClient.ajax({ url: url, type: "GET" }).then(function (resp) {
                        return resp.json();
                    }).then(function (data) {
                        if (!data) { lrvSetBusy(false); return; }
                        if (data.Enabled === false) {
                            lrvSetBusy(false);
                            lrvShowStatus(data.Error || i18n.t("cfg.libreview.disabled"));
                            return;
                        }
                        if (data.Error && !data.Running) {
                            lrvSetBusy(false);
                            lrvShowStatus(data.Error);
                            return;
                        }
                        if (data.Running) {
                            lrvApplyStatus(data);
                            lrvStartPolling();
                            return;
                        }
                        lrvSetBusy(false);
                    }, function (err) {
                        lrvSetBusy(false);
                        lrvShowStatus(i18n.t("cfg.alert.saveError", (err && err.statusText ? err.statusText : err)));
                    });
                });

                // Dernier rapport filtré au chargement de la page (zéro LLM) ;
                // reprend aussi le fil si un run détaché tourne déjà.
                ApiClient.ajax({
                    url: ApiClient.getUrl("Plugins/LLMAI/LibReview", { Last: "true" }),
                    type: "GET"
                }).then(function (resp) { return resp.json(); }).then(function (data) {
                    if (!data) return;
                    if (data.Running) {
                        lrvApplyStatus(data);
                        lrvStartPolling();
                        return;
                    }
                    if (data.Items) lrvRenderCards(data);
                    if (typeof data.KeptCount === "number") lrvSetKeptCount(data.KeptCount);
                }, function () { /* pas de rapport : état d'origine */ });

                // v2.13.5 — sélecteur de vue « Rapport » ⇄ « Liste Conserver »
                // (même espace : un seul panneau affiché à la fois).
                var tabReport = view.querySelector("#librevTabReport");
                var tabKept = view.querySelector("#librevTabKept");
                var viewReport = view.querySelector("#librevViewReport");
                var viewKept = view.querySelector("#librevViewKept");
                var btnResetKept = view.querySelector("#btnResetKept");
                var keptList = view.querySelector("#librevKeptList");
                var keptEmpty = view.querySelector("#librevKeptEmpty");

                var lrvSetKeptCount = function (n) {
                    view._llmaiLrvKeptCount = n;
                    if (tabKept) tabKept.textContent = i18n.t("cfg.libreview.view.kept") + (n > 0 ? " (" + n + ")" : "");
                };
                view._llmaiLrvSetKeptCount = lrvSetKeptCount;

                var lrvShowView = function (which) {
                    var kept = which === "kept";
                    if (viewReport) viewReport.style.display = kept ? "none" : "";
                    if (viewKept) viewKept.style.display = kept ? "" : "none";
                    if (tabReport) tabReport.setAttribute("aria-pressed", kept ? "false" : "true");
                    if (tabKept) tabKept.setAttribute("aria-pressed", kept ? "true" : "false");
                    if (btnResetKept) btnResetKept.style.display = kept ? "" : "none";
                    if (kept) lrvLoadKept();
                };
                if (tabReport) once(tabReport, "click", function () { lrvShowView("report"); });
                if (tabKept) once(tabKept, "click", function () { lrvShowView("kept"); });

                // Charge la liste « Conserver » re-résolue côté serveur
                // (?Kept=true purge aussi les ids d'items supprimés).
                var lrvLoadKept = function () {
                    if (!keptList) return;
                    keptList.innerHTML = "";
                    if (keptEmpty) keptEmpty.style.display = "none";
                    ApiClient.ajax({
                        url: ApiClient.getUrl("Plugins/LLMAI/LibReview", { Kept: "true" }),
                        type: "GET"
                    }).then(function (resp) { return resp.json(); }).then(function (data) {
                        if (!data) return;
                        var items = data.KeptItems || [];
                        lrvSetKeptCount(typeof data.KeptCount === "number" ? data.KeptCount : items.length);
                        if (data.KeptPurged > 0)
                            lrvToast(i18n.t("cfg.libreview.kept.purged", data.KeptPurged));
                        if (!items.length) {
                            if (keptEmpty) keptEmpty.style.display = "block";
                            return;
                        }
                        items.forEach(function (it) {
                            var row = document.createElement("div");
                            row.className = "librevKeptRow";
                            row.setAttribute("data-id", it.Id || "");
                            if (it.ImageUrl) {
                                var img = document.createElement("img");
                                img.src = it.ImageUrl; img.alt = ""; img.loading = "lazy";
                                row.appendChild(img);
                            }
                            var txt = document.createElement("div");
                            txt.style.flex = "1 1 auto";
                            txt.style.minWidth = "0";
                            var t = document.createElement("div");
                            t.className = "librevKeptTitle";
                            t.textContent = (it.Kind === "series" ? "📺 " : (it.Kind === "movie" ? "🎬 " : "🎞️ ")) + (it.Name || "");
                            var m = document.createElement("div");
                            m.className = "librevKeptMeta";
                            m.textContent = (it.Series ? it.Series + " · " : "") +
                                ((it.EpisodeCount || 0) > 0
                                    ? i18n.t("cfg.libreview.card.seriesMeta", it.EpisodeCount, (it.SizeGb || 0).toFixed(1))
                                    : (it.SizeGb || 0).toFixed(1) + " Go");
                            txt.appendChild(t); txt.appendChild(m);
                            row.appendChild(txt);
                            var b = document.createElement("button");
                            b.type = "button";
                            b.className = "raised emby-button";
                            b.setAttribute("is", "emby-button");
                            b.textContent = i18n.t("cfg.libreview.kept.remove");
                            row.appendChild(b);
                            keptList.appendChild(row);
                            once(b, "click", function () {
                                b.disabled = true;
                                ApiClient.ajax({
                                    url: ApiClient.getUrl("Plugins/LLMAI/LibReviewUnkeep"),
                                    type: "POST",
                                    data: JSON.stringify({ ItemId: it.Id }),
                                    contentType: "application/json"
                                }).then(function (resp) { return resp.json(); }).then(function (res) {
                                    if (res && res.Removed) {
                                        row.classList.add("fading");
                                        setTimeout(function () {
                                            if (row.parentNode) row.parentNode.removeChild(row);
                                            lrvSetKeptCount(res.KeptCount || 0);
                                            if (!keptList.querySelector(".librevKeptRow") && keptEmpty) keptEmpty.style.display = "block";
                                        }, 300);
                                        lrvToast(i18n.t("cfg.libreview.kept.removed", it.Name || ""));
                                    } else {
                                        b.disabled = false;
                                        lrvToast((res && res.Error) || i18n.t("cfg.libreview.kept.removeFailed"));
                                    }
                                }, function () {
                                    b.disabled = false;
                                    lrvToast(i18n.t("cfg.libreview.kept.removeFailed"));
                                });
                            });
                        });
                    }, function () { /* silencieux : liste vide affichée */ });
                };
                if (btnResetKept) once(btnResetKept, "click", function () {
                    if (!window.confirm(i18n.t("cfg.libreview.kept.reset.confirm"))) return;
                    btnResetKept.disabled = true;
                    ApiClient.ajax({
                        url: ApiClient.getUrl("Plugins/LLMAI/LibReviewResetKept"),
                        type: "POST",
                        data: "{}",
                        contentType: "application/json"
                    }).then(function (resp) { return resp.json(); }).then(function (res) {
                        btnResetKept.disabled = false;
                        if (res && res.Ok) {
                            lrvSetKeptCount(0);
                            if (keptList) keptList.innerHTML = "";
                            if (keptEmpty) keptEmpty.style.display = "block";
                            lrvToast(i18n.t("cfg.libreview.kept.reset.done", res.RemovedCount || 0));
                        } else {
                            lrvToast((res && res.Error) || i18n.t("cfg.libreview.kept.resetFailed"));
                        }
                    }, function () {
                        btnResetKept.disabled = false;
                        lrvToast(i18n.t("cfg.libreview.kept.resetFailed"));
                    });
                });

            }

            // Atelier de langues (v1.17.0) : couverture d'un code de langue +
            // génération DÉTACHÉE via GET /Plugins/LLMAI/I18nGenerate
            // (?Lang=es&Mode=full|missing|skipped — mêmes conventions que
            // l'audit : single-flight, clics absorbés, polling ?Status=true
            // toutes les 5 s ; quitter la page coupe le polling, pas le run ;
            // endpoint 404 → message « mise à jour requise », sur un serveur plus ancien). La couverture lit la base chaude
            // (?base=1) et la diff usager (?missing=1&lang=xx) — deux GET
            // existants dès v1.16.0.
            var i18nGenStopPolling = function () {
                if (view._llmaiI18nTimer) { clearInterval(view._llmaiI18nTimer); view._llmaiI18nTimer = null; }
            };
            // Même convention expando que l'audit : le timer vit sur la vue
            // pour rester arrêtable par le viewbeforehide branché en once().
            once(view, "viewbeforehide", i18nGenStopPolling);
            var i18nGenSetBusy = function (busy) {
                var b = view.querySelector("#btnRunI18n");
                if (!b) return;
                b.disabled = busy;
                b.textContent = busy ? i18n.t("cfg.i18n.running") : i18n.t("cfg.i18n.run");
            };
            var i18nLangValue = function () {
                var el = view.querySelector("#txtI18nLang");
                var v = ((el && el.value) || "").trim().toLowerCase();
                return /^[a-z]{2,3}$/.test(v) ? v : "";
            };
            var i18nShowMeta = function (text) {
                var el = view.querySelector("#divI18nRun");
                if (!el) return;
                el.style.display = "block";
                el.innerHTML = '<div class="auditMeta">' + esc(text) + '</div>';
            };
            // Couverture : totaux = base chaude ; manquantes = diff usager.
            // Les 3 familles sont indépendantes — un échec de GET n'empêche
            // pas la lecture (fail-open symétrique des endpoints).
            var i18nCoverageRefresh = function () {
                var el = view.querySelector("#divI18nCoverage");
                if (!el) return;
                var lang = i18nLangValue();
                if (!lang) { el.style.display = "none"; el.textContent = ""; return; }
                el.style.display = "block";
                el.textContent = i18n.t("cfg.i18n.loading");
                ApiClient.ajax({
                    url: ApiClient.getUrl("Plugins/LLMAI/I18n", { base: "1" }),
                    type: "GET"
                }).then(function (r) { return r.json(); }).then(function (base) {
                    return ApiClient.ajax({
                        url: ApiClient.getUrl("Plugins/LLMAI/I18n", { missing: "1", lang: lang }),
                        type: "GET"
                    }).then(function (r2) { return r2.json(); }).then(function (miss) {
                        var bEn = (base && base.en) || {};
                        var mLang = (miss && miss[lang]) || {};
                        var fams = ["web", "server", "ext"];
                        var parts = [lang], missingTotal = 0;
                        for (var i = 0; i < fams.length; i++) {
                            var bF = bEn[fams[i]] || {}, mF = mLang[fams[i]] || {};
                            var total = Object.keys(bF).length;
                            var missing = Object.keys(mF).length;
                            missingTotal += missing;
                            parts.push(total - missing, total);
                        }
                        parts.push(missingTotal);
                        el.textContent = i18n.t("cfg.i18n.coverage",
                            parts[0], parts[1], parts[2], parts[3], parts[4], parts[5], parts[6], parts[7]);
                    });
                }, function () {
                    el.textContent = i18n.t("cfg.i18n.coverage.err");
                });
            };
            var i18nLangTimer = null;
            var i18nLangEl = view.querySelector("#txtI18nLang");
            if (i18nLangEl) {
                once(i18nLangEl, "input", function () {
                    if (i18nLangTimer) clearTimeout(i18nLangTimer);
                    i18nLangTimer = setTimeout(i18nCoverageRefresh, 400);
                });
            }
            var i18nApplyStatus = function (st) {
                if (!st) return;
                if (st.Running) {
                    i18nGenSetBusy(true);
                    i18nShowMeta(i18n.t("cfg.i18n.running") +
                        (st.Progress ? " — " + st.Progress : ""));
                    return;
                }
                // Terminé (ou jamais lancé) : couper le polling puis rendre.
                i18nGenStopPolling();
                i18nGenSetBusy(false);
                if (st.Outcome === "ok") {
                    i18nShowMeta(i18n.t("cfg.i18n.done") +
                        (st.LastGeneratedAt ? " — " + fmtAuditDate(st.LastGeneratedAt) : ""));
                    i18nCoverageRefresh(); // la couverture a changé
                    var rep = view.querySelector("#divI18nReport");
                    if (rep && st.Report) {
                        rep.style.display = "block";
                        rep.innerHTML = '<div class="auditMeta">' +
                            esc(i18n.t("cfg.i18n.last", fmtAuditDate(st.LastGeneratedAt))) +
                            '</div>' + renderMarkdown(st.Report);
                    }
                } else if (st.Outcome === "error") {
                    i18nShowMeta(i18n.t("cfg.i18n.failed") +
                        (st.Error ? " — " + st.Error : ""));
                }
            };
            var i18nGenStartPolling = function () {
                view._llmaiI18nFails = 0;
                i18nGenStopPolling();
                view._llmaiI18nTimer = setInterval(function () {
                    ApiClient.ajax({
                        url: ApiClient.getUrl("Plugins/LLMAI/I18nGenerate", { Status: "true" }),
                        type: "GET"
                    }).then(function (resp) {
                        return resp.json();
                    }).then(function (st) {
                        view._llmaiI18nFails = 0;
                        i18nApplyStatus(st);
                    }, function () {
                        // Tolérance réseau : le run continue côté serveur ;
                        // après 5 échecs consécutifs on arrête l'interrogation.
                        if (++view._llmaiI18nFails >= 5) i18nGenStopPolling();
                    });
                }, 5000);
            };
            var runI18nBtn = view.querySelector("#btnRunI18n");
            if (runI18nBtn) {
                once(runI18nBtn, "click", function () {
                    var lang = i18nLangValue();
                    if (!lang) {
                        i18nShowMeta(i18n.t("cfg.i18n.lang.invalid"));
                        return;
                    }
                    var mode = (view.querySelector("#selI18nMode").value || "missing");
                    i18nGenSetBusy(true);
                    i18nShowMeta(i18n.t("cfg.i18n.running"));
                    ApiClient.ajax({
                        url: ApiClient.getUrl("Plugins/LLMAI/I18nGenerate", { Lang: lang, Mode: mode }),
                        type: "GET"
                    }).then(function (resp) {
                        return resp.json();
                    }).then(function (data) {
                        if (!data) { i18nGenSetBusy(false); return; }
                        if (data.Error && !data.Running) {
                            // ex. code de langue refusé, généré en cours
                            i18nGenSetBusy(false);
                            i18nShowMeta(data.Error);
                            return;
                        }
                        i18nApplyStatus(data);
                        if (data.Running) i18nGenStartPolling();
                    }, function (err) {
                        i18nGenSetBusy(false);
                        var st = err && (err.status || err.statusCode);
                        i18nShowMeta(st === 404
                            ? i18n.t("cfg.i18n.endpoint.missing")
                            : i18n.t("cfg.alert.saveError",
                                (err && err.statusText ? err.statusText : err)));
                    });
                });

                // Reprise du fil (rechargement pendant un run) : l'état du
                // run détaché se relit sans effet de bord (?Status=true) —
                // endpoint absent sur un serveur plus ancien → silence.
                ApiClient.ajax({
                    url: ApiClient.getUrl("Plugins/LLMAI/I18nGenerate", { Status: "true" }),
                    type: "GET"
                }).then(function (resp) {
                    return resp.json();
                }).then(function (st) {
                    if (st && st.Running) {
                        i18nApplyStatus(st);
                        i18nGenStartPolling();
                    }
                }, function () { /* endpoint absent (serveur plus ancien) : silence */ });

                // Couverture immédiate si un code est déjà mémorisé.
                if (i18nLangValue()) i18nCoverageRefresh();
            }

            // File de régularisation cross-kind : GET /Plugins/LLMAI/CrossKindQueue
            // (chargée au viewshow + bouton), dialogue natif <dialog> pour
            // choisir la destination ou convertir sur place, POST
            // /Plugins/LLMAI/CrossKindRegularize (copie vérifiée SANS
            // suppression — l'original reste en place, l'usager le retire
            // ensuite) ou POST /Plugins/LLMAI/CrossKindConvert (renommage sur
            // place du dossier DVR), puis scan bibliothèque Emby déclenché
            // côté client après un succès. La file relit la fiche TMDB de
            // chaque item (titre/année pour le nommage) : quelques requêtes
            // par item, la zone affiche un état de chargement.
            var ckListEl = view.querySelector("#crossKindList");
            if (ckListEl) {
                var ckLibs = [];
                // Séparateur natif de l'HÔTE (fourni par l'endpoint Libraries —
                // le serveur peut être Windows : '\' n'est PAS '/' ; un serveur
                // Linux reste '/'). Repli : déduit du chemin lui-même.
                var ckSep = "";
                var ckJoin = function (libPath, folder) {
                    var sep = ckSep || ((libPath || "").indexOf("\\") >= 0 ? "\\" : "/");
                    return String(libPath || "").replace(/[\/\\]+$/, "") + sep + (folder || "");
                };
                var ckEntry = null;
                var ckDlg = view.querySelector("#dlgCrossKind");
                var ckShowIgnoredEl = view.querySelector("#chkCkShowIgnored");

                var ckKindLabel = function (kind) {
                    return kind === "movie" ? i18n.t("cfg.crosskind.kind.movie")
                                            : i18n.t("cfg.crosskind.kind.series");
                };
                var ckStatusHtml = function (e) {
                    var badges = "";
                    if (e.Suspected)
                        badges += '<span class="ckBadge ckSuspect">' +
                            esc(i18n.t("cfg.crosskind.status.suspect")) + '</span>';
                    if (e.Regularized)
                        badges += '<span class="ckBadge ckDone">' +
                            esc(i18n.t("cfg.crosskind.status.done")) + '</span>';
                    if (e.Ignored)
                        badges += '<span class="ckBadge ckIgnored">' +
                            esc(i18n.t("cfg.crosskind.status.ignored")) + '</span>';
                    return badges || ('<span class="ckBadge">' +
                        esc(i18n.t("cfg.crosskind.status.pending")) + '</span>');
                };
                // Suspect : tag not-found + dossier dans le répertoire DVR —
                // la sonde du type opposé (égalité exacte du titre) peut avoir
                // accroché une fiche ; sinon œuvre absente de TMDB.
                var ckEvidence = function (e) {
                    var base = i18n.t("cfg.crosskind.evidence.base");
                    if ((e.FicheYear || 0) > 0)
                        return base + " " + i18n.t("cfg.crosskind.evidence.fiche",
                            ckKindLabel(e.FicheKind), e.FicheTitle || "?", e.FicheYear);
                    return base + " " + i18n.t("cfg.crosskind.evidence.nofiche");
                };
                var ckRowHtml = function (e) {
                    var line = e.Suspected
                        ? esc(ckEvidence(e))
                        : esc(i18n.t("cfg.crosskind.cross",
                            ckKindLabel(e.FicheKind), ckKindLabel(e.ItemKind)));
                    var target = esc(i18n.t("cfg.crosskind.target",
                        e.SuggestedFolder || "?", e.SuggestedFile || "?"));
                    var paths = (e.SourceFiles || []).map(esc).join("<br>");
                    return '<div class="ckItem">' +
                        '<b>' + esc(e.Name || "?") + '</b>' + ckStatusHtml(e) +
                        '<div class="fieldDescription">' + line + '<br>' + target + '</div>' +
                        (paths ? '<div class="ckPaths">' + paths + '</div>' : '') +
                        '<div style="margin-top:0.5em;">' +
                        '<button is="emby-button" type="button" class="raised btnCkRegularize" data-ck="' +
                        esc(e.ItemId) + '">' + esc(i18n.t("cfg.crosskind.regularize")) + '</button>' +
                        '<button is="emby-button" type="button" class="btnCkIgnore" data-ck="' +
                        esc(e.ItemId) + '" data-ignore="' + (e.Ignored ? "0" : "1") + '">' +
                        esc(e.Ignored ? i18n.t("cfg.crosskind.unignore")
                                      : i18n.t("cfg.crosskind.ignore")) +
                        '</button>' +
                        '</div></div>';
                };
                var ckLastItems = [];
                var ckRender = function (entries) {
                    ckLastItems = entries || [];
                    if (ckLastItems.length === 0) {
                        ckListEl.innerHTML = '<div class="fieldDescription">' +
                            esc(i18n.t("cfg.crosskind.queue.empty")) + '</div>';
                        return;
                    }
                    ckListEl.innerHTML = ckLastItems.map(ckRowHtml).join("");
                };
                var ckLoad = function () {
                    ckListEl.innerHTML = '<div class="fieldDescription">' +
                        esc(i18n.t("cfg.crosskind.queue.loading")) + '</div>';
                    ApiClient.ajax({
                        url: ApiClient.getUrl("Plugins/LLMAI/CrossKindQueue", {
                            IncludeIgnored: ckShowIgnoredEl ? !!ckShowIgnoredEl.checked : false
                        }),
                        type: "GET"
                    }).then(function (resp) { return resp.json(); }).then(function (data) {
                        if (data && data.Error) {
                            ckListEl.innerHTML = '<div class="fieldDescription">' +
                                esc(data.Error) + '</div>';
                            return;
                        }
                        ckRender(data && data.Items);
                    }, function () {
                        ckListEl.innerHTML = '<div class="fieldDescription">' +
                            esc(i18n.t("cfg.crosskind.queue.err")) + '</div>';
                    });
                };

                var ckBtn = view.querySelector("#btnCrossKindRefresh");
                if (ckBtn) once(ckBtn, "click", ckLoad);
                if (ckShowIgnoredEl) once(ckShowIgnoredEl, "change", ckLoad);

                // Bibliothèques (une fois par affichage de la page) — le
                // dialogue les liste, triées : films d'abord (cas principal),
                // puis séries, puis le reste.
                ApiClient.ajax({
                    url: ApiClient.getUrl("Plugins/LLMAI/CrossKindLibraries"),
                    type: "GET"
                }).then(function (resp) { return resp.json(); }).then(function (data) {
                    if (!data || data.Error) return;
                    ckSep = data.Separator || "";
                    ckLibs = (data.Libraries || []).filter(function (l) {
                        return l && l.Paths && l.Paths.length > 0;
                    }).sort(function (a, b) {
                        var d = (a.Type === "movies" ? 0 : 1) - (b.Type === "movies" ? 0 : 1);
                        if (d !== 0) return d;
                        return (a.Name || "").localeCompare(b.Name || "");
                    });
                }, function () { /* best-effort : la saisie libre reste possible */ });

                if (ckDlg) {
                    var ckFolderEl = ckDlg.querySelector("#ckDlgFolder");
                    var ckFileEl = ckDlg.querySelector("#ckDlgFile");
                    var ckLibEl = ckDlg.querySelector("#ckDlgLib");
                    var ckResultEl = ckDlg.querySelector("#ckDlgResult");
                    var ckGoBtn = ckDlg.querySelector("#ckDlgGo");
                    var ckConvertBoxEl = ckDlg.querySelector("#ckConvertBox");
                    var ckNameEl = ckDlg.querySelector("#ckDlgName");
                    var ckTvshowEl = ckDlg.querySelector("#ckDlgTvshow");
                    var ckConvertBtn = ckDlg.querySelector("#ckDlgConvert");

                    // La liste des bibliothèques : « Nom (type) » — la valeur
                    // porte l'indice dans ckLibs. Filtrées selon le type visé
                    // par l'entrée (movies / tvshows / mixte). La bibliothèque
                    // contenant la racine DVR est étiquetée « DVR » (rétention).
                    var ckFillLibs = function () {
                        if (!ckLibEl) return;
                        var kind = ckEntry ? ckEntry.FicheKind : "movie";
                        var opts = ['<option value="">—</option>'];
                        for (var i = 0; i < ckLibs.length; i++) {
                            var l = ckLibs[i];
                            var ok = !l.Type ||
                                (kind === "movie" && l.Type === "movies") ||
                                (kind === "series" && l.Type === "tvshows");
                            if (!ok) continue;
                            opts.push('<option value="' + i + '">' +
                                esc(l.Name || "?") +
                                (l.Type ? " (" + esc(l.Type) + ")" : " (mixte)") +
                                (l.IsDvr ? " — DVR" : "") +
                                " — " + esc(l.Paths[0]) + '</option>');
                        }
                        ckLibEl.innerHTML = opts.join("");
                    };

                    var ckOpen = function (entry) {
                        ckEntry = entry;
                        var titleEl = ckDlg.querySelector("#ckDlgTitle");
                        var srcEl = ckDlg.querySelector("#ckDlgSources");
                        if (titleEl) titleEl.textContent = i18n.t("cfg.crosskind.dialog.title", entry.Name || "?");
                        if (srcEl) {
                            var list = (entry.SourceFiles || []).map(esc).join("<br>");
                            srcEl.innerHTML = esc(i18n.t("cfg.crosskind.dialog.sources")) +
                                ' <span style="font-family:monospace;">' + list + '</span>';
                        }
                        if (ckFileEl) ckFileEl.value = entry.SuggestedFile || "";
                        // Conversion sur place : boîte affichée seulement si
                        // l'entrée est convertible (série DVR avec tvshow.nfo).
                        // Nom cible prérempli avec la suggestion « Titre (Année) ».
                        if (ckConvertBoxEl) ckConvertBoxEl.style.display = entry.Convertible ? "block" : "none";
                        if (ckNameEl) ckNameEl.value = entry.SuggestedFolder || "";
                        if (ckTvshowEl) ckTvshowEl.checked = true;
                        if (ckResultEl) { ckResultEl.style.display = "none"; ckResultEl.textContent = ""; }

                        // Suggestion de dossier : la première bibliothèque du
                        // type visé (fiche film → movies, fiche série →
                        // tvshows), sinon la première mixte, sinon la première.
                        var want = (ckEntry && ckEntry.FicheKind === "series") ? "tvshows" : "movies";
                        var sel = -1;
                        for (var i = 0; i < ckLibs.length; i++) {
                            if (ckLibs[i].Type === want) { sel = i; break; }
                        }
                        if (sel < 0) {
                            for (var j = 0; j < ckLibs.length; j++) {
                                if (!ckLibs[j].Type) { sel = j; break; } // mixte
                            }
                        }
                        if (sel < 0 && ckLibs.length > 0) sel = 0;
                        ckFillLibs();
                        if (ckLibEl) ckLibEl.value = sel >= 0 ? String(sel) : "";
                        if (ckFolderEl && sel >= 0) {
                            ckFolderEl.value = ckJoin(ckLibs[sel].Paths[0], entry.SuggestedFolder);
                        }
                        ckDlg.showModal();
                    };

                    if (ckLibEl) {
                        once(ckLibEl, "change", function () {
                            if (!ckEntry) return;
                            var idx = parseInt(ckLibEl.value, 10);
                            if (isNaN(idx) || !ckLibs[idx]) return;
                            ckFolderEl.value = ckJoin(ckLibs[idx].Paths[0], ckEntry.SuggestedFolder);
                        });
                    }

                    once(ckDlg.querySelector("#ckDlgCancel"), "click", function () {
                        ckDlg.close();
                    });

                    once(ckGoBtn, "click", function () {
                        if (!ckEntry) return;
                        var folder = (ckFolderEl.value || "").trim();
                        var file = (ckFileEl.value || "").trim();
                        if (!folder) {
                            if (ckResultEl) {
                                ckResultEl.style.display = "block";
                                ckResultEl.textContent = i18n.t("cfg.crosskind.dialog.needfolder");
                            }
                            return;
                        }
                        ckGoBtn.disabled = true;
                        var prevLabel = ckGoBtn.textContent;
                        ckGoBtn.textContent = i18n.t("cfg.crosskind.copying");
                        if (ckResultEl) { ckResultEl.style.display = "block"; ckResultEl.textContent = "…"; }

                        ApiClient.ajax({
                            url: ApiClient.getUrl("Plugins/LLMAI/CrossKindRegularize"),
                            type: "POST",
                            data: JSON.stringify({
                                ItemId: ckEntry.ItemId,
                                TargetFolder: folder,
                                TargetFile: file
                            }),
                            contentType: "application/json",
                            dataType: "json"
                        }).then(function (data) {
                            ckGoBtn.disabled = false;
                            ckGoBtn.textContent = prevLabel;
                            if (!data) data = {};
                            if (data.Error) {
                                if (ckResultEl) ckResultEl.textContent = data.Error;
                                return;
                            }
                            var nCopied = (data.Copied || []).length;
                            var nSkipped = (data.Skipped || []).length;
                            var nFailed = (data.Failed || []).length;
                            if (ckResultEl) {
                                var msg = i18n.t("cfg.crosskind.done", nCopied, nSkipped, nFailed);
                                var lines = (data.Copied || []).concat(data.Skipped || [], data.Failed || []);
                                ckResultEl.textContent = msg +
                                    (lines.length ? "\n" + lines.join("\n") : "") +
                                    (data.Warning ? "\n\n⚠ " + data.Warning : "") +
                                    // Consigne de nettoyage : uniquement si aucun
                                    // échec (ne jamais inviter à supprimer
                                    // l'original quand la copie a raté).
                                    (nFailed > 0
                                        ? "\n\n⚠ " + i18n.t("cfg.crosskind.failedNote")
                                        : "\n\n" + i18n.t("cfg.crosskind.finalize"));
                            }
                            // Scan bibliothèque : Emby importe la copie sous
                            // le type de la bibliothèque cible. Best-effort.
                            ApiClient.ajax({
                                url: ApiClient.getUrl("Library/Refresh"),
                                type: "POST"
                            }).then(function () { /* scan déclenché */ }, function () { /* silencieux */ });
                            ckLoad(); // rafraîchit la file (statut « copie faite »)
                        }, function (err) {
                            ckGoBtn.disabled = false;
                            ckGoBtn.textContent = prevLabel;
                            if (ckResultEl) {
                                ckResultEl.textContent = i18n.t("cfg.crosskind.dialog.err",
                                    (err && err.statusText ? err.statusText : err));
                            }
                        });
                    });

                    // Conversion sur place : renommage du dossier DVR (dossier,
                    // vidéo, .nfo, poster), réécriture des .nfo en racine
                    // <movie>, suppression opt-in de tvshow.nfo. Le serveur
                    // rollback l'état initial au moindre échec.
                    if (ckConvertBtn) {
                        once(ckConvertBtn, "click", function () {
                            if (!ckEntry) return;
                            var name = ((ckNameEl && ckNameEl.value) || "").trim();
                            if (!name) {
                                if (ckResultEl) {
                                    ckResultEl.style.display = "block";
                                    ckResultEl.textContent = i18n.t("cfg.crosskind.convert.needname");
                                }
                                return;
                            }
                            ckConvertBtn.disabled = true;
                            var prevLabel = ckConvertBtn.textContent;
                            ckConvertBtn.textContent = i18n.t("cfg.crosskind.convert.busy");
                            if (ckResultEl) { ckResultEl.style.display = "block"; ckResultEl.textContent = "…"; }

                            ApiClient.ajax({
                                url: ApiClient.getUrl("Plugins/LLMAI/CrossKindConvert"),
                                type: "POST",
                                data: JSON.stringify({
                                    ItemId: ckEntry.ItemId,
                                    TargetName: name,
                                    DeleteTvshowNfo: ckTvshowEl ? !!ckTvshowEl.checked : true
                                }),
                                contentType: "application/json",
                                dataType: "json"
                            }).then(function (data) {
                                ckConvertBtn.disabled = false;
                                ckConvertBtn.textContent = prevLabel;
                                if (!data) data = {};
                                if (data.Error) {
                                    if (ckResultEl) ckResultEl.textContent = data.Error;
                                    return;
                                }
                                var nRenamed = (data.Renamed || []).length;
                                var nDeleted = (data.Deleted || []).length;
                                var nFailed = (data.Failed || []).length;
                                if (ckResultEl) {
                                    var lines = (data.Renamed || []).concat(data.Deleted || [], data.Failed || []);
                                    ckResultEl.textContent = i18n.t("cfg.crosskind.convert.done",
                                        nRenamed, nDeleted, nFailed) +
                                        (lines.length ? "\n" + lines.join("\n") : "") +
                                        (data.Warning ? "\n\n⚠ " + data.Warning : "") +
                                        // Consigne uniquement si aucun échec (l'état
                                        // a été restauré sinon).
                                        (nFailed > 0
                                            ? "\n\n⚠ " + i18n.t("cfg.crosskind.convert.failedNote")
                                            : "\n\n" + i18n.t("cfg.crosskind.convert.finalize"));
                                }
                                // Scan bibliothèque : Emby ré-importe le dossier
                                // renommé sous le bon type. Best-effort.
                                ApiClient.ajax({
                                    url: ApiClient.getUrl("Library/Refresh"),
                                    type: "POST"
                                }).then(function () { /* scan déclenché */ }, function () { /* silencieux */ });
                                ckLoad(); // rafraîchit la file (l'item disparaîtra au rescan)
                            }, function (err) {
                                ckConvertBtn.disabled = false;
                                ckConvertBtn.textContent = prevLabel;
                                if (ckResultEl) {
                                    ckResultEl.textContent = i18n.t("cfg.crosskind.convert.err",
                                        (err && err.statusText ? err.statusText : err));
                                }
                            });
                        });
                    }
                }

                // Ignorer / réafficher une entrée (tag llmai-cross-kind-ignored)
                // puis recharger la file.
                var ckToggleIgnore = function (id, ignore) {
                    ApiClient.ajax({
                        url: ApiClient.getUrl("Plugins/LLMAI/CrossKindIgnore"),
                        type: "POST",
                        data: JSON.stringify({ ItemId: id, Ignored: ignore }),
                        contentType: "application/json",
                        dataType: "json"
                    }).then(function () { ckLoad(); }, function () { ckLoad(); });
                };

                // Délégation des clics : « Régulariser… » ouvre le dialogue avec
                // l'entrée correspondante ; « Ignorer / Ne plus ignorer » bascule
                // le tag et recharge la file.
                once(ckListEl, "click", function (e) {
                    var btn = e.target && e.target.closest ? e.target.closest(".btnCkRegularize") : null;
                    if (btn && ckDlg) {
                        var id = btn.getAttribute("data-ck");
                        var entry = (ckLastItems || []).filter(function (x) {
                            return x.ItemId === id;
                        })[0];
                        if (entry) ckOpen(entry);
                        return;
                    }
                    var ig = e.target && e.target.closest ? e.target.closest(".btnCkIgnore") : null;
                    if (ig) {
                        ckToggleIgnore(ig.getAttribute("data-ck"),
                            ig.getAttribute("data-ignore") === "1");
                    }
                });

                // Chargement au viewshow : la file se lit d'elle-même (quelques
                // requêtes TMDB par item côté serveur — l'état de chargement
                // s'affiche d'abord). Le bouton la recharge à la demande.
                ckLoad();
            }

            // Sources nouveautés : bouton « Tester les sources » — scrappe
            // les lignes ÉDITÉES du champ (non enregistrées) via le service
            // TestNewReleaseSources (admin côté serveur) et affiche une
            // ligne de diagnostic par source. textContent seul : le contenu
            // vient du web.
            var testSourcesBtn = view.querySelector("#btnTestNewReleases");
            if (testSourcesBtn) {
                once(testSourcesBtn, "click", function () {
                    testNewReleaseSources(view, testSourcesBtn,
                        view.querySelector("#newReleaseTestResult"));
                });
            }

            // Traduction des genres (IA) : GET /Plugins/LLMAI/GenreProposals
            // (détection + LLM, lecture seule) puis POST
            // /Plugins/LLMAI/GenreApply des mappages cochés. Admin-only côté
            // serveur (la page de config est déjà un contexte admin).
            var genreAnalyzeBtn = view.querySelector("#btnGenreAnalyze");
            if (genreAnalyzeBtn) {
                once(genreAnalyzeBtn, "click", function () {
                    var infoEl = view.querySelector("#genreProposalsInfo");
                    var listEl = view.querySelector("#genreProposals");
                    var suggestLabelEl = view.querySelector("#genreSuggestLabel");
                    var suggestEl = view.querySelector("#genreSuggestions");
                    var orphansEl = view.querySelector("#genreOrphans");
                    var applyBtn = view.querySelector("#btnGenreApply");
                    var resultEl = view.querySelector("#genreApplyResult");
                    if (resultEl) { resultEl.style.display = "none"; }

                    genreAnalyzeBtn.disabled = true;
                    var prevLabel = genreAnalyzeBtn.textContent;
                    genreAnalyzeBtn.textContent = i18n.t("cfg.gtx.analyzing");
                    if (infoEl) {
                        infoEl.style.display = "block";
                        infoEl.textContent = i18n.t("cfg.gtx.analyzing");
                    }
                    if (listEl) listEl.style.display = "none";
                    if (suggestLabelEl) suggestLabelEl.style.display = "none";
                    if (suggestEl) suggestEl.style.display = "none";
                    if (orphansEl) orphansEl.style.display = "none";
                    if (applyBtn) applyBtn.style.display = "none";

                    ApiClient.ajax({
                        url: ApiClient.getUrl("Plugins/LLMAI/GenreProposals"),
                        type: "GET",
                        dataType: "json"
                    }).then(function (data) {
                        genreAnalyzeBtn.disabled = false;
                        genreAnalyzeBtn.textContent = prevLabel;

                        if (!data) data = {};
                        if (data.Error) {
                            if (infoEl) infoEl.textContent = data.Error;
                            return;
                        }
                        var props = data.Proposals || [];
                        var orphans = data.Orphans || [];
                        if (infoEl) {
                            infoEl.textContent = data.Message ||
                                i18n.t("cfg.gtx.counts", data.UnmappedMovies || 0, data.UnmappedSeries || 0);
                        }
                        // Genres que le LLM n'a pu placer nulle part :
                        // information seulement (aucune action possible).
                        if (orphansEl) {
                            if (orphans.length) {
                                orphansEl.style.display = "block";
                                orphansEl.textContent = i18n.t("cfg.gtx.orphans",
                                    orphans.length, orphans.join(", "));
                            } else {
                                orphansEl.style.display = "none";
                            }
                        }
                        if (!props.length) return;

                        // Deux blocs : propositions (cibles du vocabulaire
                        // existant) et suggestions de NOUVEAUX genres (cible
                        // absente du vocabulaire, ajoutée à AllowedGenres à
                        // l'application).
                        var html = "";
                        var suggestHtml = "";
                        props.forEach(function (p) {
                            if (!p || !p.Genre) return;
                            if (p.New) {
                                var nTargets = [];
                                if (p.InMovies) nTargets.push(esc(p.New) + " (" + i18n.t("cfg.gtx.movies") + ")");
                                if (p.InSeries) nTargets.push(esc(p.New) + " (" + i18n.t("cfg.gtx.series") + ")");
                                if (!nTargets.length) return;
                                suggestHtml += '<label class="wlItem">' +
                                    '<input type="checkbox" is="emby-checkbox" class="genreSuggestCheck" checked' +
                                    ' data-name="' + esc(p.Genre) + '"' +
                                    ' data-new="' + esc(p.New) + '"' +
                                    ' data-inmovies="' + (p.InMovies ? "1" : "") + '"' +
                                    ' data-inseries="' + (p.InSeries ? "1" : "") + '">' +
                                    '<span class="checkboxLabel"><span class="wlText">' + esc(p.Genre) + ' → ' + nTargets.join(" · ") +
                                    ' <em>' + esc(i18n.t("cfg.gtx.newgenre")) + '</em></span></span></label>';
                                return;
                            }
                            var targets = [];
                            if (p.Movies) targets.push(esc(p.Movies) + " (" + i18n.t("cfg.gtx.movies") + ")");
                            if (p.Series) targets.push(esc(p.Series) + " (" + i18n.t("cfg.gtx.series") + ")");
                            if (!targets.length) return;
                            html += '<label class="wlItem">' +
                                '<input type="checkbox" is="emby-checkbox" class="genreCheck" checked' +
                                ' data-name="' + esc(p.Genre) + '"' +
                                ' data-movies="' + esc(p.Movies || "") + '"' +
                                ' data-series="' + esc(p.Series || "") + '">' +
                                '<span class="checkboxLabel"><span class="wlText">' + esc(p.Genre) + ' → ' +
                                targets.join(" · ") + '</span></span></label>';
                        });
                        if (listEl) {
                            if (html) {
                                listEl.innerHTML = html;
                                listEl.style.display = "block";
                            } else {
                                listEl.style.display = "none";
                            }
                        }
                        if (suggestEl) {
                            if (suggestHtml) {
                                suggestEl.innerHTML = suggestHtml;
                                if (suggestLabelEl) suggestLabelEl.style.display = "block";
                                suggestEl.style.display = "block";
                            } else {
                                suggestEl.style.display = "none";
                                if (suggestLabelEl) suggestLabelEl.style.display = "none";
                            }
                        }
                        if (applyBtn && (html || suggestHtml)) applyBtn.style.display = "block";
                    }, function (err) {
                        genreAnalyzeBtn.disabled = false;
                        genreAnalyzeBtn.textContent = prevLabel;
                        if (infoEl) {
                            infoEl.style.display = "block";
                            infoEl.textContent = i18n.t("cfg.gtx.error",
                                (err && err.statusText ? err.statusText : err));
                        }
                    });
                });
            }

            var genreApplyBtn = view.querySelector("#btnGenreApply");
            if (genreApplyBtn) {
                once(genreApplyBtn, "click", function () {
                    var mappings = [];
                    view.querySelectorAll(".genreCheck:checked").forEach(function (chk) {
                        var name = chk.getAttribute("data-name");
                        var movies = chk.getAttribute("data-movies");
                        var series = chk.getAttribute("data-series");
                        if (movies) mappings.push({ Name: name, Value: movies, Section: "movie" });
                        if (series) mappings.push({ Name: name, Value: series, Section: "series" });
                    });
                    // Nouveaux genres suggérés : la cible est AJOUTÉE aux
                    // AllowedGenres de chaque section concernée + mappage.
                    view.querySelectorAll(".genreSuggestCheck:checked").forEach(function (chk) {
                        var name = chk.getAttribute("data-name");
                        var nw = chk.getAttribute("data-new");
                        if (!nw) return;
                        if (chk.getAttribute("data-inmovies")) mappings.push({ Name: name, Value: nw, Section: "movie", NewGenre: true });
                        if (chk.getAttribute("data-inseries")) mappings.push({ Name: name, Value: nw, Section: "series", NewGenre: true });
                    });
                    var resultEl = view.querySelector("#genreApplyResult");
                    var infoEl = view.querySelector("#genreProposalsInfo");
                    if (!mappings.length) {
                        if (resultEl) {
                            resultEl.style.display = "block";
                            resultEl.textContent = i18n.t("cfg.gtx.noneSelected");
                        }
                        return;
                    }

                    genreApplyBtn.disabled = true;
                    var prevLabel = genreApplyBtn.textContent;
                    genreApplyBtn.textContent = i18n.t("cfg.gtx.applying");

                    ApiClient.ajax({
                        url: ApiClient.getUrl("Plugins/LLMAI/GenreApply"),
                        type: "POST",
                        data: JSON.stringify({ Mappings: mappings }),
                        contentType: "application/json",
                        dataType: "json"
                    }).then(function (data) {
                        genreApplyBtn.disabled = false;
                        genreApplyBtn.textContent = prevLabel;
                        if (!data) data = {};
                        if (resultEl) {
                            resultEl.style.display = "block";
                            if (data.Error) {
                                resultEl.textContent = data.Error;
                            } else {
                                resultEl.textContent = data.RestartRequired
                                    ? i18n.t("cfg.gtx.applied.restart", data.Applied || 0)
                                    : i18n.t("cfg.gtx.applied.norestart", data.Applied || 0);
                            }
                        }
                        // Les mappages ajoutés sont déjà dans le XML : masque
                        // les listes et rafraîchit le compteur d'info.
                        var listEl = view.querySelector("#genreProposals");
                        if (listEl) listEl.style.display = "none";
                        var suggestLabelEl = view.querySelector("#genreSuggestLabel");
                        var suggestEl = view.querySelector("#genreSuggestions");
                        var orphansEl = view.querySelector("#genreOrphans");
                        if (suggestEl) suggestEl.style.display = "none";
                        if (suggestLabelEl) suggestLabelEl.style.display = "none";
                        if (orphansEl) orphansEl.style.display = "none";
                        genreApplyBtn.style.display = "none";
                        if (infoEl && !data.Error) infoEl.textContent = "";
                    }, function (err) {
                        genreApplyBtn.disabled = false;
                        genreApplyBtn.textContent = prevLabel;
                        if (resultEl) {
                            resultEl.style.display = "block";
                            resultEl.textContent = i18n.t("cfg.gtx.error",
                                (err && err.statusText ? err.statusText : err));
                        }
                    });
                });
            }

            // (Le chat interactif vit dans l'onglet outil « 💬 Chat en
            //  direct » de cette page — panneau #tab-chatlive hors du form,
            //  module AMD LLMAIChatPageJS chargé en lazy par makeTabs.)

            // Soumission du formulaire = sauvegarde. Branché UNE fois (once) :
            // la vue est cachée par le dashboard et viewshow re-tire à chaque
            // retour sur la page — sans la garde, POST et confirmations
            // seraient multipliés. Notification de succès : le SEUL toast
            // « Settings saved » d'Emby (processPluginConfigurationUpdateResult).
            once(view.querySelector("form.LLMAIConfigForm"), "submit", function (e) {
                e.preventDefault();
                var cfg = collect(view);

                ApiClient.updatePluginConfiguration(pluginId, cfg).then(function () {
                    if (typeof Dashboard !== "undefined" && Dashboard.processPluginConfigurationUpdateResult) {
                        Dashboard.processPluginConfigurationUpdateResult(cfg);
                    }
                    // Sauvegarde réussie : efface les pastilles « non
                    // enregistré » des onglets + le bandeau du pied sticky.
                    if (typeof view._llmaiClearDirty === "function") view._llmaiClearDirty();
                    // v2.10.3 : la config enregistrée devient la référence —
                    // resynchronise le bouton « Lancer l'évaluation » (cocher
                    // « Activer » + Enregistrer active le bouton sans quitter
                    // la page).
                    loadedCfg = cfg;
                    if (typeof view._llmaiSyncLrvBtn === "function") view._llmaiSyncLrvBtn();
                }, function (err) {
                    if (typeof Dashboard !== "undefined" && Dashboard.alert) {
                        Dashboard.alert(i18n.t("cfg.alert.saveError", (err && err.statusText ? err.statusText : err)));
                    }
                });

                return false;
            });
            }); // fin i18nReady().then(...).then(...)
        });
    };
});