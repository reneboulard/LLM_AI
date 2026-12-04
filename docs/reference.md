# LLM_AI — Référence technique

> Document destiné aux administrateurs avancés et aux développeurs : composants, options de configuration détaillées, outils de l'IA, API HTTP, historique des versions. Pour une présentation simple et l'installation, voir le [README](../README.md). English version: [reference-EN.md](reference-EN.md).

---

## 📡 Une recommandation, plusieurs sorties

Le plugin affiche ses recommandations dans une **page web** (Recommandations,
après login) et notifie à l'ouverture — cette page ne modifie rien dans Emby.
En option, les mêmes recommandations peuvent être livrées **à l'intérieur
d'Emby**, là où vous les regardez : chaque sortie est **indépendante**
(cochez ce qui vous sert, seule) et **réversible** (nettoyée chaque nuit à
3 h, ou recréée au run suivant) — tout se nettoie tout seul, le plugin ne
supprime jamais rien lui-même.

| Je veux… | Cochez (config) | Ce que ça crée dans Emby |
|---|---|---|
| **Enchaîner ma soirée ce soir** | Playlist « AI Tonight » | Playlist privée par usager (« AI Tonight · {moi} ») + publique foyer à intersection parentale |
| **Regrouper / parcourir librement** | Collection « AI Tonight » | BoxSet navigable, cumul du jour (reset 3 h) |
| **Retrouver les recos par un filtre** | Tag « AI Tonight » | Tag Emby (filtre « Tags ») |
| **Marquer les recos ❤️** | Favoris « AI Tonight » | Favoris de l'usager choisi |
| **Enregistrer automatiquement** ce qui n'est pas possédé | Timers auto (DVR) | Timers d'enregistrement Emby |
| **Enregistrer en un clic, à la demande** | Bibliothèque .strm « AI Suggestions » | Cartes .strm jouables (cote du programme en `<mpaa>` — filtrage parental natif) |
| **Être suggéré quoi supprimer** quand le disque est plein | Tag « AI Delete » | Tag Emby (aucune suppression auto) |

Détail de chaque option dans la section
[Surfaces natives des recommandations](#surfaces-natives-des-recommandations).

Plugin Emby qui utilise un grand modèle de langage (LLM — [Ollama](https://ollama.com) local, Ollama Cloud ou
Google Gemini) pour produire des **recommandations de séries et de films à enregistrer**
(planifiées au niveau serveur) et une section personnalisée **« À regarder ce soir »**
par usager. Le LLM dispose d'outils pour interroger la bibliothèque Emby, l'EPG, TMDB,
TVDB, le web et des sources « nouveautés » configurables (flux RSS/Atom ou page HTML
+ regex — outil `new_releases`) ; il décide lui-même des appels
d'outils à effectuer (boucle d'agent / tool-calling).

Il expose aussi un **audit santé du serveur** à la demande (`GET /Plugins/LLMAI/Audit`,
admin) : un agent LLM interroge l'outil `system_audit` (sessions, tâches planifiées,
transcodage, disques, journaux, métriques hôte, bibliothèque) et produit un **rapport
Markdown** de santé (constats tagués par gravité + actions recommandées). Le **dernier
rapport réussi est persisté** et affiché par défaut au chargement de la page de config —
sa relecture ne coûte aucun LLM. La **remédiation** (arrêter une session, déclencher une
tâche, notifier un usager) est désactivée par défaut (opt-in). Voir [Audit santé](#audit-santé).

Le plugin comprend enfin deux ponts avec **GenreCleaner** (plugin de nettoyage des
genres du catalogue officiel Emby) : une **traduction IA des genres EPG** qui fait proposer par le
LLM, pour chaque genre EPG non couvert, un équivalent de votre vocabulaire curaté —
voire un **nouveau genre** à ajouter — puis écrit les mappages acceptés dans
`GenreCleaner.xml` (voir [Traduction IA des genres](#traduction-ia-des-genres-epg-genrecleaner)),
et un **chat LLM admin** (page « LLM_AI Chat », tous les outils de l'agent à
conversation, voir [Chat LLM](#chat-llm-admin)).

Depuis v1.7, le plugin embarque une **mémoire réflexive** (opt-in) : chaque
recommandation émise est journalisée avec sa raison, chaque lecture terminée avec son
pourcentage visionné, et une tâche hebdomadaire fait **réécrire par le LLM sa propre
fiche mémoire** (~250 mots) à partir des événements bruts — fiche ensuite réinjectée
dans ses prompts (recommandations, enregistrement, chat). Le chat dispose en outre
d'une **mémoire de conversation** (bouton « Reprendre », résumé de session, signaux de
goût). Voir [Mémoire réflexive](#mémoire-réflexive).

---

## Table des matières

1. [Aperçu](#aperçu)
2. [Installation](#installation)
3. [Configuration](#configuration)
4. [Optimiser le plugin](#optimiser-le-plugin)
5. [Composants](#composants)
6. [Outils LLM](#outils-llm)
7. [« À regarder ce soir »](#à-regarder-ce-soir)
8. [Boucle de rétroaction des recommandations](#boucle-de-rétroaction-des-recommandations)
9. [Auto-programmation & popup au login](#auto-programmation--popup-au-login)
10. [Surfaces natives des recommandations](#surfaces-natives-des-recommandations)
11. [Audit santé](#audit-santé)
12. [Identification des enregistrements orphelins](#identification-des-enregistrements-orphelins)
13. [Traduction IA des genres EPG (GenreCleaner)](#traduction-ia-des-genres-epg-genrecleaner)
14. [Classifications officielles (Classification Mapper)](#classifications-officielles-classification-mapper)
15. [Chat LLM (admin)](#chat-llm-admin)
16. [Mémoire réflexive](#mémoire-réflexive)
17. [API HTTP](#api-http)
18. [i18n (FR / EN)](#i18n-fr--en)
19. [Langues d'interface communautaires](#langues-dinterface-communautaires)
20. [Gestion bibliothèque](#gestion-bibliothèque-évaluation-ia-des-suppressions)
21. [Dépannage](#dépannage)
22. [Licence](#licence)

Voir aussi : [LICENSE](../LICENSE) (MIT).

---

## Aperçu

Le plugin ajoute à Emby une page **Recommandations** (menu principal) qui présente :

- **Séries à enregistrer** et **Films à enregistrer** — produites par une **tâche
  planifiée** (`LlmScheduledTask`) tournant au niveau serveur (admin). Le LLM parcourt
  l'EPG à venir, croise avec la bibliothèque et les whitelists, et recommande quoi
  programmer. Les résultats sont stockés dans `PluginConfiguration.Recommendations` et
  affichés à tous les usagers. Des notifications Emby peuvent être envoyées.

- **À regarder ce soir / aujourd'hui** — section **par usager et à la demande** calculée
  par un endpoint plugin (`TonightApiService`). Le LLM croise l'historique de visionnage
  de l'usager, l'EPG de ce soir et les enregistrements récents non visionnés pour
  recommander quoi regarder *maintenant*. Un cache par usager évite de relancer le LLM à
  chaque ouverture de page.

Les boutons des cartes permettent de **Programmer** (SeriesTimer pour une série, Timer
unique pour un film), de **Regarder** / **Regarder en direct** / **Regarder (bibli.)**,
et d'**Oublier** (ajoute le titre à la liste de rejet `DroppedTitles`).

---

## Installation

> **Le plugin est auto-suffisant dans la DLL** : tous les fichiers web (HTML/JS/i18n/icône)
> sont embarqués comme ressources — un seul fichier `LLM_AI.dll` suffit.

### Depuis une release (utilisateur final)

1. Télécharger la dernière archive `LLM_AI-<version>.zip` sur la page
   **[Releases][releases]** du dépôt GitHub.
2. Décompresser l'archive.
3. Lancer l'installateur (en root) :
   ```bash
   sudo bash install.sh
   ```
   `install.sh` détecte le dossier des plugins Emby (`/var/lib/emby/plugins` par défaut)
   et le service (`emby-server`), supprime l'ancienne DLL du plugin, copie la DLL et
   redémarre Emby. Variables d'env optionnelles : `EMBY_PLUGINS_DIR`, `EMBY_SERVICE`.
4. Dans Emby : **Plugins** → **LLM_AI** → configurer (voir [Configuration](#configuration)).
5. Recharger simplement la page (**F5**) après le redémarrage d'Emby — **une
   nouvelle session navigateur suffit**. Le buste de cache intégré (v1.13.4.3)
   garantit la lecture réseau des ressources plugin à chaque session (paramètre
   `?v=` par session), et le module de version réécrit les caches puis recharge
   la page quand il détecte un changement de version serveur. Un hard-reload
   (Ctrl+Shift+R) ne reste utile qu'en cas de cache intermédiaire (proxy) hors
   de portée du navigateur.

### Depuis les sources (développeur)

Prérequis : Emby Server (build net8.0), .NET SDK 8.

- `bash deploy.sh` depuis la racine du projet : compile en `Release net8.0`, copie
  `LLM_AI.dll` dans `/var/lib/emby/plugins/`, supprime l'ancienne DLL du plugin,
  redémarre `emby-server` et affiche la fin du journal.
- `bash package.sh` : compile + produit `dist/LLM_AI-<version>.zip` (release
  auto-suffisante, voir ci-dessus).

[releases]: https://github.com/reneboulard/LLM_AI/releases

---

## Configuration

La page de config (`config.html` / `config.js`, localisée via `i18n.js`) expose :

### Serveurs LLM

Plusieurs serveurs peuvent être activés simultanément avec une **priorité**. Le serveur
activé de plus haute priorité est le serveur **primaire**. Chaque serveur :

| Champ | Rôle |
|---|---|
| `Provider` | `OllamaLocal`, `OllamaCloud`, `Gemini` ou `OpenAiCompat` (`openai_compat` dans la config : llama.cpp, LM Studio, vLLM…) |
| `Url` | URL de l'API (ex. `http://localhost:11434` pour [Ollama](https://ollama.com) local) |
| `Model` | Nom du modèle (ex. `llama3.1`, `gemini-1.5-flash`) |
| `ApiKey` | Clé Bearer facultative, propre à ce serveur (`OpenAiCompat` seulement ; vide = aucun en-tête `Authorization`) |
| `Enabled` | Activer ce serveur |
| `Priority` | Ordre de préférence (plus haut = primaire) |

> Modèles locaux recommandés (mesurés avec le plugin, 2026-10-19) : **ministral-3:14b**
> — le plus convaincant (appels d'outils en lot, très rapide sur les gros contextes),
> requiert ~16 Go de VRAM — ou **gemma4:latest** (rapide, ~8 Go de VRAM) sur une carte
> plus petite. Les deux jouent le protocole d'outils JSON du plugin ; la boucle intègre
> des filets de réparation pour les modèles modestes (demande de renvoi avec gabarit,
> béquilles de réparation JSON).

**Serveur OpenAI-compatible** (`OpenAiCompat` : llama.cpp, LM Studio, vLLM…) :

- **URL** : racine du serveur (`http://hôte:8080`) ; une URL déjà terminée par `/v1` ou
  `/v1/chat/completions` est acceptée telle quelle. Le plugin appelle
  `POST {url}/v1/chat/completions`, sans streaming.
- **Clé** : `ApiKey` est envoyée en `Authorization: Bearer` si renseignée ; vide = aucun
  en-tête (serveur LAN ouvert).
- **Contexte** : il se règle au **lancement du serveur** (`--ctx-size` pour llama.cpp), pas
  par requête. Prévoir au moins **32 768** tokens, comme le seuil Ollama : l'audit et les
  gros runs approchent 29 000 tokens, et un contexte plein tronque la réponse.
- **Raisonnement** : un modèle « thinking » renvoie son raisonnement dans
  `reasoning_content`, que le plugin ignore — seul `content` est lu. Il allonge le temps de
  réponse (comptez environ la moitié des tokens générés) mais ne perturbe pas le format.
- **Budget** : même délai adaptatif qu'un Ollama local (3 min + 1 s par 100 caractères,
  plafonné à 9 min), loggué sur la ligne d'appel. Pas de gate 429 : un 429 est une erreur
  HTTP ordinaire et le plugin bascule sur le serveur suivant.
- **Parallélisme** : la capacité dépend des slots du serveur ; ajustez
  `LlmMaxConcurrentTasks` en conséquence (voir ci-dessous).
- **Format d'appel d'outil** : le plugin attend un tableau JSON. Certains modèles
  (famille Gemma servie par llama.cpp, observé en champ) écrivent parfois leur syntaxe
  native `<|tool_call>call:outil{…}<tool_call|>` à la place. La garde anti-narration
  redemande alors le bon format (une itération de plus, journalisée en avertissement) ; le
  résultat final n'est pas affecté.

Champs hérités `LlmUrl` / `ModelName` restent supportés (repli legacy : un `LlmUrl` non
vide est traité comme un serveur local).

**Tâches LLM simultanées max** (`LlmMaxConcurrentTasks`, défaut `1`) : porte de concurrence
des tâches planifiées LLM (agent EPG quotidien, analyse de rétroaction et mémoire réflexive
hebdo) — une tâche qui arrive pendant qu'un run est en cours **attend son tour puis passe**
(aucun passage nocturne perdu, réveil immédiat à la libération). Défaut `1` pour un Ollama
local, qui traite une conversation à la fois ; montez-le si votre serveur traite plusieurs
conversations en parallèle (cloud ou Ollama à slots parallèles). Le chat, « À regarder ce
soir » et l'audit restent toujours immédiats (hors porte — la cascade timeout → serveur
suivant les protège). La capacité est relue à chaque passage : un changement s'applique sans
redémarrage.

> **Free tier Gemini — fenêtre TPM et protections (v2.19.0, mesuré
> 2026-11-10)** : sur `gemma-4-31b-it` du free tier Google, la seule contrainte
> réelle est la fenêtre TPM (16 000 tok/min constaté en champ). Un run
> « ce soir » complet (~15,5 k tok d'entrée) tient dedans ; la tâche EPG
> (~54 k tok sur 6 appels) passe avec une seule attente de gate (21 s). Deux
> protections embarquées : la **gate 429** (`LlmRateLimitGate` — motif
> TPM/RPM/RPD classifié depuis le corps HTTP, pré-contrôle avant chaque
> appel, attente plafonnée 90 s pour les tâches / 20 s en interactif puis
> reprise du MÊME backend ; un appel individuel au-delà de la fenêtre,
> non remédiable, bascule vers le backend suivant) et le **single-flight
> « ce soir »** (un seul run par usager — voir la section dédiée).

### Aides de la page de configuration

- **Bouton « Tester » par serveur** (`POST /Plugins/LLMAI/TestLlm`, admin-only) : appel
  rapide au serveur **tel qu'édité** (une question-sonde dans la langue configurée,
  timeout 30 s) — testable avant enregistrement. Les clés API ne sont pas postées par
  la page : le serveur les relit depuis la config enregistrée. Résultat inline sous
  l'en-tête de la ligne : OK + latence ou message d'échec.
- **Boutons « Tester » TMDB / TVDB / SearXNG** (`POST /Plugins/LLMAI/TestTmdb`,
  `TestTvdb`, `TestSearxng`, admin-only) : sondes de connexion réelles sous chaque
  champ de la zone « Services d'information ». TMDB : `/3/configuration` (valide la clé sans
  consommer de quota) ; TVDB : le vrai `POST /v4/login` (l'authentification EST la
  validation — token obtenu, valide ~23 h) ; SearXNG : recherche JSON réelle sur
  l'URL **telle qu'éditée** (testable avant enregistrement — le 403 d'un
  `format=json` non activé produit un message explicite), avec les moteurs du champ
  **tels qu'édités** — la sonde liste ceux qui ont réellement répondu et dénonce
  l'écart si des noms inconnus font retomber l'instance silencieusement sur sa
  surface générale. Clés relues depuis la
  config **enregistrée** (enregistrer la page avant de tester une nouvelle clé) ;
  TVDB suit la résolution réelle de l'outil (repli `TVDB_API_KEY`). Réponse
  {Ok, Ms, Reply, Error}, timeout 20 s, aucune écriture de configuration.
- **Bouton « Réinitialiser » sur les cinq prompts éditables** (Directives RAG, tâche
  Séries, tâche Films, prompt « ce soir », audit santé) : restaure la version propre
  dans la langue de réponse (`?Lang=` forcé, sinon `ResponseLanguage` si renseignée,
  sinon langue d'affichage Emby). Une installation neuve installe le français ; un
  usager anglophone clique Réinitialiser et obtient la directive en anglais. Le bouton
  remplit le textarea sans enregistrer. Source unique : `DefaultPrompts.cs` (FR + EN),
  aussi utilisée par les valeurs par défaut des champs pour une nouvelle installation.
- **Sections repliables** : chaque titre de section replie son contenu (chevron,
  clavier Enter/Espace) ; bouton global « Replier tout / Déplier tout » ; l'état par
  section est mémorisé par navigateur. Le bouton « Enregistrer » reste toujours visible.

### Clés API

Les clés API sont stockées dans la config **OU** lues dans des variables d'environnement
(si le champ de config est vide) :

- `OllamaApiKey` ← `OLLAMA_API_KEY` (Ollama Cloud)
- `GeminiApiKey` ← `GEMINI_API_KEY` (Google Gemini)
- `TmdbApiKey` ← `TMDB_API_KEY`, `TvdbApiKey` ← `TVDB_API_KEY`
- `EmbyPublicUrl` — URL Emby exposée au LLM (pour `item_details` / posters).

> ⚠️ Les clés ne sont jamais lues ni affichées en clair par l'assistant ; elles transitent
> directement du champ de config (ou de l'env) vers l'appel d'API.

### Filtres et listes

- `ChannelWhitelist` (chaînes à considérer, vide = toutes), `GenreWhitelist` (idem genres).
- `SeriesFlags` / `MovieFlags` — drapeaux Kids / News / Sports (inclusion).
- `DroppedTitles` — titres exclus (alimenté par le bouton **Oublier**).
- `MaxSeriesBatch` / `MaxMovieBatch` — plafonds de recommandations par tâche planifiée.

### Section « Ce soir »

- `TonightEnabled` (bool, défaut `true`) — active la section + l'endpoint.
- `TonightWindowStart` / `TonightWindowEnd` (HH:mm, défauts `""` = maintenant / `23:59`) —
  fenêtre temporelle de l'EPG pour `epg_tonight`.
- `TonightPrompt` — template du prompt (l'historique/EPG/enregistrements sont injectés à
  l'exécution, pas dans ce champ).
- `MaxTonightBatch` (défaut 10) — plafond de recommandations.
- `TonightCacheHours` (défaut 4) — TTL du cache par usager.
- `TonightRecordingsDays` (défaut 7) — fenêtre « enregistrés il y a moins de N jours ».
- `TonightProductionWindow` (`"HH:mm-HH:mm"`, ex. `"17:00-02:00"`, **défaut vide = toujours actif**)
  — période de grande écoute : fenêtre pendant laquelle le login déclenche le run « ce soir »
  (une fin avant le début franchit minuit). Hors fenêtre : pas de run ni de toast au login, et la
  page Recommandations sert la dernière sélection en lecture seule. Les demandes explicites
  (« Rafraîchir », tool chat `run_tonight_run`) produisent toujours, 24 h/24.
- `TonightMinRecommendations` (défaut 3) — minimum garanti (voir [À regarder ce soir](#à-regarder-ce-soir)).
- `TonightBingeEnabled` (bool, **défaut `false` — opt-in explicite**) — signale les séries
  « prêtes à dévorer » : l'usager enregistre une série et attend d'avoir plusieurs épisodes
  avant de commencer ; quand le stock non visionné atteint le seuil, le run « ce soir »
  propose de commencer (une seule fois par cycle, voir
  [À regarder ce soir](#à-regarder-ce-soir)).
- `TonightBingeThreshold` (défaut 4) — nombre d'épisodes non visionnés à partir duquel la
  suggestion « temps de commencer » se déclenche.
- `TonightBingeActiveDays` (défaut 14) — fenêtre d'activité : au moins un épisode de la
  série doit être arrivé dans ces N derniers jours (signal « enregistrement actif » qui
  distingue une accumulation en cours d'une série dormante jamais commencée).

### Boucle de rétroaction des recommandations

- `RecoFeedbackEnabled` (bool, **défaut `false` — opt-in explicite**) : active la
  boucle de rétroaction — le plugin apprend de ses recommandations passées (voir
  [Boucle de rétroaction](#boucle-de-rétroaction-des-recommandations)).
- `PromptDirectives` (JSON `[{"u":"userId","n":"nom","d":"date","text":"…"}]`) —
  directives produites par l'analyse hebdo, réinjectées dans les prompts des runs.
  **Affichées et éditables** dans la page de config : l'admin peut corriger ou
  vider le JSON pour retirer une directive des prompts.
- `RecoLog` (interne) — journal roulant des recos/rejets (30 jours, plafond 500
  entrées), maintenu côté serveur (carry-forward par la page de config).

### Auto-programmation & popup au login

Les clients natifs **Android / Android TV** ne rendent pas les pages plugin
HTML : les recommandations ne sont visibles que sur la page web. Deux leviers
rendent les recos **discoverables sur la TV** :

- `AutoProgram` (bool, **défaut `false` — opt-in explicite**) : si coché, après
  chaque run (tâche planifiée **et** login), les recommandations du **record
  bucket** (programmes EPG à venir, non déjà possédés, non déjà programmés,
  hors `DroppedTitles`) sont **automatiquement programmées en enregistrement**
  (SeriesTimer pour une série, Timer unique pour un film). Elles ressortent
  alors dans le **guide EPG natif** (badge d’enregistrement) sur tous les
  clients, TV comprise. **Aucune programmation tant que décoché.**
- `LoginPopup` (bool, défaut `true` — indépendant de `AutoProgram`) : à la
  connexion d’un usager, une **séquence de popups** — une par suggestion
  « À regarder ce soir » (enregistrements non visionnés, bibliothèque **et**
  programmes EPG live) — défile sur le client connecté : « 🤖 À regarder ce
  soir (1/3) — Titre (chaîne · heure · type) ». Le rythme est **adapté au
  client** : 4 s sur le client web (son toast ignore `TimeoutMs` et se fond
  sur une animation fixe ~3 s), sinon `LoginPopupSeconds` (défaut 8 s),
  honoré par l’app Android TV. Une **notification Emby** accompagne la
  séquence — livrée via les notifiers configurés (ex. courriel SMTP, voir
  [Watch bucket → popup au login](#watch-bucket--popup-au-login)).

> ⚠️ L’auto-programmation occupe des tuners/disque : c’est une action opt-in.
> L’utilisateur peut annuler un timer indésirable dans Emby. Le popup au login
> s’affiche même sans auto-programmation (suggestions à regarder seulement).

#### Production anticipée « AI Tonight » (v2.7)

La tâche planifiée **« Production anticipée AI Tonight »** (déclencheur
quotidien par défaut **17 h**, réglable dans le planificateur Emby) produit
d’avance les recommandations « À regarder ce soir » de chaque usager non
ignoré. Au login, le toast devient **immédiat** : le cache du jour est servi
directement, sans attendre un run LLM (30-60 s, voire plusieurs minutes sur
un backend lent). Deux gains :

- **Toast instantané au login** — c’est là que le popup a le plus d’impact,
  avant l’exploration de l’interface Emby. La **cloche persistante** (digest
  complet, une ligne par suggestion avec sa raison) part à l’heure du
  pré-run via les notifiers configurés (ex. courriel SMTP) ; le toast
  éphémère rappelle les titres à l’arrivée sur le client.
- **Lead-time d’auto-programmation** — les timers du record bucket sont
  créés 2-3 h plus tôt : les recos des diffusions 17 h 45-19 h 30 deviennent
  enregistrables (un run à 19 h 30 ne peut plus capter ce qui a déjà
  commencé). L’auto-programmation reste gated `AutoProgram` (opt-in), même
  logique que le login.

Complétude des données anticipées : la grille EPG du soir est complète bien
à l’avance ; les enregistrements du soir, eux, n’existent pas encore à 17 h —
ils sont représentés par leurs **timers déjà programmés**, exposés au LLM par
le nouveau bloc « ENREGISTREMENTS À VENIR CE SOIR » du prompt (fenêtre
« ce soir » identique à `epg_tonight`). La soirée vue par le LLM au pré-run
est équivalente à celle d’un run au moment du login.

Garde-fous : no-op si `TonightEnabled` est décoché ; comptes ignorés sautés ;
un cache du jour n’est jamais re-produit (pas de double coût LLM) ; le
garde-fou anti-run parallèle est partagé avec le login ; un Warn greppable
suggère d’élargir `TonightCacheHours` si le TTL ne couvre pas jusqu’à la fin
de la fenêtre de grande écoute (défaut 4 h — prévoir ≥ 6 h pour un pré-run à
17 h). La fenêtre de grande écoute reste intacte : login et page demeurent
inertes hors fenêtre — le pré-run est une demande explicite du serveur, comme
l’outil chat.

#### Seuil disque du dossier d’enregistrements (v1.11)

Deux garde-fous **non destructifs** autour du disque qui reçoit les
enregistrements Live TV (`RecordingDiskManager.cs`) :

- `RecordingDiskThresholdGb` (int, défaut 25, `0` = désactivé) : quand l’espace
  libre du volume d’enregistrements passe sous ce seuil, **aucun nouveau timer**
  n’est créé (tâche planifiée, popup au login et endpoint Activate) — les timers
  déjà créés continuent (Emby les possède). Une notification Emby signale le
  blocage. Le gate **échoue ouvert** : chemin d’enregistrements inconnu ou
  volume illisible ne bloque jamais.
- `RecordingTaggingEnabled` (bool, **opt-in**, défaut `false`) : quand le seuil
  est franchi, les enregistrements **visionnés** (par n’importe quel usager) sont
  tagués **« AI Delete »** (tag), du plus ancien au plus récent (avec leur
  taille réelle), jusqu’à ce que leur suppression ramène l’espace libre au-dessus
  du seuil (×1.2 de marge). **Pure suggestion — le plugin ne supprime jamais de
  fichier** : l’usager filtre sa bibliothèque d’enregistrements par ce tag
  (filtre « Tags ») et supprime lui-même. Chaque passe retire **d’abord** les tags précédents (reset) :
  les tags reflètent toujours la dernière évaluation, et si l’espace s’est
  libéré, tout disparaît. Une sonde quotidienne (3 h, via la tâche de nettoyage
  nocturne) fait le reset même sans événement auto-program. Les enregistrements
  non visionnés ne sont jamais tagués.

#### Retour des cartes .strm (v1.12)

Lire une carte « AI Suggestions » n'est plus un geste silencieux
(`ActivateFeedback.cs`) :

- **Toast Emby** sur le client qui lit la carte — « 🤖 Enregistrement programmé :
  Titre » (succès), « Déjà programmé » (un timer existant couvre déjà le
  programme), « Échec de l'enregistrement » ou « Disque d'enregistrements plein —
  programmation suspendue » (gate v1.11). Session retrouvée par le chemin du
  `.strm` en cours de lecture ; **pas de notification persistante** — l'usager a
  cliqué la carte, le toast suffit.
- **Suppression de la carte en cas de succès** : ~60 s après l'activation (fin de
  la lecture du clip), le plugin demande à **Emby** de supprimer l'item de la
  carte (`FindByPath` → `DeleteItem`, `DeleteFileLocation`) — l'item ET le
  fichier `.strm` quittent la bibliothèque, et le plugin ne supprime **jamais de
  fichier** lui-même (même philosophie que le seuil disque). Échec ou disque
  plein → la carte reste, réessayable. Constasté sur ce serveur : Emby retire
  **le dossier de carte entier** (`.strm` + `.nfo` + marker + poster), plus
  aucune trace à nettoyer.
- Une même lecture génère plusieurs appels à Activate (sonde ffmpeg, requêtes
  Range) : un cache TTL 5 min fait que seul le premier déclenche le feedback.
  Les cartes d'avant v1.12 (sans param `card`) restent jouables, sans toast ni
  suppression.

#### Gate de droits d'enregistrement (v1.13.11.0)

Programmer un enregistrement est une décision **foyer**, pilotée par le droit
d'enregistrement natif `EnableLiveTvManagement` ; l'intérêt de visionnement
(Watch Tonight) reste, lui, par usager. Un compte sans ce droit :

- **ne peut pas déclencher d'enregistrement en jouant une carte .strm** — les
  requêtes `.strm` ne portant pas l'auth Emby et la session lecteur n'étant
  visible qu'après l'ouverture du flux, le contrôle est asynchrone (même
  mécanique que le toast) : une fois le lecteur identifié, les timers créés par
  sa lecture sont **annulés** (seulement ceux de cette activation — un timer
  antérieur légitime n'est jamais touché) et un toast dédié l'informe (« 🤖
  Enregistrement non autorisé pour ce compte : Titre ») ; la carte reste en
  bibliothèque. Compte non identifiable (sonde serveur, api_key) → comportement
  inchangé, journalisé (`PermissionGate.cs`).
- **ne voit pas les sections d'enregistrement de la page Recommandations** —
  `/Plugins/LLMAI/Recos` répond `CanRecord` (policy lue à chaud) et la page
  masque Séries/Films sans ce droit ; la section « À regarder ce soir » reste
  visible. Le bouton « Programmer » est de toute façon protégé nativement par
  l'API LiveTv d'Emby.

Recommandation d'installation : réserver la bibliothèque « AI Suggestions »
(accès par dossier du tableau de bord) aux comptes disposant du droit
d'enregistrement — le dashboard reste maître des accès, le plugin ne modifie
jamais les comptes.

#### Reco visionnage conforme aux droits (v1.13.12.0)

L'intérêt de visionnement étant **par usager**, la recommandation « Watch
Tonight » respecte désormais les droits de l'usager demandeur (policy lue à
chaud, jamais en cache) :

- **TV en direct** (`EnableLiveTvAccess`) : **l'EPG n'est consulté que si
  l'usager porte ce droit**. Sans le droit, les tools EPG du run
  (`epg_tonight`/`epg_series`/`epg_movies` et la jambe EPG de `find`) renvoient
  un résultat **vide et légitime** (note explicite, le LLM réoriente), le
  snapshot EPG de validation est sauté et les recos live pures sont écartées
  (conservées seulement si enrichies d'un `library_id`, donc watchables depuis
  la bibliothèque). Avec le droit, le comportement est inchangé.
- **Accès médiathèque** (`EnableAllFolders`/`EnabledFolders`) : la réserve
  bibliothèque et les séries « prêtes à dévorer » ne proposent que des items
  des bibliothèques accessibles à l'usager. No-op si non restrictif ;
  fail-open si la résolution échoue (une indisponibilité ne vide jamais les
  recos). Le bucket « enregistrements » (décision foyer) et le profil de goût
  (historique déjà visionné) ne sont pas filtrés.
- **Page Recommandations** : `/Plugins/LLMAI/Recos` et `/Plugins/LLMAI/Tonight`
  portent les droits de l'usager (`CanRecord`, `CanLiveTv`) — sans droit TV en
  direct, le bouton « Regarder en direct » est masqué ; sans droit
  d'enregistrement, le bouton « Programmer » des cartes tonight l'est aussi
  (le refus natif Emby reste le filet).
- La suppression de médias n'a aucun impact : le plugin ne supprime jamais de
  médias.

#### Contrôle parental dans « Watch Tonight » (v1.13.15.0)

Les candidats des recos « Watch Tonight » respectent désormais la section
**Contrôle parental** de la policy de l'usager demandeur (pattern v1.13.12.0 :
dit au LLM en amont, imposé mécaniquement en aval) :

- **Limite parentale** (`MaxParentalRating`) : la réserve bibliothèque, les
  séries « prêtes à dévorer » et les recos `recording`/`library` sont filtrées
  sur la cote héritée native de l'item ; les recos EPG sont vérifiées sur la
  cote textuelle du programme, normalisée d'abord par le plugin Classification
  Mapper (si installé) puis par la table parentale du serveur — la même liste
  que le menu de limite du dashboard.
- **Non coté** (`BlockUnratedItems`) : un item sans cote (ou marqué NR) est
  écarté seulement si son type figure dans la liste de la policy — comme Emby
  natif. Les cotes non reconnues par la table serveur (pas de score natif)
  ne sont **jamais** bloquées (pas de décision forcée) : conservées et
  comptées à part dans le journal — l'audit `ratings_check` signale ce désordre.
- **Tags** (« Exclure le tag » / « Exclure tous sauf le tag ») : les deux
  modes de la page Contrôle parental sont impliqués — liste noire
  (`BlockedTags`, un tag porté → écarté) et liste blanche
  (`IsTagBlockingModeInclusive`, seul un tag listé est visible), cette
  dernière avec les deux sous-modes `AllowTagOrRating` (tag autorisé contourne
  ou non la limite). Pour un épisode, les tags de la série porteuse sont
  consultés. Cas dégénéré assumé : une liste blanche stricte peut ne rien
  laisser de recommandable — le run produit alors moins de recos **avec une
  explication affichée à l'usager** (`Warning` de la réponse Tonight) au lieu
  d'une liste courte muette.
- Le filtrage parental est **no-op** pour un usager sans règle, fail-open par
  item illisible, et les surfaces natives (tag/collection/playlist/favoris)
  n'héritent que des recos déjà validées — elles ne contiennent jamais d'item
  que la policy cache.

#### Playlists « AI Tonight » conformes aux droits (v1.13.16.0)

Le contrôle parental Emby est **listing-only** (validé empiriquement sur
4.10 : limite et tags filtrent les listings, mais la lecture d'un item visible
— y compris depuis une playlist — n'est PAS bloquée). La playlist publique
unique était donc un **contourne-ment** : un item au-dessus de la limite d'un
compte restreint, rempli par le run d'un usager sans limite, y restait lisible
par ce compte. Deux surfaces remplacent l'ancienne playlist unique :

- **Playlist privée par usager** (« AI Tonight · {usager} », `IsPublic=false`)
  : chaque run rafraîchit la playlist du run avec SES recos (déjà filtrées par
  sa policy) — plus de course de remplissage entre comptes.
- **Playlist publique foyer** (« AI Tonight », `IsPublic=true`) : remplie
  uniquement par les runs de l'usager « Tonight », avec **intersection
  parentale** — un item est écarté si un seul usager actif porte une règle qui
  l'interdit (même verdict que le gate des recos). La surface foyer ne peut
  plus exposer ce qu'un compte ne peut pas déjà lire.
- **Audit aligné (volet sécurité de `system_audit`)** : le check des surfaces
  couvre publique + privées, avec le verdict parental COMPLET du gate (limite,
  tags noirs/blancs, non cotés, tags de série — l'ancien check ne voyait que
  la limite) et un libellé honnête : « il peut les LIRE depuis la playlist ».
- Modèle de visibilité des playlists Emby documenté dans
  [Surfaces natives](#playlists-ai-tonight-privée-par-usager--publique-foyer-watch-bucket).

### Surfaces natives (bibliothèque .strm, genre, collection)

Trois leviers **opt-in** (défaut `false`) qui exposent les recos directement dans
Emby, au-delà de la page web. Tous sont générés par la **tâche planifiée** et
détaillés dans [Surfaces natives des recommandations](#surfaces-natives-des-recommandations).

- `StrmLibraryEnabled` (bool, défaut `false`) — écrit une carte
  `.strm`+`.nfo`+poster par reco du **record bucket** dans la bibliothèque Emby
  nommée `StrmLibraryName`. Alternative manuelle à `AutoProgram` (les deux
  cohabitent, le dedup évite les timers en double).
- `StrmLibraryName` (chaîne, défaut `""`) — **nom exact** de la bibliothèque Emby
  dédiée (casse ignorée). L'utilisateur doit d'abord créer dans Emby une
  bibliothèque de type **Films** (ou Contenu mixte) pointant vers un dossier vide.
- `StrmSecret` (chaîne, auto-générée) — jeton de capacité vérifié par l'endpoint
  `/Plugins/LLMAI/Activate`. Auto-généré au premier run, jamais à saisir.
- `TonightGenreTagEnabled` (bool, défaut `false`) — ajoute le **tag** `AI Tonight`
  aux items Emby du **watch bucket** (modifie les métadonnées réelles ; ex-genre,
  migré en v1.13.3). Scope isolé du genre `AI Suggestion` de la bibliothèque
  `.strm`.
- `TonightCollectionEnabled` (bool, défaut `false`) — maintient une collection
  (BoxSet) `AI Tonight` des items du watch bucket. **Non destructive** (items
  référencés, jamais copiés). Indépendante du genre (les deux cohabitent).

> 📌 `StrmLibraryName` doit correspondre au **nom exact** affiché dans le dashboard
> Emby (l'UserView est slugifié avec des tirets ; un nom avec `_` peut ne pas
> matcher). En cas de « bibliothèque introuvable », recopier le nom du dashboard.

### Divers

`TmdbLanguage`, `TmdbLangPriority` (priorité des langues du **synopsis** des fiches
TMDB lors de l'identification des enregistrements — codes séparés par des virgules,
ex. `fr-CA, fr-FR, en-US` ; vide = comportement par défaut, voir
[Langue des fiches](#langue-des-fiches-v115)), `SearXngUrl` (recherche web auto-hébergée — [SearXNG](https://docs.searxng.org/)),
`SearXngEngines` (moteurs imposés à l'instance SearXNG, noms exacts séparés par des
virgules — vide = surface générale de l'instance ; s'applique à l'outil `web_search` et
au S3 des orphelins ; noms exacts visibles sur `/config` de l'instance, testables par la
sonde « Tester SearXNG »), `WebFetchDirect`,
`NewReleaseSources` (sources de l'outil `new_releases`, une par ligne — migré depuis
l'ancienne paire `ShowbizzUrl` / `ShowbizzPattern` — valables au premier run après
enregistrement, et vérifiables via le bouton « Tester les sources » de la page), `RagDirectives` (directives additionnelles injectées
dans le prompt — installée par défaut avec la directive de base localisée, réinitialisable
en un clic, voir [Aides de la page de configuration](#aides-de-la-page-de-configuration)),
`ResponseLanguage` (langue de sortie du LLM — voir ci-dessous),
`ScheduleTask` / `ScheduleTaskMovies` (cron de la tâche planifiée),
`LogLevel` (`normal` / `debug` / `trace`, voir ci-dessous) avec les surcharges `LogLevelLlm`, `LogLevelOrphan` et `LogLevelEpg` (vide = hériter du niveau global) ; `DebugVerbose` est l'ancienne case, lue comme `trace` tant que `LogLevel` est vide.

### Niveau du journal

Le plugin filtre lui-même la verbosité de ses lignes `[LLM_AI]` : ce qui passe le filtre est écrit dans le journal d'Emby en `Info`, avec une étiquette `[DEBUG]` ou `[TRACE]` dans le texte. Le niveau Debug d'Emby n'a donc pas à être activé. Les avertissements et les erreurs sont toujours écrits, quel que soit le niveau.

| Niveau (libellé affiché) | Contenu |
|---|---|
| `normal` — Normal (défaut) | Bilans, backend retenu, avertissements, erreurs. |
| `debug` — Détaillé (Debug) | Ajoute les détails de décision : filtres du guide TV (listes blanches, rejets avec échantillons), résultats d'outils tronqués. |
| `trace` — Très détaillé (Trace) | Ajoute les textes bruts : prompts système et utilisateur, réponses complètes, résultats d'outils (jusqu'à 1 500 caractères), digest d'audit, et, pour chaque élément traité par la tâche d'identification, l'état, la langue de recherche et l'ordre des synopsis. Journal volumineux et contenu sensible : usage ponctuel. |

`LogLevel` fixe le niveau global ; `LogLevelLlm` (agent LLM), `LogLevelOrphan` (identification et audit des enregistrements) et `LogLevelEpg` (guide TV) le surchargent pour leur domaine (vide = hériter). Une valeur inconnue est ignorée (le niveau global s'applique). Tant que `LogLevel` est vide, l'ancienne case `DebugVerbose` à `true` équivaut à `trace` partout.

### Langue de réponse du LLM

`ResponseLanguage` fixe la langue du **texte en prose** de l'LLM — raisons des
recommandations (champ `reason` des cartes), enrichissement des pastilles `.strm`, chat,
rapport d'audit (modes single et dosé) et fiche mémoire. **`Auto` (vide) = la langue de
l'interface Emby** (`UICulture`, repli anglais) ; toute valeur explicite (`Français`,
`English`, `Español`, `Deutsch`, `Italiano`, `Português`…) est respectée telle quelle.
Les **infos EPG ne se traduisent jamais** : la directive demande de recopier titres et
synopsis **exactement tels qu'ils figurent dans les résultats de `get_emby_info`** (un
titre modifié casse le rattachement au programme EPG) — la langue de la prose n'habille
que le texte ajouté autour. Les noms de champs JSON techniques restent inchangés. Select
sur la page de config : `Auto`, `Français`, `English`, `Español`, `Deutsch`, `Italiano`,
`Português`. **Les métadonnées d'identification S1/S2/S3 suivent une autre règle**
(langue de la bibliothèque Emby, sinon du programme — voir
[Langue des fiches](#langue-des-fiches-v115)).

Les **chaînes d'interface du plugin** (pages, cartes du chat admin — libellés,
détails, toasts — et messages d'erreur des endpoints) suivent **toujours** la
langue d'affichage Emby, indépendamment de ce réglage (v1.15.0.2).

### Audit santé

Endpoint **à la demande** (admin uniquement) `GET /Plugins/LLMAI/Audit` qui produit un
rapport de santé du serveur. Indépendant de la recommandation (run agent dédié, outil
`system_audit`). Voir [Audit santé](#audit-santé).

- `AuditEnabled` (bool, défaut `true`) — active l'endpoint et le bouton « Lancer l'audit ».
  `false` = l'endpoint renvoie une réponse désactivée (pas de run LLM). L'endpoint reste
  réservé aux administrateurs.
- `AuditRemediationEnabled` (bool, **défaut `false` — opt-in explicite**) — si coché, le
  LLM peut **exécuter** les trois actions de remédiation (`stop_session`,
  `trigger_task`, `send_message`) pendant l'audit. Tant que décoché, ces actions
  renvoient une erreur et le LLM se contente de les **recommander** dans le rapport.
  Double contrôle : le prompt d'audit demande de toute façon au LLM de ne JAMAIS agir
  sans demande explicite — ce flag n'ouvre que la *capacité*, pas l'autonomie.
  Depuis v1.13.30, ces trois actions ont aussi un chemin **chat** en deux phases
  (carte « Approuver / Refuser »), disponible sans ce flag — les primitives sont
  partagées (`ServerRemediation`), la config ne gouverne que le chemin direct de l'audit.
- **Surfaces foyer (v1.13.13.0, verdicts complets v1.13.16.0)** — le volet
  sécurité de l'audit vérifie aussi la cohérence d'accès des surfaces du
  plugin : playlists **« AI Tonight »** (publique foyer ET privées par usager —
  items hors des bibliothèques partagées avec l'usager, ou ne passant pas son
  contrôle parental complet → ⚠️, avec le libellé « il peut les LIRE depuis
  la playlist ») et bibliothèque **.strm** (accès sans droit d'enregistrement
  → ⚠️, droit sans accès → ℹ️). L'admin décide ensuite « qui a accès à quoi »
  dans le dashboard ; le plugin ne modifie jamais les comptes.
- **Contrôle parental : collection et règles de tags (v1.13.17.0)** — suite à la
  validation empirique du BoxSet (le listing de ses membres est filtré
  **nativement** par Emby pour un compte restreint ; le container reste
  toujours visible même quand sa cote agrégée dépasse la limite — la
  collection n'est **pas** un contournement, contrairement à la playlist) :
  membres de la collection **« AI Tonight »** au-dessus de la limite d'un
  compte restreint → ℹ️ info (masqués de son listing, « accessibles par accès
  direct à l'id — comportement Emby natif ») ; `BlockedTags`/`IncludeTags`
  ne matchant **aucun** item de la bibliothèque (coquille de frappe = règle
  aveugle : règle noire sans protection, liste blanche sur-bloquante) → ⚠️ ;
  usager « Tonight » lui-même restreint → ℹ️ (l'intersection de la publique
  vaut sa propre policy). Résumé ✅ quand les règles sont opérantes.
- **Hygiène des cotes (v1.13.14.0)** — l'action `ratings_check` de l'audit compare
  les cotes (`OfficialRating`) des films/séries et de l'EPG à la table parentale
  intégrée du serveur : des cotes non reconnues rendent la limite parentale
  **aveugle** sur ces items → ⚠️ avec la liste des valeurs fautives et un conseil
  de normalisation (ex. plugin Classification Mapper). Marqueurs « non coté »
  (NR…) comptés à part ; EPG en ℹ️ info (cotes brutes du guide, jamais
  normalisées).
- `AuditMode` (`single` | `deterministic`, défaut `single`) — stratégie d'exécution :
  - `single` — une boucle agent : le LLM appelle lui-même `system_audit` de façon
    adaptative (peut creuser un journal suite à un constat). Convient à un modèle
    costaud / cloud. **Seul mode où la remédiation peut être exécutée** (si le flag est
    activé).
  - `deterministic` — le C# rassemble toutes les sondes read-only (zéro appel LLM
    pour le rassemblement), puis un seul passage LLM **sans outils** synthétise le
    rapport à partir du digest. Conçu pour un modèle local/modeste (ex. gemma4) : on
    retire du LLM l'orchestration multi-outils pour ne garder que la synthèse de texte
    fourni. Remédiation report-only (l'LLM n'a pas d'outil pour l'exécuter).
- `AuditPrompt` — template du prompt envoyé au LLM (message user). L'éventuel
  paramètre `Focus` de l'endpoint est appendé à l'exécution pour orienter l'audit.

Le **dernier rapport réussi** est persisté (`audit_report.json`, voir
[Audit santé](#audit-santé)) et affiché par défaut au chargement de la page —
`GET /Plugins/LLMAI/Audit?Last=true` le renvoie sans exécuter d'audit (zéro LLM).

### Validation des liens de fiches (validate_links)

**Lecture seule absolue** : vérifie la cohérence des ids de fiches (TMDB/IMDb/TVDB) des
films et séries de la bibliothèque. Pour chaque item, la fiche TMDB visée par son id est
relue (un seul appel `append_to_response=external_ids,translations,alternative_titles` — TVDB n'est jamais
interrogé directement : l'axe tvdb se croise via `external_ids.tvdb_id`) puis comparée
sur les axes indépendants d'identité : imdb, tvdb, clé de titre exacte (normalisée, y
compris les traductions fr **et les titres alternatifs du Canada** de la fiche) et année (doctrine saison-vs-série pour les
séries). Le verdict est rendu **côté serveur en C# déterministe** — le LLM ne fait que
rapporter (le banc de comparaison a montré les modèles incapables de tenir seuls la
règle « l'id qui a servi à trouver la fiche n'est jamais une preuve »).

- **Verdicts** : `corroboré` (titre + année ou ids d'accord) ; `variante` (ids
  corroborés, titre relié par traduction/régionalisme — fr-CA/fr-FR absorbés via les
  traductions fr et les titres alternatifs du Canada ; esperluette « & » ≡ « et »,
  numéraux romains « II » ≡ « 2 », similitude de tokens Jaccard ≥ 0,6 avec ≥ 2
  communs) ; `interne-EPG` (ids zap2it/gracenote/trakt uniquement — comptés,
  jamais validés) ; `non vérifiable` (fiche introuvable ou muette, ou clé TMDB absente
  — fail-closed, zéro appel) ; `à réviser` (signaux faibles ou contradictoires :
  contenance de titre sans id indépendant, homonyme d'année, numéro de suite divergent,
  fiche croisée film↔série, ids corroborés mais titre sans rapport) ; `divergent`
  (valeur d'id présente contradictoire, ou double réfutation titre + année — la seule
  classe actionnable).
- **Tool chat admin `validate_links`** : sélection libre — `items` (ids d'items,
  obtenus via `get_emby_info action="find"`), `library` (nom ou chemin de
  bibliothèque), `since` (date d'ajout `aaaa-mm-jj`) ou `full` (re-scan complet par
  date d'ajout, plafond 1000). Sans sélecteur → erreur. Ne touche jamais le curseur
  d'audit.
- **Action `system_audit action="links_check"`** : audit **incrémental à curseur** —
  chaque passage traite au plus `ValidateLinksMaxItems` items (défaut 300, plafond dur
  1000) **ajoutés depuis le dernier passage** (curseur `validate_links_state.json` ;
  `full=true` reprend la baseline depuis le plus ancien ; premier passage sans marque =
  baseline drainée sur plusieurs passages). Throttle fixe 300 ms/appel TMDB (~33
  requêtes/10 s, sous le plafond de débit du service).
- **Aucune écriture** : aucun id, tag, verrou ni métadonnée n'est modifié — retirer un
  id fautif dans l'éditeur Emby reste un geste manuel. Une cloche admin part
  **seulement** si des items divergents sont détectés (lien profond de la fiche Emby
  dans l'URL et la description).

### Recherche « Identifier » assistée (dialogue Identifier d'Emby)

L'extension se place comme **fournisseur de recherche** dans le dialogue natif
**Identifier** d'Emby (menu ⋮ d'un film ou d'une série → « Identifier »), types
**film + série** — le même S0 que la passe orphelins, dans l'autre sens : l'humain
ouvre le dialogue, le plugin alimente la liste, l'humain choisit.

- **Candidats servis** : recherche-liste TMDB **sans filtre d'année** (doctrine
  cascade v2.4.4 — une année de surface, thème ou saison, ne doit jamais masquer la
  fiche ; l'année reste un indice de rangement), en chaîne de langues (`TmdbLangPriority`,
  puis langue de l'item, puis en-US), arrêt au premier **titre exact**. Les ids
  **saisis dans le dialogue** (champs TMDB/IMDb) sont résolus directement en tête —
  l'acte de saisie est la corroboration. En complément, un **renfort LLM** (miroir S2
  de la passe orphelins, budget 25 s, plafond 2 relectures TMDB) ne propose QUE
  quand aucun titre exact n'a émergé — chaque proposition est relue sur TMDB et
  corroborée (titre exact du guide OU année concordante saisie), jamais appliquée
  sur la foi du LLM. Quand même rien d'exact, un **renfort web** (miroir S3 :
  SearXNG auto-hébergée, ids IMDb/TMDB extraits des résultats web, plafond
  3 relectures TMDB, budget 8 s) prend le relais — sans `SearXngUrl`, la phase
  saute silencieusement. Deux règles (v2.23.1) : **l'ancrage web est une
  preuve** — un résultat web portant le titre du guide (clé exacte, l'ancrage
  S3) fait servir sa fiche même quand le titre de l'œuvre diffère (cas « La
  dernière séance de Freud » : le titre québécois n'existe dans aucune base
  interrogeable — TMDB search = 0 dans toutes les langues, MCC en v.o. seule ;
  seul l'IMDb fr-ca et les pages médias québécoises portent l'équivalence) ;
  **sans ancrage, la fiche web est servie en queue** (jamais jetée — le
  dialogue est une liste à choisir ; le bras LLM reste lui strict). Poster
  w500 servis sur les cartes ; résultats cache 24 h (l'ancrage y survit).
- **Rangement** : id saisi / titre exact d'abord, **ancrage web** ensuite,
  année concordante ensuite, ordre TMDB brut / fiche web sans preuve en
  dernier.
- **Le fournisseur ne pose rien** : la fiche choisie est appliquée par le geste
  standard d'Emby (pose des ids + rafraîchissement complet ; Emby lève les verrous
  de l'item — comportement natif, l'usager est autoritaire). L'audit aval reste le
  filet : côté DVR, le watcher (§ [Identification des orphelins](#identification-des-enregistrements-orphelins))
  juge l'id appliqué contre la vérité EPG figée.
- **Visibilité** : pour un item EXISTANT, le dialogue ne consulte que les fournisseurs
  **activés dans la bibliothèque de l'item** (mécanique serveur, décompilé
  4.10.2.0) — l'extension s'arme seule dans chaque bibliothèque (types Movie/Series
  seulement, idempotent, désarmé si le toggle ou la clé TMDB disparaissent). Pour
  une fiche « nouvelle » (dialogue sans item), aucune activation n'est requise.
  Mécanique du dialogue (field-validé banc v2.23.0) : il liste les candidats du
  premier fournisseur qui en renvoie ; les suivants ne complètent que par id
  commun. L'armeur écrit « LLM_AI » en fin des listes d'activés ET d'ordre
  (`MetadataFetcherOrder`, sans rien réordonner) — sur une bibliothèque dont la
  liste d'ordre était vide, le fournisseur devient index 0 et est consulté EN
  TÊTE (les natifs absents de la liste restent à l'ordre par défaut) : nos
  candidats rangés s'affichent, les banques natives fusionnent par id derrière
  et prennent seules la main si le plugin ne trouve rien ; réordonnancement
  possible dans les paramètres de chaque bibliothèque.
- **Aucune écriture automatique** : l'interface de métadonnées portée par le
  fournisseur (exigée par l'énumération du serveur) est volontairement muette —
  zéro I/O, zéro LLM dans les refreshs automatiques ; la recherche n'est jamais
  consultée en automatique. Non destructif : aucune écriture sans sélection de
  votre part. Toggle `IdentifyAiSearchEnabled` (défaut : coché, opt-out).

### Identification des enregistrements orphelins

Tâche planifiée **quotidienne 04:00** qui identifie les **items de bibliothèque non
identifiés** (films/séries issus d'enregistrements DVR **terminés** — une fois
l'enregistrement terminé, Emby importe l'item dans une bibliothèque où il vit comme
un `Movie`/`Series` normal ; aucun id IMDb/TMDB/TVDB = identification échouée, souvent
des titres québécois absents du catalogue TMDB/TVDB). Voir [Identification des orphelins](#identification-des-enregistrements-orphelins).

- `OrphanIdentifyEnabled` (bool, **défaut `false` — opt-in explicite**) — active la
  tâche. `false` = la tâche est inactive (no-op). Modifie des métadonnées
  d'enregistrements — d'où l'opt-in.
- `OrphanIdentifyDryRun` (bool, défaut `false`) — si coché, la tâche **n'écrit rien** :
  elle logue seulement les orphelins trouvés et la résolution proposée (S1/S2/S3) + un
  bilan. Sert à valider la qualité des résolutions avant de basculer en application
  automatique. À garder cochée pour les premiers runs.
- `OrphanSearXngEnabled` (bool, défaut `true`) — active l'étape **S3** (recherche web
  SearXNG → id IMDb → validation TMDB + juge synopsis) pour les titres que S1 et S2 ne
  résolvent pas. Inopérant si ni SearXNG ni clé Ollama ne sont configurés.
- `OrphanRetryNeedsReview` (bool, défaut `false`) — si coché, retraite les items
  `llmai-needs-review` (au lieu de les ignorer) pour y repasser S3 ; en cas de
  résolution, le tag devient `llmai-identified`. Les déjà-identifiés restent ignorés.
- `OrphanEmbyFirstPass` (bool, défaut `true`) — active l'étape **S0** : premier tri
  par la **recherche native Emby** (moteur du dialogue « Identifier », clés TMDB/TVDB
  du serveur) avant la recherche TMDB multilingue S1. Chaque candidat passe la même
  porte de conformité (titre + année + **juge de synopsis**) ; un mauvais match natif
  est rejeté et la chaîne S1→S2→S3 se poursuit.
- `OrphanValidateOnRecordingEnd` (bool, **défaut `false` — opt-in**) — active la
  **validation à la fin de chaque enregistrement** (`RecordingWatcher`, événements
  `RecordingEnded`/`ItemAdded`) : le plugin fige la **vérité EPG** (titre/synopsis/année
  du programme du guide) avant que l'identification automatique d'Emby ne puisse
  écraser le synopsis (le filet `ItemAdded` ne fige que le **chemin** — les
  métadonnées d'un item à l'import dérivent de la fiche native, jamais du guide,
  et ne doivent jamais alimenter le juge), puis audite l'id posé par Emby avec le
  juge de synopsis —
  **match** → verrous + tag identifié ; **mismatch** → ids retirés, retour à l'état
  EPG et reprise immédiate du pipeline d'identification. Les enregistrements non
  identifiés passent immédiatement. Activable sans redémarrage ; respecte le dry-run.
  La passe nocturne 04 h reste en filet. Limites : les enregistrements déjà faussement
  identifiés avant l'activation ne sont rattrapables que si la vérité EPG est encore
  disponible (fenêtre du guide ou snapshot existant).
- `OrphanAuditTaggedIds` (bool, **défaut `false` — opt-in**) — à la passe 04 h, audite
  les items `llmai-not-found`/`llmai-needs-review` qui ont **reçu un id Emby
  entre-temps** : la fiche TMDB de l'id posé est confrontée au titre de l'item —
  **match** → verrous + tag `llmai-identified` ; **mismatch** (titre divergent :
  traduction, homonyme) → tag `llmai-needs-review` avec **ids conservés** — la garde
  lexicale ne voit pas les titres traduits (ex. « Erreur vitale » = « The Fatal
  Flaw ») et la reprise S1→S2→S3 échouerait pareillement ; la confirmation (ou le
  retrait de l'id) reste humaine, dans l'éditeur Emby. Respecte le dry-run.
- `OrphanExcludedTitles` (texte, une entrée par ligne, défaut vide) — champ
  « Titres exclus (un titre par ligne) » : les items dont le titre correspond
  sont ignorés d'office par la passe 04 h **et, depuis la v2.20.20, par la
  validation de fin d'enregistrement du watcher** — **avant même** la recherche
  d'orphelins ou le lancement de l'audit : aucun appel d'identification
  (S0/S1/S2/S3, donc aucun appel LLM ni recherche web), aucune étiquette.
  Correspondance : égalité exacte du titre, ou préfixe suivi d'une frontière de
  mot — une seule entrée « Le téléjournal » couvre toutes les éditions-anchor
  passées et futures, sans jamais attraper « Le téléjournaliste » ; casse et
  accents tolérés. Conçu pour les enregistrements éphémères volontairement non
  identifiés — ex. les nouvelles quotidiennes, dont chaque édition porte un
  titre-anchor propre qu'aucun catalogue ne connaît, et dont l'item n'existe
  déjà plus le matin. Au watcher, l'entrée store est **gelée** avec sa vérité
  EPG différée (pas de retrait) : retirer l'entrée de la liste redonne à la
  passe 04 h un filet pendant la rétention (7 j). Journal : entrées chargées
  énoncées au démarrage de la passe, chaque item exclu logué nominativement
  (entrée responsable citée), compteur dédié au bilan. Vide = aucun changement.
- Détail de la chaîne (v1.13.27) : quand Emby n'identifie pas une vidéo il colle une
  **date ISO en fin de titre** (date de diffusion, pas l'année de l'œuvre) — le
  pipeline la retire des requêtes et traite l'année comme **indicative** (pas de
  filtre `primary_release_year`, pas de garde ±1 an : titre lexicale + juge
  synopsis décident). S1 rejoue sans filtre d'année si la recherche filtrée
  échoue ; S3 extrait les ids **IMDb et TMDB** des URLs de résultats ; S2 accepte
  un id **TVDB** (séries), validé via `TMDB /find tvdb_id`.
- Repli de robustesse sur les bras faibles (v2.20.21 / v2.20.22) : sans synopsis
  comparable ni correspondance de titre, une simple coïncidence d'année ne suffit
  plus — une recherche web SearXNG partagée (ancrage par **clé exacte de titre**,
  jamais par contenance) confirme le candidat, l'infirme (S3 prend le relais sur
  les mêmes résultats) ou se tait (rejet vers `llmai-needs-review`, jamais un gel
  silencieux) ; et quand aucune source ne porte d'année, l'année `(xxxx)` du
  **chemin** (convention de nommage Emby) alimente la garde. Détail dans le
  flux ci-dessous.

> 💡 **Option (v2.20.17) — téléchargeurs de métadonnées natifs décochés sur la
> bibliothèque DVR : un choix selon le besoin.** Décochés (avec TMDB, SearXNG et TVDB en
> place), le plugin identifie plus sûrement mais ne complète que les champs vides
> (description, genres, affiche, année) : le studio, la distribution et l'équipe viennent
> d'Emby. Emby ne les récupère que si ses téléchargeurs sont cochés sur la
> bibliothèque : cochez-les, puis actualisez les métadonnées manquantes, soit dans le menu
> d'Emby, soit avec le bouton « actualiser les métadonnées manquantes » de la carte du chat
> admin après une identification (`POST /Plugins/LLMAI/ChatAction/RefreshMetadata`, à la
> discrétion de l'administrateur, sans toucher aux images). Pour les décocher : dans les réglages de la bibliothèque qui reçoit les
> enregistrements, décochez les téléchargeurs natifs (TheTVDB, TheMovieDb, OMDb) —
> **`LLM_AI` fait alors l'identification seul**, à partir de la vérité EPG figée à
> la fin de l'enregistrement, au lieu d'avoir à **corriger Emby après le fait**
> (retirer les ids d'une fiche erronée posée à l'import par un match de titre
> approximatif — vécu : un documentaire rattaché à une série homonyme). Vérifié en
> réel : plus aucune fiche erronée n'atterrit à l'import, et l'audit de fin
> d'enregistrement reste en filet sur les ids que `EmbyTV` écrit au démarrage du
> timer (choix du nom de dossier). L'identification est **excellente quand le
> plugin a accès à toutes ses sources** : clé **TMDB** (recherche multilingue,
> validation des ids, fiches), instance **SearXNG** (recherche web des titres
> paraphrasés qu'aucun catalogue ne connaît), clé **TVDB** (recherche de séries —
> aussi l'outil `tvdb_search` du chat) et au moins un **serveur LLM**
> (propositions d'ids + juge de synopsis) — voir [Clés API](#clés-api) et
> [Serveurs LLM](#serveurs-llm). Gardez les téléchargeurs natifs **cochés sur vos
> bibliothèques permanentes** : au déplacement du dossier, le `.nfo` transmet les
> ids validés et Emby enrichit par **id exact** (acteurs, saisons, épisodes) sans
> jamais deviner par titre. Voir
> [Identification des orphelins](#identification-des-enregistrements-orphelins).

### Régularisation cross-kind (file d'attente admin)

Panneau **admin** de la page de configuration (v1.13.31, étendu v1.14.0) qui
industrialise la recette vérifiée en réel : un enregistrement DVR mal typé (fiche
film posée sur un item **série**, ou l'inverse — taggé `llmai-cross-kind` par la
passe orphelins) ne peut pas être re-typé sur place par Emby ; en revanche,
**copier** son fichier vidéo vers une bibliothèque du type voulu avec un nommage
« Titre (Année) » fait ré-importer nativement par Emby sous le bon type
(identification directe, plus de coquille série/épisode).

La file liste deux populations :
- les items taggés `llmai-cross-kind` (« confirmés » — fiche TMDB croisée relue à
  chaque ouverture — titre/année —, fichiers source vidéo, cible suggérée, statut
  « copie faite ») ;
- les **suspects** : items taggés `llmai-not-found` dont le dossier vit sous la
  racine des enregistrements DVR (œuvre absente de TMDB — un documentaire importé
  en série par la coquille DVR ; une sonde TMDB du type opposé, acceptée sur
  **égalité exacte du titre** sans filtre d'année, peut accrocher une fiche jamais
  testée par la passe nocturne).

Pour chacun, le dialogue propose deux voies :
- **Copier** vers une bibliothèque du type visé (films/séries ou contenu mixte ;
  la bibliothèque de cartes `.strm` du plugin n'est jamais suggérée, celle qui
  contient une racine DVR l'est si elle supporte le type visé — rétention à
  considérer), dossier prérempli « Titre (Année) », nom de fichier éditable
  (nommage épisode « SxxExx » pour le cas fiche-série). La copie est **vérifiée
  par taille, idempotente** (déjà copié = ignoré ; enregistrements multiples =
  suffixe « (2)… ») et **jamais destructive** : l'original reste en place
  (invariant du repo) — le tag `llmai-regularized` marque le succès et le scan
  bibliothèque est déclenché automatiquement côté client. **Ensuite** : supprimez
  vous-même le(s) fichier(s) original(aux) du répertoire d'enregistrement — Emby
  retire l'ancien item au scan suivant (la consigne n'est affichée qu'en cas de
  succès complet).
- **Convertir sur place** (items série du répertoire DVR dont le dossier porte
  `tvshow.nfo`) : renommage du dossier en « Titre (Année) » (nom/année éditables —
  défaut : fiche, sinon année de diffusion), de la vidéo et du `.nfo` à
  l'identique (suffixe « (2)… » si plusieurs enregistrements), de `poster.jpg` en
  « Titre (Année)-poster.jpg », **réécriture du `.nfo` en racine `<movie>`** (un
  `<episodedetails>` relirait l'œuvre comme Épisode au re-import — la réécriture
  conserve aussi les métadonnées EPG, souvent la seule source pour une œuvre
  absente de TMDB) et suppression **opt-in** de `tvshow.nfo` (l'ancre série — la
  seule suppression du flux, jamais le média). Garde « enregistrement en cours »
  (ouverture exclusive) et **journal de rollback** : tout échec restaure l'état
  initial ; le tag `llmai-regularized` est posé et le scan bibliothèque
  déclenché. Dans les deux flux (copie et conversion), l'image principale de
  l'item (l'affiche EPG d'un enregistrement DVR) est en outre écrite en
  `poster.jpg` canonique du dossier cible — l'œuvre ré-importée garde son
  affiche (best-effort, idempotent ; URL distante demandée à l'endpoint image
  d'Emby, jamais à l'hôte du guide).

Le bouton **Ignorer** pose le tag `llmai-cross-kind-ignored` (l'entrée sort de la
file ; case « Afficher les entrées ignorées » pour les revoir, « Ne plus ignorer »
pour les réafficher) — utile pour une vraie série pas encore dans TVDB/TMDB (ex.
« Le téléjournal », nouvelle mouture de quelques semaines). Aucun flag de config :
les endpoints sont réservés aux administrateurs.

Notes de terrain : la copie s'exécute sous l'utilisateur `emby` — la bibliothèque
cible doit lui être **inscriptible** (`chgrp emby <dossier> && chmod g+w <dossier>`
ou `setfacl -m u:emby:rwx` + ACL par défaut pour l'héritage des nouveaux
sous-dossiers) ; un avertissement non bloquant signale une destination dans le
répertoire DVR (soumis à la rétention Emby) ou hors de toute bibliothèque ; la
conversion sur place reste sous la rétention DVR (avertissement affiché). Voir
[Composants](#composants) (`CrossKindApiService.cs`).

### Traduction IA des genres EPG (GenreCleaner)

Section **admin** de la page de config (bouton **Analyser** → propositions →
**Appliquer**). Aucun flag dédié : l'analyse et l'écriture sont réservées aux
administrateurs (elles consomment des tokens LLM et modifient la config d'un autre
plugin). Détail complet : [Traduction IA des genres EPG (GenreCleaner)](#traduction-ia-des-genres-epg-genrecleaner).

### Chat LLM (admin)

- (v2.9.0 : plus de `ChatEnabled` — le chat vit dans l'onglet **💬 Direct**
  de la page de config, qui est admin-only comme la page elle-même.)
- `ChatMemoryEnabled` (bool, défaut `false` — opt-in) — mémoire de conversation du
  chat : sessions persistées, résumé paresseux, bouton « Reprendre ». Voir
  [Mémoire de conversation](#mémoire-de-conversation).
- `ChatActionBudget` (int, défaut `10`) — budget d'actions du chat **par tour**
  (toutes surfaces confondues : cartes, timers, tags, collection, playlist, run,
  remédiation). `0` = chat en lecture seule. `ChatActionConversationCap` (int,
  défaut `30`) — borne cumulative par conversation. Depuis v1.13.30, `run_tonight_run`
  et les tools de remédiation (`stop_session`, `trigger_task`, `send_message`) sont
  **toujours proposables** : la carte d'approbation du chat remplace l'opt-in config
  (v1.13.30 a retiré `ChatTonightRunEnabled`). Voir
  [Couche d'action du chat](#couche-daction-du-chat).
- `ChatPromptsEnabled` (bool, défaut `false` — opt-in) — autorise le tool de chat
  `plugin_prompts` (lecture + proposition d'écriture des cinq prompts de la
  configuration). L'écriture est **two-phase** : proposition sérialisée puis application
  au clic « Approuver » de l'admin sur la carte de diff. Les contextes d'édition (modes
  déroulants) restent en lecture sans ce flag. Voir
  [Édition des prompts par le chat](#édition-des-prompts-par-le-chat).
- **Outils d'identification de bibliothèque (v2.21.0, admin uniquement)** —
  auditer/corriger l'identification Emby depuis le chat : `identify_list`
  (lecture seule — items à identifier : `llmai-needs-review`, `llmai-not-found`,
  orphelins sans id ; items à valider : identifiés natifs jamais audités, racines
  DVR en priorité), `identify_resolve` (lecture seule, dry-run de la cascade
  complète en mode observation — candidat retenu avec sa preuve, rejetés avec
  leurs raisons, provenance de la vérité EPG ; passe aussi sur les items
  non-orphelins pour auditer ou corriger une fiche déjà posée ; plafond 10
  par conversation), `identify_propose` / `identify_undo` (deux phases — carte
  Approuver/Refuser avec **posters côte à côte**, preuve recalculée côté serveur,
  diff exact avant/après, re-validation anti-TOCTOU des ids de fiche à
  l'exécution) et — après une approbation réussie, hors fiche croisée — le
  bouton **« Actualiser les métadonnées (manquantes, sans images) »** (v2.21.1 :
  mise en file `QueueRefresh` `FullRefresh` sans remplacement d'images, zéro
  LLM, hors budget). Voir
  [Identification de bibliothèque par le chat](#identification-de-bibliothèque-par-le-chat-v2210).
- `ExternalChatEnabled` (bool, défaut `false` — opt-in) — **chat externe pour une app
  compagnon** (script Python autonome fourni dans [`chat-external/`](../chat-external/),
  sur le même hôte, derrière son propre login) : `POST
  /Plugins/LLMAI/ChatExternal` (tour de chat pour un usager Emby résolu) et `POST
  /Plugins/LLMAI/Show` (projection de la fiche d'un item sur le client Emby actif de
  cet usager — commande `DisplayContent`, repli toast). Gates : requête **loopback
  uniquement sans X-Forwarded-For** (l'app compagnon appelle Emby directement), secret dédié
  `ExternalChatSecret` (comparaison à temps constant, généré/copié depuis la page de
  config), liste blanche `ExternalChatUsers` (noms d'usagers Emby — les administrateurs
  sont toujours refusés). Lecture seule sur la médiathèque (aucun tool
  d'action sur celle-ci, aucun audit) ; tout
  contenu est filtré par la **policy parentale de l'usager résolu** et la navigation ne
  cible que SA session. La mémoire de conversation réutilise `chat_memory.json` (clé =
  usager résolu). L'app embarque aussi le tool **`client_command`** (commandes non
  destructives sur le client actif de l'usager : projection, lecture/pause/arrêt,
  volume, état de lecture `playback_status` — position, durée restante, pistes
  actives, `series_id`/`season`/`episode` de ce qui joue, sauts en avant/arrière
  `seek` — approximatifs (la position connue du serveur a quelques secondes de
  retard) et confirmés par une RELECTURE de la position rapportée
  (~12 s max, sortie anticipée dès confirmation) : un saut non confirmé
  devient une erreur explicite plutôt qu'un succès fantôme — certains
  clients ignorent la commande de saut même quand elle est correctement
  envoyée (v2.6.1), pause/reprise/arrêt `pause`/`unpause`/`stop` — confirmés par
  relecture de l'état rapporté (`IsPaused`, fin de la lecture) : non confirmé →
  erreur explicite, jamais un succès fantôme ; un `unpause` sans pause en
  cours est refusé honnêtement (« rien à reprendre ») plutôt que
  faussement confirmé (v2.6.2, v2.6.4), contrôleur identifié —
  toutes les commandes de lecture portent `ControllingUserId` = le premier
  administrateur du serveur (alignement sur Emby.ComSkipper, repli silencieux
  sur l'usager du chat si aucun admin n'existe) ; validé en production sur
  une app TV native en livraison remux HLS : sauts consécutifs confirmés par
  le client en ~5-10 s, le lecteur téléchargeant le segment correspondant à
  la cible exacte (v2.6.3), replis confirmés — un saut direct non confirmé
  est retenté en relançant le MÊME item directement à la position cible
  (`PlayNow` + `StartPositionTicks`, sauts ≥ 30 s), re-vérifié par
  relecture ; un arrêt non confirmé est retenté par la navigation `GoHome`,
  qui ferme le lecteur web — le client signale l'arrêt lui-même ; ces
  replis ne touchent ni `pause` ni `unpause` et ne se déclenchent QUE sur
  échec de la commande directe : les clients qui honorent les commandes
  directes ne les voient jamais (v2.6.4), lancement `play_item` —
  film ou épisode ;
  une série/saison démarre à son prochain épisode non visionné (le client ne
  développe pas un id de série), épisode suivant `play_next` — « passe au
  suivant » en pleine lecture, confirmé par une RELECTURE de ce que le client
  joue réellement : si la bibliothèque compte des occurrences dupliquées — deux
  épisodes DIFFÉRENTS sous le même (saison, épisode), par exemple une série
  répartie sur deux répertoires — le client joue le jumeau principal du numéro
  demandé (vérifié sur client Android TV 3.5.55) ; le plugin annonce donc la
  vérité du client et non sa prédiction, et une bascule non confirmée en ~6 s
  devient une erreur explicite plutôt qu'un succès fantôme (v1.13.25–26),
  sous-titres on/off `set_subtitle_track` et
  changement de piste sonore `set_audio_track` — off, langue ou n° de piste, toast
  court uniquement après une bascule de piste réussie) et le tool
  **`record_program`** (enregistrement DVR à la voix — réservation sans effet,
  création du timer à la confirmation par le code à 4 chiffres généré serveur et
  livré hors bande, verrou 15 min après 3 codes erronés, quota/jour compté à
  l'effet seulement ; opt-in `ExternalChatRecordingsEnabled` + liste dédiée
  `ExternalChatRecordingUsers` + quota `ExternalChatRecordingMaxPerDay`, défaut
  3 ; la ligne « ⏳ À confirmer » du bucket est affichée avec le code dans la
  langue de l'usager, v1.13.23–24). Sa page offre une **dictée vocale 🎤** (Chrome/Edge
  — HTTPS requis hors localhost). Voir [`chat-external/README.md`](../chat-external/README.md)
  (version anglaise : [`chat-external/README-EN.md`](../chat-external/README-EN.md)).

### Mémoire réflexive (expérimental)

Trois flags opt-in (voir [Mémoire réflexive](#mémoire-réflexive)) :

- `DecisionLogEnabled` (bool, défaut `false`) — journalise chaque reco émise
  avec sa **raison** LLM et le **menu de candidats** du run (`decisions.json` +
  `run_pool.json`), et fige les métadonnées EPG éphémères (`epg_snapshot.json`).
  Double écriture du journal RecoLog de la boucle classique (qui le lit encore).
- `PlaybackTelemetryEnabled` (bool, défaut `false`) — journalise chaque lecture
  terminée (`playback.json`) : pourcentage visionné quand le client le remonte
  (rejet immédiat < 5 %, abandon 5–50 %, contenu validé > 80 %) et **titre + nom
  de série figés au moment de la lecture** — la clé de la jointure en cascade
  de l'analyse (v2.7.2 : l'épisode enregistré d'une reco compte comme
  consommation ; une carte `.strm` activée est un signal positif distinct).
  **Profil enrichi v2.14.0** : genres + classification normalisés, année, type,
  position dans la série, début de lecture, méthode, langues audio/sous-titres,
  ids de session — tous figés au moment de la lecture (l'item DVR disparaît
  souvent avant l'analyse hebdo).
- `MemoryCardEnabled` (bool, défaut `false`) — tâche hebdomadaire (dimanche
  4 h 40) : le LLM réécrit sa **fiche mémoire** (~250 mots, `memory_card.json`,
  versionnée, 4 versions conservées) ; quand active, la fiche REMPLACE la
  directive de la boucle de rétroaction dans les prompts. La fiche pilote la
  **manière** de recommander, jamais la décision d'en faire — une consigne
  d'arrêt qu'elle contient est sans effet (v2.7.3). Édition admin possible
  sur la page de configuration.
  **Limite : la fiche est celle du foyer.** Un seul texte, écrit à partir des
  événements de tous les usagers et réinjecté tel quel dans le prompt de chacun
  (« AI Tonight » par usager compris) : elle ne distingue pas les profils. Avec
  des profils très différents (enfants et adultes), la laisser désactivée — la
  directive de la boucle classique, propre à chaque usager
  (`RecoFeedbackEnabled`), s'applique alors. Le contrôle parental et le garde
  « déjà vu » restent appliqués par usager, fiche active ou non.

---

## Optimiser le plugin

Le plugin fonctionne avec une simple clé d'IA, mais ses résultats — surtout
l'identification des enregistrements — dépendent des **sources auxquelles il a accès**.
Chaque ajout ci-dessous est facultatif et indépendant. Le bouton **Tester** de la page de
configuration valide chacun avant de compter dessus.

| Ajout | Ce que ça change | Où le régler |
|---|---|---|
| **Clé TMDB** | Recherche multilingue, validation des ids, fiches complètes. Sans elle, les fiches restent pauvres et plusieurs étapes d'identification en dépendent. | [Clés API](#clés-api) (`TmdbApiKey` ou variable `TMDB_API_KEY`) |
| **SearXNG** (recherche web auto-hébergée) | Retrouve les titres paraphrasés qu'aucun catalogue ne connaît (étape S3 de l'identification), confirme ou infirme un candidat douteux, et alimente l'outil `web_search` du chat. Sans lui, l'étape S3 est inopérante (repli sur la recherche Ollama cloud si une clé existe). | `SearXngUrl`, `SearXngEngines` (facultatif), `OrphanSearXngEnabled` — voir [Identification des enregistrements orphelins](#identification-des-enregistrements-orphelins) |
| **Clé TVDB** | Propose des ids de séries validés ensuite via TMDB ; active l'outil `tvdb_search` du chat. | [Clés API](#clés-api) (`TvdbApiKey` ou `TVDB_API_KEY`) |
| **Plusieurs serveurs d'IA** | Bascule automatique si un service est en panne ou à court de quota ; un modèle en ligne et un modèle local peuvent se compléter. | [Serveurs LLM](#serveurs-llm) (priorités) |
| **Téléchargeurs natifs décochés sur la bibliothèque DVR** | **Option avancée — par défaut, laissez Emby faire** (le plugin complète Emby, il ne le remplace pas). Cochés : Emby fournit toutes les métadonnées (studio, distribution, équipe…), au risque de rares fausses fiches. Décochés, avec TMDB, SearXNG et TVDB en place : le plugin identifie seul à partir du guide TV, plus sûrement : il trouve le bon identifiant et ne complète que les champs vides (description, genres, affiche, année) ; le reste (studio, distribution, équipe) n'est récupéré par Emby que si ses téléchargeurs sont cochés sur la bibliothèque : cochez-les, puis actualisez les métadonnées manquantes (menu d'Emby, ou bouton d'actualisation de la carte d'identification du chat admin). Toujours **cochés** sur les bibliothèques permanentes. | Réglages de la bibliothèque dans Emby ; voir la recommandation dans [Identification des enregistrements orphelins](#identification-des-enregistrements-orphelins) |
| **GenreCleaner et Classification Mapper** | Un vocabulaire commun pour les genres et les classifications d'âge : comparaisons plus justes entre le guide et la bibliothèque. | [Traduction IA des genres](#traduction-ia-des-genres-epg-genrecleaner), [Classifications officielles](#classifications-officielles-classification-mapper) |

### Points d'attention

- **SearXNG** est à installer soi-même. Son interface doit accepter le format JSON
  (sinon le test renvoie un refus 403 explicite). `SearXngEngines` impose des moteurs
  précis ; vide, l'instance utilise sa surface générale. Le bouton **Tester SearXNG** liste
  les moteurs qui ont réellement répondu.
- **Clés enregistrées avant de tester** : les boutons Tester relisent les clés de la
  configuration *enregistrée* ; enregistrez la page avant de tester une nouvelle clé.
- **Identification « excellente »** : elle suppose toutes les sources branchées (TMDB,
  SearXNG, TVDB) et au moins un serveur d'IA ; chaque source absente désactive une étape
  ou affaiblit un juge.
- **Modèle local** : une carte graphique d'au moins 8 Go de mémoire est le minimum
  pratique ; en dessous, préférez un service en ligne en premier (voir
  [Serveurs LLM](#serveurs-llm)).

---

## Composants

| Fichier | Classe | Rôle |
|---|---|---|
| `Plugin.cs` | `Plugin : BasePlugin<PluginConfiguration>, IHasWebPages, IHasThumbImage` | Point d'entrée. Nom `LLM_AI`, Id `e7d3…2e60`. Enregistre les pages web (config, recommandations, i18n). Version pilotée par `<AssemblyVersion>` du `.csproj`. |
| `PluginConfiguration.cs` | `PluginConfiguration` (+ `LlmBackend`, `LlmProvider`) | Toute la config persistée + serveurs multi-source. |
| `LlmScheduledTask.cs` | `LlmScheduledTask : IScheduledTask, IConfigurableScheduledTask` | Tâche planifiée globale (admin) : produit les recos **Séries / Films** en parcourant l'EPG, applique le garde-fou « déjà possédé » (`EnrichWithLibrary` sur le payload fusionné), stocke dans `Recommendations`, envoie la cloche détaillée « N nouvelles recos » (liste titre/année/chaîne/raison LLM par item, v2.20.0 ; opt-out `NotifyRecommendationsEnabled`, v2.5.0) et la notification d'échec (admins, inconditionnelle). Délègue l'orchestration à `LlmRunner`. Défaut quotidien 3 h 10 ; passe par la porte `LlmTaskGate` autour de ses runs agent. |
| `LlmTaskGate.cs` | `LlmTaskGate` (classe statique) | **Porte de concurrence des tâches LLM planifiées** (v2.2.1) : au plus `LlmMaxConcurrentTasks` runs simultanés (défaut 1) — une tâche qui arrive sur une porte pleine attend (réveil immédiat à la libération, pas de sondage) puis passe, aucun passage nocturne perdu ; un attendant annulé sort de la file sans consommer de slot. Hors porte : chat, Tonight, audit (interactifs — cascade timeout → serveur suivant). Capacité relue à chaque passage : changement de config sans redémarrage. Utilisée par `LlmScheduledTask`, `RecoAnalysisTask` et `MemoryTask`. |
| `TonightApiService.cs` | `TonightApiService : BaseApiService` | Endpoint HTTP **par usager à la demande** `GET /Plugins/LLMAI/Tonight`. Couche HTTP fine : résout l’usager puis délègue à `TonightService`. |
| `TonightService.cs` | `TonightService` (interne) | **Génération partagée** « À regarder ce soir » : profil de goût, enregistrements non visionnés, **enregistrements à venir** (timers déjà programmés, bloc auto-descriptif « ne pas re-programmer », fenêtre identique à `epg_tonight`, v2.7.0), réserve bibliothèque, séries « prêtes à dévorer » (opt-in, gate anti-spam `BingeNotified`), run LLM, enrichissement, watched-guard (marque `watched=true` les rediffusions déjà visionnées — index per-usager `BuildWatchedIndex`), **cache par usager** (statique, partagé endpoint + login). **Single-flight** (v2.19.0) : au plus un run de production par usager — registre « en vol » in-memory (`GenerateTonightAsync` wrapper + `GenerateTonightCoreAsync`), le 2ᵉ déclencheur **joint** le résultat du run en cours (TTL 10 min ; `refresh=1` explicite inclus), sources logguées (`login`/`page`/`chat`/`planifié`). Utilisé par `TonightApiService`, `TonightLoginService`, `TonightPreProduceTask` et le tool chat `run_tonight_run` (directives de session éphémères + origin chat, v1.13). |
| `AutoProgrammer.cs` | `AutoProgrammer` (interne) | Auto-programmation : crée les timers Emby (SeriesTimer / Timer unique) du **record bucket** — recos à enregistrer non possédées/non déjà programmées/hors drop list. Portage serveur de la logique « Programmer » de `recommendations.js`. `ProgramOneAsync(Reco, …)` (retour `OneOutcome`) partagé avec l'endpoint Activate. |
| `StrmLibraryGenerator.cs` | `StrmLibraryGenerator` (interne) | Bibliothèque `.strm` : écrit une carte `.strm`+`.nfo`+poster par reco du record bucket, nettoyage `.llmai_reco`, téléchargement poster TMDB (retry sans suffixe « on <chaîne> » si le titre complet n'a pas de match). Repli poster : **copie l'affiche Primary du programme EPG** si elle est un fichier local (cache disque Emby) ; une URL distante est demandée à **l'endpoint image d'Emby** (l'hôte distant de l'affiche n'est jamais contacté) — poster par défaut embarqué posé à la place. Raison loguée à chaque garde. Le `<plot>` du `.nfo` commence par le **synopsis EPG natif** (langue d'origine) puis l'enrichissement dans la langue de l'usager ; ajoute les **External IDs** `<tmdbid>`/`<imdbid>`/`<tvdbid>` quand disponibles (liens profonds TMDB/IMDb/TVDB) et la **classification `<mpaa>`** (cote EPG normalisée par le Classification Mapper — filtrage parental natif des listings, v1.13.18.0). |
| `ActivateApiService.cs` | `ActivateApiService : BaseApiService` | Endpoint `GET /Plugins/LLMAI/Activate` (DTO `[Unauthenticated]`) : programme une reco unique, notifie par toast + fait supprimer la carte par Emby en cas de succès (v1.12), puis stream `recording_activated.mp4`. Gated par `StrmSecret` + **gate de permission asynchrone** (v1.13.11.0 : lecteur identifié via sa session sans `EnableLiveTvManagement` → timers de cette activation annulés + toast dédié). |
| `ActivateFeedback.cs` | `ActivateFeedback` (statique) | Retour visuel des cartes .strm (v1.12) : toast Emby à la session qui lit la carte (session retrouvée par chemin .strm, `DisplayMessage`), suppression de la carte PAR EMBY (`FindByPath` → `DeleteItem`, différée ~60 s, succès seulement), cache anti-doublon (TTL 5 min) pour les GET multiples d'une même lecture. |
| `PermissionGate.cs` | `PermissionGate` (statique) | Gate de droits usager (v1.13.11.0) : résolution de l'usager (token de la requête ou session de lecture) et lecture de sa policy Emby **à chaud** (jamais en cache, pas de comptes propres au plugin). `CanRecordLive` = `EnableLiveTvManagement` ; `CanWatchLive` = `EnableLiveTvAccess` (v1.13.12.0). Filtrage des candidats bibliothèque par accès médiathèque (`FilterAccessible`, v1.13.12.0) et par contrôle parental (`FilterParental`/`IsParentallyAllowed`/`IsEpgAllowed` — limite `MaxParentalRating`, `BlockUnratedItems`, tags noirs/blancs, v1.13.15.0). Annulation ciblée des timers créés par une activation (`CancelCreatedTimers` — seulement les ids absents de la capture préexistante). |
| `AiTagger.cs` | `AiTagger` (statique) | Étiquetage **tags** `AI Tonight` / `AI Delete` : `AddAsync` / `RemoveAllAsync` via `UpdateToRepository` (retire aussi le genre hérité du même nom — migration v1.13.3). |
| `AiTonightCollectionManager.cs` | `AiTonightCollectionManager` (statique) | Collection `AI Tonight` : `EnsureAsync` (find-or-create BoxSet, **cumul additif v1.13.18.0** — ajoute les manquants avec dédup, run 0-reco sans effet, reset quotidien par la tâche 3 h) + `ClearAsync` via `ICollectionManager`. |
| `AiTonightCleanupTask.cs` | `AiTonightCleanupTask : IScheduledTask` | Nettoyage quotidien 03:00 : retire le tag `AI Tonight` (+ genre hérité, migration) + vide la collection (toujours actif). Porte aussi la sonde disque quotidienne (passe tag « AI Delete », opt-in). |
| `RecordingDiskManager.cs` | `RecordingDiskManager` (statique) | Seuil disque des dossiers d'enregistrements : résolution des racines DVR (**pluriel uniquement, v2.18.0 — la forme singulière est supprimée du code**), gate « sous le seuil » **multi-volumes** (chaque volume mesuré et dédoublonné, un volume plein seul suffit, fail-open), passe d'étiquetage « AI Delete » (clear-first, visionnés uniquement, **toutes racines**, plus ancien d'abord, objectif ×1.2) + notification aux administrateurs (v2.4.7 — action admin, lien aussi en description). |
| `RecoAnalysisTask.cs` | `RecoAnalysisTask : IScheduledTask` | Analyse hebdo (dimanche 04:10, opt-in `RecoFeedbackEnabled`) de la boucle de rétroaction : rapproche le journal des recos/rejets des visionnages réels (C# + `IUserDataManager`), fait produire au LLM (`RunSynthesisAsync`, sans outils) une directive par usager persistée dans `PromptDirectives`. Passe par la porte `LlmTaskGate`. Voir [Boucle de rétroaction](#boucle-de-rétroaction-des-recommandations). |
| `RecoFeedback.cs` | `RecoFeedback` / `RecoLogEntry` / `RecoDirective` (internes) | Helpers de la boucle de rétroaction : journal roulant `RecoLog` (parse/persist/prune), directives `PromptDirectives` (parse/persist/troncature), blocs de prompt réinjectés (par usager pour Tonight, fusionnés pour la tâche d'enregistrement). |
| `DecisionStore.cs` | `DecisionStore` / `DecisionEntry` / `RunPool` / `PlaybackEntry` (statique interne) | Stores de la mémoire réflexive : `decisions.json` (une reco émise par entrée, avec sa raison LLM et la version de fiche en vigueur `mv`), `run_pool.json` (le « menu » de candidats soumis à chaque run — distingue une mauvaise reco d'une erreur de classement), `playback.json` (télémétrie `PlaybackWatcher`). Contexte de run statique (`BeginRun`/`EndRun`/`ActiveRunId`) reliant le tool global `get_emby_info` au run en cours ; lectures `ParseAllDecisions/Pools/Playback`. Rétention 30 j, plafonné, fail-open. |
| `PlaybackWatcher.cs` | `PlaybackWatcher : IServerEntryPoint` | Observateur de télémétrie : branche `ISessionManager.PlaybackStopped`, écrit une entrée `playback.json` par session terminée (item, usager, durée réelle, fraction lue, source bibliothèque/.strm/direct, chaîne, client, appareil, **titre + nom de série figés au moment de la lecture** — v2.7.2, clé de la jointure en cascade de l'analyse ; **profil enrichi v2.14.0** : genres normalisés GenreCleanerMap + classification normalisée ClassificationMap + année + type + position dans la série (id/saison/épisode) + début de lecture (capté sur `PlaybackStart` — le créneau de début remplace celui de fin dans l'analyse) + méthode de lecture (DirectPlay/DirectStream/Transcode) + langues audio/sous-titres (signal VF/VO) + ids de session, tous FIGÉS — l'item DVR disparaît souvent avant l'analyse hebdo). Opt-in `PlaybackTelemetryEnabled` vérifié à chaque événement ; le % du direct est dérivé à l'analyse via `EpgSnapshotStore`. Best-effort, n'affecte jamais la lecture. |
| `EpgSnapshotStore.cs` | `EpgSnapshotStore` / `EpgSnapshotEntry` (statique interne) | Snapshot EPG (`epg_snapshot.json`, rétention 90 j) : fige les métadonnées éphémères dès l'émission au LLM (titre, synopsis ≤ 300, chaîne, **durée de diffusion** = dénominateur du % du direct, genres normalisés GenreCleanerMap, année, flags série/film) et à la création de timer (`AutoProgrammer` → `MarkTimer`). Un programme diffusé disparaît d'Emby : sans snapshot, tout ce qu'on en savait est perdu. |
| `MemoryCard.cs` | `MemoryCard` / `MemoryCardData` (statique interne) | Fiche mémoire réflexive (`memory_card.json`) : version courante + **historique immuable des 4 versions précédentes** (contrepoids anti-dérive), plafond 3000 caractères (v2.7.2 — borné assez haut pour ne jamais tronquer la section Stratégies), fail-open (échec LLM → fiche précédente). `BuildInjectionBlock` : le bloc « MÉMOIRE DE L'ASSISTANT » réinjecté dans les prompts quand `MemoryCardEnabled` — **remplace** la directive de la boucle classique (repli transparent sinon) ; cadre l'autorité de la fiche (v2.7.3) : elle pilote la manière de recommander, **toute consigne d'arrêt ou de retrait est sans effet**. |
| `MemoryTask.cs` | `MemoryTask : IScheduledTask` | Révision hebdomadaire (dimanche 4 h 40, opt-in `MemoryCardEnabled`) : jointure **100 % C#** des événements de la semaine (décisions × télémétrie par **cascade id/fenêtre direct/titre-série** — v2.7.2, un épisode enregistré d'une reco ou l'activation de sa carte `.strm` compte comme consommation × **calibration des versions de fiche** `mv` × candidats écartés des pools × vu-sans-recommandation × créneaux de lecture × **genres réellement regardés** — v2.14.0, miroir comportemental du profil de goût, genres normalisés figés dans la télémétrie + backfill des entrées plus anciennes quand l'item survit), puis **un appel LLM sans outils** réécrit la fiche (reprise de l'actuelle, sections imposées, nuance signal faible/fort, règle MISSION v2.7.3 — jamais d'ordre d'arrêt, pivots seulement, ≤ 250 mots). Passe par la porte `LlmTaskGate`. Voir [Mémoire réflexive](#mémoire-réflexive). |
| `ChatMemoryStore.cs` | `ChatMemoryStore` / `ChatMemorySession` (statique interne) | Mémoire de conversation du chat (`chat_memory.json`, par usager, 5 sessions / 30 j) : tours verbatim (compressés aux 6 derniers après résumé), résumé de session (≤ 1500 car.). `BuildInjectionBlock` : résumé de la session précédente + derniers échanges, accolé au workflow de chat (jetable — le résumé suivant le remplace). Opt-in `ChatMemoryEnabled`. Voir [Mémoire de conversation](#mémoire-de-conversation). |
| `ChatActions.cs` | `ChatActions` (statique interne) | **Couche d'action du chat** (v1.13) : 11 tools deux phases (`record_program`, `create_card`, `tag_ai_tonight`, `collection_add`/`_remove`, `playlist_add`/`_remove`, `stop_session`, `trigger_task`, `send_message`, `run_tonight_run`) réutilisant les primitives du plugin — dépôt d'une proposition (pending figé outil+arguments dans `ChatActionStore`) puis exécution à l'approbation via l'endpoint `ChatAction/Approve` (v1.13.29 ; remédiation + run toujours proposables v1.13.30 — la carte remplace l'opt-in config) ; budget par tour + par conversation (consommé à l'exécution, lots all-or-nothing), gate « un run chat à la fois », trace des items ajoutés (seuls retirables), bloc de workflow (budget + protocole deux phases), trace visuelle des actions réussies (toast Emby + libellé `TurnActions` renvoyé à la page — v1.13.1/v1.13.4). **v2.21.0** : les quatre outils d'identification (`identify_*`, voir `ChatIdentifyTools.cs`) partagent cette couche (budget, deux phases). Voir [Couche d'action du chat](#couche-daction-du-chat). |
| `ServerRemediation.cs` | `ServerRemediation` (statique interne) | **Primitives de remédiation serveur** (v1.13.30) : arrêt de lecture d'une session (PlaystateCommand Stop), déclenchement d'une tâche planifiée (`QueueScheduledTask`, exclusion des tâches cachées pour le chemin chat), message Emby à un usager (notification persistante inbox ou toast OSD). Code métier unique pour deux appelants : les tools d'action du chat (deux phases, carte) et `system_audit` (chemin direct gated `AuditRemediationEnabled`, formes JSON historiques conservées). |
| `ChatActionStore.cs` | `ChatActionStore` / `ChatPendingEmbyAction` (statique interne) | **Store des propositions d'action en attente** (v1.13.29, deux phases) : pending figé outil+arguments déposé par les tools du chat, relevé par `ChatResponse.PendingActions` (carte « Approuver / Refuser » de la page), consommé single-use par l'endpoint `ChatAction/Approve` (liaison usager+session, TTL 10 min, plafond 10 propositions/session, en mémoire uniquement — le redémarrage vide les pendings, aucun effet destructeur). **v2.21.0** : le pending peut porter une **diff visuelle** (`ChatActionDiffInfo` — posters côte à côte, preuve recalculée, avant/après) rendue sur la carte d'identification. Voir [Couche d'action du chat](#couche-daction-du-chat). |
| `ChatIdentifyTools.cs` | `IdentifyListTool` / `IdentifyResolveTool` / `IdentifyProposeTool` / `IdentifyUndoTool` (`ILlmTool`) | **Outils d'identification du chat admin** (v2.21.0) : liste des items à identifier/valider (tags + orphelins + identifiés natifs jamais audités), dry-run observé de la cascade `OrphanResolver` (plafond 10/conversation, instants de preuve figés dans un cache serveur clé `itemId` + `tmdbId`) et cartes deux phases — **diff visuel serveur** (`ChatActionDiffInfo` porté par le pending : posters côte à côte, preuve recalculée, avant/après, indices non bloquants, ids figés `expected_tmdb`/`imdb`/`tvdb` anti-TOCTOU re-vérifiés à l'exécution) et carte de retrait (ids/tags/verrous + restauration EPG possible). Réservés admin (`ParentalUser == null`), lecture seule pour les deux premiers. Voir [Identification de bibliothèque par le chat](#identification-de-bibliothèque-par-le-chat-v2210). |
| `ChatContexts.cs` | `ChatContexts` / `ChatContextDef` (statique interne) | **Contextes d'édition du chat** (v1.13.8) : cinq modes déroulants (un par prompt éditable). `BuildBlock` injecte à CHAQUE tour : guide d'édition (rôle, invariants, conventions), TEXTE COURANT du prompt (source de vérité read-modify-write, relu de la config) et langue cible résolue serveur. Porte aussi les `CommonRules` (canal de livraison ```text, read-modify-write, conventions de rédaction, langues, sauvegarde, mode exclusif) appendées en fin de bloc. La liste servie à la page et la validation `context_id` dérivent du registre `All` (une entrée = un mode). Voir [Édition des prompts par le chat](#édition-des-prompts-par-le-chat). |
| `ChatPromptStore.cs` | `ChatPromptStore` / `ChatPendingAction` (statique interne) | Store des propositions de modification en attente (`chat_pending.json`, expiration 10 min, une par conversation, par usager). `TakePagePending` (relève la carte de diff pour le tour), `PeekPagePending` (consulte sans consommer — filet nudge), `Consume` (approbation : retire l'action si elle existe, n'a pas expiré, appartient à cet usager ET à cette session). |
| `BackendOrder.cs` | `BackendOrder.MoveToFront` (interne statique, pure) | **Choix de l'IA du chat admin** (v2.24.0) : place en tête le backend dont le `Model` correspond (casse ignorée) ; les autres gardent leur ordre relatif, donc le repli reste celui de la config. Aucun backend n'est ajouté, un nom absent des backends activés laisse la liste inchangée (Warn). Appliqué dans `LlmRunner.RunChatAsync` (paramètre `preferredModel`, reçu de `ChatRequest.Backend`) juste après `ResolveBackends` ; seul `POST /Plugins/LLMAI/Chat` le renseigne — chat externe, Tonight, audit et tâches planifiées suivent la config. La liste du menu vient de `GET /Plugins/LLMAI/ChatBackends` (admin, noms de modèles seulement, ni URL ni clé) ; la page envoie le choix à chaque tour et ne le mémorise pas. |
| `ChatPromptsTool.cs` | `ChatPromptsTool : ILlmTool` | Tool de chat `plugin_prompts` (v1.13.8, opt-in `ChatPromptsEnabled`) : `list`/`get` (lecture des cinq champs) et `set` — **two-phase** : valide (liste blanche, plafond 8000 car., texte non vide, champ = mode actif) puis sérialise la proposition dans `ChatPromptStore` ; l'écriture n'a lieu qu'au clic « Approuver » (endpoint `POST /Plugins/LLMAI/ChatPrompt/Approve`, C# déterministe) — le LLM n'a AUCUN chemin d'écriture direct. Avertissement de divergence (recouvrement lexical < 25 %) porté par la carte de diff. Voir [Édition des prompts par le chat](#édition-des-prompts-par-le-chat). |
| `OrphanIdentifyTask.cs` | `OrphanIdentifyTask : IScheduledTask` | Identification quotidienne 04:00 des items bibliothèque orphelins (sans id IMDb/TMDB/TVDB — enregistrements DVR terminés importés en bibliothèque) : découverte via `ILibraryManager.GetItemList` (Movie/Series), résolution déléguée à `OrphanResolver` (SB→S0→S1→S2→S3), tags `llmai-identified`/`llmai-needs-review`/`llmai-not-found`, retry needs-review (not-found gelé), dry-run. **Exclusion par titre en tête de passe** (`OrphanExcludedTitles` — un item exclu ne coûte aucun appel ni étiquette) ; **vérité EPG différée du store** alimentant le repli film des séries (v2.16.3). Voir [Identification des orphelins](#identification-des-enregistrements-orphelins). |
| `OrphanResolver.cs` | `OrphanResolver` (classe interne) | **Résolveur partagé** (tâche 04 h + `RecordingWatcher`) : audit d'un id posé par Emby (juge synopsis — match → verrous+tag, mismatch → retrait des ids + retour à l'état EPG + reprise ; **fiche muette sans preuve corroborante** (overview vide + titre non égal + année incompatible) → même chemin que le mismatch, v2.18.0 — une fiche au titre égal ou à l'année compatible reste reportée, échec backend LLM toujours reporté), audit des taggés ayant reçu un id entre-temps (`OrphanAuditTaggedIds` — match → tag identifié, mismatch → flag needs-review **ids conservés**, titres traduits invisibles à la garde lexicale), **SB** ancrage bibliothèque (dossier frère homonyme ± année portant une fiche — candidat n° 0, curation de l'usager, règle d'année séries dédiée), **S0** recherche native Emby (`IProviderManager.GetRemoteSearchResults`, option `OrphanEmbyFirstPass`) → S1 (TMDB multilingue, marqueur de date Emby = année soft + cascade annuelle) → S2 (LLM, ids IMDb/TMDB/TVDB séries) → S3 (SearXNG, ids IMDb et TMDB des URLs), porte d'acceptation commune (année + garde lexicale + juge `JudgeSynopsisMatchAsync`, corroboration obligatoire sur les voies par id sans synopsis comparable) **suivie de la garde « fiche déjà portée »** (porteur au même titre → passage + log doublon ; titre divergent → arbitrage du juge EPG-vs-porteur, rejet par prudence sinon ; conflit d'id déjà porté → rejet), application non destructive + verrous add-only, poster via `SaveImage`. **v2.20.21** : **juge web du bras faible** — année seule corroborée sans titre ni synopsis comparable : une recherche SearXNG partagée entre les étapes (`WebEvidenceContext`, ancrage par clé exacte de titre après retrait des suffixes de site, jamais par contenance) confirme le candidat, l'infirme (S3 reprend sur les mêmes résultats) ou conduit à `llmai-needs-review` (jamais un gel silencieux). **v2.20.22** : **repli d'année chemin** (`ExtractEmbyPathYear` — année `(xxxx)` du chemin selon la convention Emby quand ni la vérité EPG ni `ProductionYear` ne portent d'année, jamais d'écrasement). **v2.21.0** : chemins chat `ResolveForChatAsync` (cascade + trace collectée, sans écriture) / `UndoForChatAsync` (retrait ids/tags/verrous + restauration EPG possible) et `ApplyAsync(replaceIds, forceIdentifiedTag)` paramétrée (chat = remplacement nettoyant ; passe nocturne inchangée bit à bit). |
| `RecordingWatcher.cs` | `RecordingWatcher : IServerEntryPoint` | Validation à la fin de chaque enregistrement DVR (`ILiveTvManager.RecordingEnded` + `ILibraryManager.ItemAdded`, opt-in `OrphanValidateOnRecordingEnd`, toggle sans redémarrage) : fige la **vérité EPG** dans `recording_validate.json` (`RecordingValidateStore`, pattern EpgSnapshotStore) **avant** que l'identification d'Emby n'écrase le synopsis, boucle d'arrière-plan (~3 min après l'import) → `OrphanResolver` avec la vérité ; **garde d'exclusion par titre avant tout audit** (même liste et même contrat que la passe 04 h, v2.20.20 — aucun appel ni étiquette, entrée store gelée avec sa vérité différée) ; adhésion DVR testée contre **toutes** les racines d'enregistrement (films ET séries distinctes, v2.18.0) ; un épisode dont la série n'a jamais été traitée par le plugin **relaye sa vérité gelée à l'audit de sa série** (les ids d'Emby ne valent pas preuve d'audit), l'entrée reste gelée comme vérité différée de la passe 04 h ; dry-run respecté, best-effort. |
| `DefaultImageApplier.cs` | `DefaultImageApplier` (statique) | Pose une image par défaut standardisée (ressource embedded) : `default_poster.jpg` (400×600 portrait) sur la collection `AI Tonight` (BoxSet) et sur les playlists « AI Tonight » (publique + privées par usager), `default_library.jpg` (640×360 16:9) sur la racine de la bibliothèque `.strm` (CollectionFolder). Idempotent (seulement si pas d'image `Primary`). |
| `AiBadgeEnhancer.cs` | `AiBadgeEnhancer : IImageEnhancer` | Badges **au moment du service** sur les images EPG (overlay — l'artwork stocké n'est jamais modifié) : puce **verte + étincelle** pour les suggestions IA du record bucket, puce **jaune sans icône** pour le **déjà possédé** — film par nom, épisode de série **au niveau de l'épisode** (n° saison/épisode, puis titre d'épisode ; posséder la série ne badge pas toutes ses diffusions, repli conservateur au niveau série quand l'EPG n'a pas de numérotation). Matching `Norm` réutilisé, index noms + clés d'épisodes biblio (cache 10 min). Dessin SkiaSharp (livré avec Emby), **clé de cache par état ET par item** (les épisodes partagent la pochette du guide de leur série — le badge d'un épisode ne doit pas fuiter sur les autres), repli copie de l'original, ne lève jamais. Auto-découvert par le scan d'assembly. |
| `AiBadgeRegistry.cs` | `AiBadgeRegistry` (statique) | Registre des programmes suggérés par la tâche nocturne : remplacé à chaque run (`ApplyRecos`, filtres record bucket), persisté `AiBadgeProgramIds`, rechargement paresseux au 1er `Supports` (le constructeur du plugin ne touche jamais `Configuration` — `AssemblyFilePath` n'est posé qu'après construction). |
| `AiIdentifySearchProvider.cs` | `AiIdentifyMovieSearchProvider` / `AiIdentifySeriesSearchProvider` (+ `AiIdentifySearchCore`, `AiIdentifyLibraryArmer : IServerEntryPoint`) | **Recherche « Identifier » assistée** (v2.23.0) : deux fournisseurs branchés sur le dialogue natif **Identifier** d'Emby (film + série, `POST /Items/RemoteSearch/Movie|Series`) — phase A0 ids saisis résolus par TMDB en tête, phase A recherche-liste TMDB **sans filtre d'année** (doctrine v2.4.4 ; arrêt au titre exact) avec pont MCC via `LookupMetaMultiLangAsync`, phase B renfort `LlmRunner.ResolveIdsAsync` miroir S2 corrélé (budget 25 s, ≤ 2 relectures — titre exact du guide OU année saisie corroborée, l'année du LLM seule ne vaut rien), phase C renfort web miroir S3 (SearXNG → ids extraits des résultats → relecture TMDB plafonnée 3, budget 8 s ; **ancrage web = preuve (v2.23.1)** — un résultat portant le titre du guide (clé exacte S3) fait servir sa fiche même quand le titre de l'œuvre diffère — cas « La dernière séance de Freud » : aucune base interrogeable ne porte le titre québécois ; fiches web non ancrées servies **sans preuve en queue** au lieu d'être jetées ; bras LLM reste strict ; sans `SearXngUrl` : saut silencieux), rangement par preuve (exact > ancrage web > année > ordre TMDB/fiche sans preuve), cache 24 h (ancrage préservé). Fournisseur volontairement **inert** en métadonnées automatiques (`GetMetadata` vide — exigé par l'énumération du serveur, jamais consulté). Armeur `AiIdentifyLibraryArmer` : le dialogue d'un item existant ne consulte que les fournisseurs activés dans sa bibliothèque — « LLM_AI » est armé idempotent dans chaque bibliothèque (TypeOptions Movie/Series, `CollectionFolder.UpdateLibraryOptions` natif) au démarrage (+2 min) et sur `ItemAdded` (borné 10 min), désarmé si toggle/clé disparaissent. Ne pose rien : l'Apply natif d'Emby écrit ids + refresh (lève le verrou du titre — comportement natif, l'usager autoritaire). Voir [Recherche « Identifier » assistée](#recherche--identifier--assistée-dialogue-identifier-demby). |
| `I18n.cs` | `I18n` (statique) | i18n côté serveur (C#) : dictionnaires inline FR/EN + résolution de langue (`ResolveMetaLangKey` métadonnées / `ResolveDisplayLangKey` interface) + `ToTmdbLang`/`ToLangName`. Localise les tâches planifiées et, depuis v1.15.0.2, les chaînes affichées du chat admin et de la page de configuration (cartes, détails, erreurs des endpoints). |
| `I18nOverlay.cs` | `I18nOverlay` / `I18nOverlay.Snapshot` (statique interne) | Chargeur de l'**overlay communautaire** (v1.16.0, fichier `LLM_AI_i18n.json` — relecture throttle mtime, sans restart) : familles `server`/`ext` validées **par clé** (multiset placeholders `{n}` + balises HTML vs natives EN ; `ext` = texte brut, {n} seul) + slice `web` servie brute (validée côté client au merge) ; snapshot immuable échangé par référence, patch fr/en autoritaire, clés inconnues/invalide sautées + log, résumé de chargement. |
| `I18nApiService.cs` | `I18nApiService : BaseApiService` | Endpoints i18n pour traducteurs (v1.16.0) : `GET /Plugins/LLMAI/I18n` (slices de l'overlay, fail-open), `?base=1` (base EN native à chaud — web extraite du i18n.js embarqué sans eval, server + ext direct), `?missing=1&lang=xx` (diff des clés restant à traduire, sortie RAW collable). |
| `I18nDoses.cs` | `I18nDoses` / `I18nDoses.Split` / `Validate` (statique interne) | Découpe des cibles en **doses famille-atomiques** ≤ 50 clés (cohérence > cap — fidèle au kit de doses v1.16) + validation miroir du chargeur **par clé** (placeholders `{n}` multiset, balises HTML, `ext` = texte brut strict, vide, clé inconnue) + garde anti-copie-EN dose-majoritaire (`TriviallyIdenticalEn` : icônes, courts, marques). (v1.17.0) |
| `I18nGenerator.cs` | `I18nGenerator` (+ `I18nSentinel` / `I18nDirective` / `BoundedDump`, statiques internes) | **Moteur de l'atelier de langues** (v1.17.0) : 8 étapes — natives+FR contexte, cibles par mode (full/missing/skipped), glossaire officiel Emby, directive à comptes dynamiques, boucle par dose (complétion 2 messages, sorties LLM sous **tokens sentinelle** `[NL]`/`[QU]` décodés C# *après* le parse, validation par clé, réparation ciblée ≤ 3, **escalade parse-dead** vers les serveurs suivants), fusion non destructive + écriture atomique (n'écrit que si ≥ 1 clé acceptée), rapport persisté + SecurityMonitor. `BoundedDump` = dump RAW borné toute dose morte (␊/␍/␉ visibles). |
| `I18nGenerateApiService.cs` | `I18nGenerateApiService : BaseApiService` + `I18nGenState` | Endpoint admin **`GET /Plugins/LLMAI/I18nGenerate`** (v1.17.0) : `?Lang&Mode` démarre une campagne en **run détaché** (single-flight `I18nGenState`, survit à la fermeture d'onglet, CTS 25 min), serveurs résolus par l'appelant (LlmRunner jetable) ; `?Status=true` = snapshot + dernier rapport (`i18n_gen_report.json` persisté par le moteur) dans la même réponse. v2.0.0 : les doses portent les inventaires préventifs (étiquettes de données, entités HTML littérales) et la batterie de validation complète — réparation ciblée, raison du refus par clé. |
| `I18nChatTools.cs` | `I18nChatTools : ILlmTool` ×3 | Tools du **chat admin** (v1.17.0) : `i18n_search` (recherche PAR TEXTE — sous-chaîne dans les natives EN/FR et les overlays ; natives toujours sondées même avec filtre de langue : le texte vu peut être un repli natif), `i18n_get` (lecture complète d'une clé : natives EN+FR par famille, overlay par langue avec verdict structurel + flag identique-EN, **bloc « contract »** v1.17.1.0 quand la native porte des éléments immuables — inventaire exact des balises HTML / `{n}` / sauts de ligne + directive de recopie pour le dépôt, omis pour une clé nue, inconnue → suggestions) et `i18n_set_key` — **two-phase** depuis v1.17.0.2 (dépôt validé après gates structurelles puis carte Avant/Après « Approuver/Refuser », endpoints `POST /Plugins/LLMAI/I18nKey/Approve&#124;Refuse` en C# déterministe ; dépôt possible SEULEMENT dans le mode déroulant « Éditer — Atelier de langues » — v1.17.0.2, libellé aligné sur le patron des modes « Éditer — … » en v1.17.1.2). Réponses sérialisées en JSON **relaxé** (v1.17.1.1 : balises littérales — l'échappement par défaut faisait partir `<b>` en `\u003C` et le modèle ne voyait jamais une vraie balise). Enregistrés quand le protocole tool-calling est déjà actif (budget d'actions, édition de prompts) ou en mode i18n ; avec budget et prompts désactivés, le mode EST l'initiateur du protocole (quirk des modèles non-thinking). |
| `ExternalChatApiService.cs` | `ExternalChatApiService : BaseApiService` | Chat **externe** (app compagnon, v1.13.21+) : `POST /Plugins/LLMAI/ChatExternal` / `Show`, gates (loopback, secret, listes), erreurs localisées par langue (v1.16.0) et `GET /Plugins/LLMAI/I18nExt` — tranche `ext` de la langue résolue servie à l'app (pas de token Emby côté app) ; famille servie overlay-seul + complément natif EN par clé pour une langue ≠ fr (v1.17.1.4). Voir [Langues d'interface communautaires](#langues-dinterface-communautaires). |
| `TonightLoginService.cs` | `TonightLoginService : IServerEntryPoint` | Déclencheur de login : branche `ISessionManager.SessionStarted`, lance `TonightService` (cache-aware ; **comptes ignorés** filtrés, v2.2.0), auto-programme (si `AutoProgram`), envoie un **toast** (message éphémère à l'écran, `SendMessageCommand`, gated `DisplayMessage`) + **notification persistante** (deep-link). Pattern `Emby.ComSkipper`. Garde-fou in-flight partagé avec la production anticipée (v2.7.0). |
| `TonightPreProduceTask.cs` | `TonightPreProduceTask : IScheduledTask` | **Production anticipée** « À regarder ce soir » (v2.7.0) : quotidien défaut 17:00 (réglable au planificateur Emby), produit pour chaque usager non ignoré → cache du jour ; au login le toast devient immédiat. Auto-programmation (lead-time : les diffusions 17h45+ deviennent enregistrables) + cloche à l'heure du pré-run — symétrie stricte avec le login (le chemin « cache frais au login » saute les deux par conception) ; no-op si `TonightEnabled` décoché ; un cache du jour n'est jamais re-produit ; hint TTL si `TonightCacheHours` ne couvre pas la fenêtre de grande écoute. |
| `AuditApiService.cs` | `AuditApiService : BaseApiService` | Endpoint HTTP **à la demande admin** `GET /Plugins/LLMAI/Audit` : résout l'admin appelant, construit le prompt d'audit (template `AuditPrompt` + `Focus` optionnel) puis délègue le run agent à `LlmRunner.RunAuditAsync`. Retourne le rapport Markdown brut ; persiste chaque rapport réussi (`AuditReportStore`) et sert `?Last=true` (lecture seule du dernier rapport, zéro LLM). |
| `SecurityMonitor.cs` | `SecurityMonitor` (statique interne) | **Moniteur de sécurité** (détection, v1.14.0.6) : compteurs in-process (appels web_fetch/web_search, SSRF bloqués, appels d'outils malformés/inconnus, échecs serveur LLM, tours de chat refusés, actions déposées/approuvées/refusées) + journal borné (200 événements) de sécurité. Sans configuration, en mémoire (reset au restart) ; chaque événement est tracé durablement `LLM_AI[SEC]` dans le journal Emby. Ne lève jamais. |
| `SecurityMetricsApiService.cs` | `SecurityMetricsApiService : BaseApiService` | Endpoint HTTP **admin** `GET /Plugins/LLMAI/SecurityMetrics` : relevé des compteurs + fenêtre des derniers événements de sécurité du plugin (`SecurityMonitor`). Lecture seule, zéro LLM. |
| `AuditReportStore.cs` | `AuditReportStore` / `LastAuditReport` (statique interne) | Persistance du **dernier rapport d'audit** (`audit_report.json`, dossier de configuration du plugin, convention `ChatMemoryStore`) : date, mode, focus, rapport Markdown. Best-effort fail-open ; un seul enregistrement écrasé à chaque run réussi. |
| `ChatApiService.cs` | `ChatApiService : BaseApiService` | Endpoint HTTP **chat interactif admin** `POST /Plugins/LLMAI/Chat` : corps `{Message, History:[{role,content}], Session}` (la page garde l'historique ; `Session` = identifiant de mémoire de conversation), filtre les rôles user/assistant, délègue le tour à `LlmRunner.RunChatAsync` (tous les outils existants, priorités LLM usager, bloc mémoire accolé). Le system prompt (doc outils + directives) est construit serveur-side, une fois par conversation. Porte aussi la **mémoire de conversation** : résolution de session, journalisation des tours (`ChatMemoryStore`), condensation paresseuse des sessions passées (un appel LLM en tâche de fond, note de continuité + ligne `SIGNALS:` → décisions `kind="chat"`), et les endpoints `GET /Plugins/LLMAI/ChatMemory` / `POST /Plugins/LLMAI/ChatMemory/Forget`. **v2.21.0** : les pendings d'identification portent une **diff visuelle** (`ChatActionDiffInfo` servie aux cartes d'approbation, endpoints `ChatAction/Approve`/`Refuse`) et les outils read-only d'identification sont injectables même à budget `0` ; **v2.21.1** : endpoint admin `POST /Plugins/LLMAI/ChatAction/RefreshMetadata` (mise en file d'une actualisation « métadonnées manquantes, sans images » (`FullRefresh` + `ReplaceAllMetadata=false`, `ImageRefreshMode=ValidationOnly`, `ReplaceAllImages`/`ReplaceThumbnailImages=false`, récursif) du bouton post-approbation de la carte d'identification — refusé sur fiche croisée, zéro LLM, hors budget). |
| `CrossKindApiService.cs` | `CrossKindApiService : BaseApiService` | Endpoints **admin** de la file de régularisation cross-kind (v1.13.31, étendue v1.14.0) : `GET /Plugins/LLMAI/CrossKindQueue` (items taggés `llmai-cross-kind` « confirmés » + items `llmai-not-found` sous une racine DVR « suspects » — sonde du type opposé à égalité exacte de titre ; fiche TMDB relue en lecture seule via la cascade tmdb→imdb, kind item/fiche, fichiers source vidéo — cartes `.strm` exclues —, cible suggérée « Titre (Année) », statuts copie faite/ignoré ; `IncludeIgnored=true` réaffiche les taggés `llmai-cross-kind-ignored`), `GET /Plugins/LLMAI/CrossKindLibraries` (bibliothèques cibles : films/séries/contenu mixte — la bibliothèque `.strm` du plugin jamais suggérée ; celle contenant une racine DVR proposée si elle supporte le type visé, flag `IsDvr`), `POST /Plugins/LLMAI/CrossKindRegularize` (copie **vérifiée par taille**, idempotente, suffixe « (2)… », tag `llmai-regularized` add-only posé sur succès complet, avertissements destination DVR/hors-bibliothèque, message dédié en cas d'accès refusé, **jamais de suppression** — l'original reste en place), `POST /Plugins/LLMAI/CrossKindConvert` (conversion sur place d'un enregistrement DVR mal typé : renommage dossier/vidéo/.nfo/poster « Titre (Année) », réécriture des .nfo en racine `<movie>`, suppression opt-in de tvshow.nfo, garde « enregistrement en cours », **journal de rollback** — le .ts n'est jamais supprimé) et `POST /Plugins/LLMAI/CrossKindIgnore` (pose/retire le tag d'oubli). Voir [Régularisation cross-kind](#régularisation-cross-kind-file-dattente-admin). |
| `ConfigApiService.cs` | `ConfigApiService : BaseApiService` | Endpoints utilitaires **admin** de la page de config : `POST /Plugins/LLMAI/TestLlm` (test d'un serveur **tel qu'édité** — provider/url/modèle postés, clés API relues côté serveur depuis la config, réponse OK/échec + latence + extrait, timeout 30 s), `GET /Plugins/LLMAI/DefaultPrompts` (les cinq prompts par défaut dans la langue résolue : `?Lang=` → `ResponseLanguage` → langue d'affichage Emby — volontairement PAS la cascade métadonnées/TmdbLanguage) et `GET`/`POST /Plugins/LLMAI/MemoryCard` (consultation / édition admin de la fiche mémoire — version et historique inchangés). Voir [Aides de la page de configuration](#aides-de-la-page-de-configuration). |
| `DefaultPrompts.cs` | `DefaultPrompts` (statique interne) | **Source unique** des cinq prompts/directives par défaut (FR + EN) : baseline `RagDirectives` (outils avant d'affirmer, jamais un titre possédé/programmé, préférence légère productions récentes sans pénaliser l'année absente), `ScheduleTask`, `ScheduleTaskMovies`, `TonightPrompt`, `AuditPrompt`. Sert à la fois d'initialiseurs de `PluginConfiguration` (nouvelles installations) et de contenu du bouton « Réinitialiser ». |
| `GenreApiService.cs` | `GenreApiService : BaseApiService` | Endpoints **traduction IA des genres** (admin) : `GET /Plugins/LLMAI/GenreProposals` (collecte les genres EPG des programmes **à venir** non couverts par GenreCleaner, par section films/séries, plafonnés à 60/section, puis un appel LLM one-shot via `ChatWithFallbackAsync` propose pour chacun une cible du vocabulaire curaté, un nouveau genre, ou rien) et `POST /Plugins/LLMAI/GenreApply` (re-valide puis écrit dans `GenreCleaner.xml` via `GenreCleanerMap`, enregistre dans `GenreAliasApplied`, déclenche `NotifyPendingRestart`). Langue des suggestions = cascade `ResolveMetaLangKey` (`ResponseLanguage`). Voir [Traduction IA des genres](#traduction-ia-des-genres-epg-genrecleaner). |
| `GenreCleanerMap.cs` | `GenreCleanerMap` (statique interne) | **Pont GenreCleaner.xml** : lecture (`Allowed`/`IsMapped`/`IsCovered` — un genre est couvert s'il est mappé OU présent tel quel dans AllowedGenres), écriture idempotente (`AddMappings` — dedup par clé normalisée, ajout AllowedGenres pour les entrées `new`, rejet des mappages identité `Action→Action` sauf nouveaux genres) et **auto-guérison** (`HealApplied` : ré-écrit dans le XML les mappages enregistrés dans `GenreAliasApplied` qui manqueraient — `new:true` restaure aussi l'entrée AllowedGenres). |
| `ClassificationMap.cs` | `ClassificationMap` (statique interne) | **Pont Classification Mapper** (lecture seule) : lecteur paresseux de `classification_mapper_config.json` (dossier de configuration du **serveur**, pas des plugins ; re-stat mtime throttlé 30 s — les mappings édités dans l'UI de Classification Mapper sont suivis sans redémarrage) ; normalise les classifications officielles hétérogènes (« PG-13 », « TV-14 », « 13+ »…) vers les valeurs canoniques de l'UI (« CA-G », « CA-14A »…). Neutre si le plugin est absent (passthrough en casse). Utilisé par l'action `find` de `get_emby_info`. Voir [Classifications officielles](#classifications-officielles-classification-mapper). |
| `RecosApiService.cs` | `RecosApiService : BaseApiService` | Endpoints **usager** de la page Recommandations : `GET /Plugins/LLMAI/Recos` (dernières recommandations de la tâche planifiée + date, tout usager authentifié — la page ne lit plus la config plugin via l'endpoint hôte admin `/Configuration`, qui renvoyait 403 aux non-admin) et `POST /Plugins/LLMAI/Forget {Title}` (bouton **Oublier** : ajoute à `DroppedTitles` serveur-side via `SaveConfiguration`). Répond en plus `CanRecord`/`CanLiveTv` (v1.13.12.0 : droits de l'appelant, policy lue à chaud). Ne sert **que** ces champs — jamais la config complète (clés API, prompts). |
| `UpdateApiService.cs` | `UpdateApiService : BaseApiService` | Endpoint `GET /Plugins/LLMAI/Update` : compare le tag de la dernière release GitHub (`releases/latest`, workflow `release.yml`) à la version d'assembly installée → bannière de mise à jour sur la page de config. Lecture seule (aucun téléchargement), cache 1 h sous verrou (limite API GitHub), `Force=1` pour bypasser, ne lève jamais (`Error` → pas de bannière). |
| `SystemAuditTool.cs` | `SystemAuditTool : ILlmTool` | Outil `system_audit` (voir [Outils](#outils-llm)) — 20 actions d'inspection (télémétrie, config, sessions, tâches, journaux, transcodage, matériel/OS, disques, bibliothèque, sécurité, hygiène des cotes et des marquages, doublons natifs Emby, monitoring de sécurité du plugin) + 3 actions de remédiation gated par `AuditRemediationEnabled` — primitives partagées avec les tools d'action chat via `ServerRemediation` (v1.13.30). Confinement FS des journaux (nom seul + whitelist extension + containment canonique). |
| `LlmRunner.cs` | `LlmRunner` (classe interne) | **Orchestration partagée** : `ResolveBackends`, `RunAsync` (boucle d'agent + tool-calling), `EnrichRecommendations` (match titre → id/chaîne/poster/note), `EnrichWithLibrary` (rapprochement bibliothèque : titre exact/flou, **repli par id IMDb** via `AnyProviderIdEquals` — reco possédée → `library_id`, exclue du record bucket), `FindLibraryItem`, `MergeJsonArrays`, `ExtractJsonPayload`, `NormTitle` (pliage d'accents partagé `FoldAscii` : « leçons » ≡ « lecons »), résolution des clés via env. Path d'audit dédié : `BuildAuditTools`, `RunAuditAsync` (boucle agent ou mode déterministe), `ChatWithFallbackAsync` (synthèse sans outils). Filet de formatage `SanitizeReport` (flèches LaTeX → « → », balises HTML dénudées) appliqué aux sorties audit et chat. Path chat : `RunChatAsync` (multi-tours, tous les outils existants, priorités LLM usager). Appels one-shot : `TranslateTextAsync` (tier-3 cascade TMDB), `ResolveIdsAsync` (proposition d'ids pour la tâche orphelins — toujours validée par TMDB). Utilisé par `LlmScheduledTask`, `TonightApiService`, `AuditApiService`, `ChatApiService` **et** `OrphanIdentifyTask`. |
| `ItemIdResolver.cs` | `ItemIdResolver` (statique interne) | Résolution bilingue des ids Emby : longs (InternalId — forme canonique du plugin, la seule que la couche REST/UI accepte) **et** Guids historiques (input legacy seulement, jamais émis). Corriger la devise d'ids qui faisait échouer toutes les validations Tonight. |
| `LlmAgentService.cs` | `LlmAgentService` | Boucle d'agent : envoie le prompt au LLM, exécute les tool-calls, reboucle jusqu'à la réponse finale. Deux paramètres optionnels (`roleIntro`, `formatSection`) permettent de surcharger l'intro du rôle et le bloc de format de sortie pour les paths audit et chat (sans toucher aux appelants recommandation). `RunChatAsync` : entrée multi-tours qui rejoue l'historique (user/assistant, borné) entre le system prompt et le nouveau message — même boucle partagée (`RunLoopAsync`). Béquilles de fiabilité pour petits modèles : réparation des appels malformés, garde anti-narration (une réponse qui mentionne un outil sans émettre l'appel est réinjectée avec demande d'émission, v2.6.5) et, en chat, rappel de protocole compact dans le slot du tour usager courant (toute action = appel d'outil, jamais une annonce narrative). **v2.26.1** : les résultats d'outils non web sont réémis avec les caractères non-ASCII en clair (`UnescapeNonAsciiJson` — l'encodeur par défaut écrit « é » en `\u00E9`, qu'un petit modèle recopiait tel quel dans ses réponses) ; la copie brute reste dans `toolResults` pour l'enrichissement. En sortie, `SanitizeReport` (chat et audit) décode les `\uXXXX` restants (contrôles exclus). |
| `LlmClient.cs` | `LlmClient` (statique) | Appels HTTP bruts vers Ollama / Gemini / serveurs OpenAI-compatibles (`POST {url}/v1/chat/completions`, sans gate 429) (sans clé en clair dans les journaux). **num_ctx « instance chargée d'abord »** (v1.14.0.9) : avant chaque appel Ollama local, `GET /api/ps` vérifie le modèle chargé — ctx chargé ≥ seuil 32768 → réutilisé tel quel (zéro rechargement de l'instance) ; insuffisant ou absent → appel au seuil requis ; `/api/ps` indisponible → repli dict/défaut historique. Le seuil vient de mesures réelles (replay `/api/chat`, gemma4:latest 2026-09-30 : Tonight 3,2k tok, boucle lourde 13,9k, pic 18 msgs ≈ 25k, pente KV 9 216 o/token) ; chaque appel logge l'usage réel (`[LLM_AI] Ollama usage : prompt=N tok…`). **Budget par appel adaptatif local** (v2.7.0) : délai plat 2 min pour le cloud (ollama_cloud, Gemini) et les appels légers ; un backend Ollama **local** reçoit 3 min + 1 s par 100 caractères de charge utile, plafonné à 9 min — le mur d'un backend local est le pré-remplissage, proportionnel à la taille du prompt, le budget suit donc la charge **sans nouvelle option de configuration**, et le budget appliqué est loggué sur la ligne d'appel (`budget=N s`). **Gate 429 free tier** (v2.19.0, via `LlmRateLimitGate`) : motif TPM/RPM/RPD classifié depuis le corps HTTP, pré-contrôle avant chaque appel, attente plafonnée (90 s tâches / 20 s interactif) puis reprise même-backend — un appel individuel au-delà de la fenêtre, non remédiable, bascule vers le backend suivant ; état in-memory, fail-open. Voir la note « Free tier Gemini » dans la configuration. |
| `GetEmbyInfoTool.cs` | `GetEmbyInfoTool` | Outil `get_emby_info` (voir [Outils](#outils-llm)). Expose en outre le pliage d'accents partagé `FoldAscii` (FormD + marques combinantes + map manuel œ/æ/ø/đ/ł/ß/ð/þ → « leçons » ≡ « lecons »), utilisé par `Norm` (exclusion biblio `epg_series`/`epg_movies`, drop list) et `LlmRunner.NormTitle`. |
| `TmdbLookupTool.cs` / `TvdbSearchTool.cs` / `WebSearchTool.cs` / `WebFetchTool.cs` / `NewReleasesTool.cs` | … | Outils LLM spécialisés (voir [Outils](#outils-llm)). `TmdbLookupTool` expose en outre `LookupMetaAsync`/`LookupMetaMultiLangAsync` (recherche, S1), `FindByExternalIdAsync` (`/find`, valide un id proposé), `LookupMetaByIdAsync` (détail par id), `CleanEpgTitle` — réutilisés par `StrmLibraryGenerator` et `OrphanIdentifyTask`. |
| `config.html` / `config.js` | — | Page de configuration (saisie des champs ci-dessus). |
| `recommendations.html` / `recommendations.js` | — | Page Recommandations (rendu des 3 sections, cartes, boutons). |
| `chat.js` | — | Module du chat interactif (v2.9.0 : plus de page autonome `chat.html` — l'onglet **💬 Chat en direct** de la page de config embarque la conversation, chargée en lazy par `config.js`) : logique multi-tours, historique par visite, rendu Markdown partagé, bannière « Reprendre » (mémoire de conversation, opt-in `ChatMemoryEnabled`). Contextes d'édition (v1.13.8) : liste déroulante des modes, annonce `[Admin]` automatique au changement, rendu des blocs clôturés en conteneur avec boutons Copier / Sauvegarder (message autoporteur), bouton de secours au niveau du tour si la réponse arrive en prose. Liens profonds (v1.13.9.12) : rendu des liens Markdown `[texte](url)` vers les fiches Emby, même origine uniquement, nouvel onglet — voir [Liens profonds vers les fiches Emby](#liens-profonds-vers-les-fiches-emby-v113912). |
| `i18n.js` | — | Chaînes localisées FR/EN + endpoint `web/ConfigurationPage?name=LLMAII18n`. |
| `deploy.sh` | — | Build + déploiement + redémarrage (voir [Installation](#installation)). |

### Flux de données

**Tâche planifiée (Séries/Films) :**
1. Cron `ScheduleTask`/`ScheduleTaskMovies` → `LlmScheduledTask.Execute`.
2. `LlmRunner.ResolveBackends` choisit le serveur primaire.
3. Prompt + outils → `LlmAgentService` boucle d'agent (le LLM appelle `get_emby_info`
   `epg_series`/`epg_movies`, `tmdb_lookup`, `web_search`/`web_fetch`, `new_releases…`).
4. `EnrichRecommendations` → posters/notes/id/chaîne. **Pool EPG strict (v2.6.10)** :
   seules les entrées portant `channel_id` (programmes réels du guide, issus des actions
   `epg_*`) alimentent le rapprochement — les résultats titrés des autres outils
   (`new_releases`/Showbizz, `web_search`, `tmdb_lookup`) sont ignorés. Une reco
   intracable au guide (vécu en production : 3 « séries » hors-guide dont les chaînes
   avaient été inventées par le modèle) est écartée avec un Warn greppable — on ne
   publie jamais une reco non enregistrable.
5. `EnrichWithLibrary` → garde-fou « déjà possédé » déterministe (titre, puis
   id IMDb si le LLM l'a établi) : reco possédée → `library_id` (exclue du
   record bucket, bouton « Regarder (bibli.) »). Stockage dans `Recommendations`.
5. Notifications Emby (si activées). La page lit `Recommendations` au `viewshow`.

**À regarder ce soir :** voir section dédiée ci-dessous.

---

## Outils LLM

Le LLM choisit lui-même les outils à appeler. Chaque outil implémente `ILlmTool`
(`Name`, `RunAsync(args)`).

| `Name` | Action(s) / Description |
|---|---|
| `get_emby_info` | **Interrogation Emby** — actions : `summary` (résumé bibliothèque), `library` (items), `global_search`, `item_details`, `item_persons`, `person`, `epg_series` (EPG séries à venir), `epg_movies` (EPG films à venir), `epg_tonight` (EPG dans la fenêtre « ce soir », `HasAired=false`, marque `is_scheduled`, déduplication par titre « meilleure diffusion » — l'inédit l'emporte sur la rediffusion), `scheduled` / `planning` (timers programmés), `recordings` (enregistrements DVR **complétés** visibles à l'usager demandeur — droit natif requis, plus la liste dédiée du chat externe si l'appel vient de là ; v1.13.23), `find` (recherche unifiée bibliothèque + EPG — terme libre, types, personne, genres, **classification** normalisée, vus/favoris par usager, `source` `library|epg|both` avec dédup titre — la bibliothèque gagne). Applique whitelists, flags, drop list. **v2.21.0** : `item_details` (réservé admin) expose aussi `provider_ids` (tmdb/imdb/tvdb), `tags` (`llmai-*`) et `locked_fields`. **v2.26.1** : `find` sans `source` interroge `both` (seul un `sort_by` explicite `recent`/`date_played` force `library`) et renvoie `searched` (jambes interrogées) ; `type`/`query` sont acceptés comme alias de `types`/`search` (`library`) et une note liste les arguments ignorés (`find`/`library` seulement). `sort_by=date_played` : pool complet trié en C# sur `last_played` (série : son dernier épisode vu, plafond de 2000 séries) et seuls les éléments vus sont gardés — le tri SQL `DatePlayed` ressortait croissant avec un terme de recherche. Chat externe : vus, favoris et dates sont ceux de l'usager connecté, un autre `user` est refusé (comme `genre_stats`). |
| `tmdb_lookup` | Recherche / détails TMDB (note, poster, résumé, casting) via `TmdbApiKey`. |
| `tvdb_search` | Recherche TVDB (séries) via `TvdbApiKey`. |
| `web_search` | Recherche web ([SearXNG](https://docs.searxng.org/) `SearXngUrl` ou fournisseur intégré). |
| `web_fetch` | Récupération/lecture d'une page web (URL publique http(s) ≤ 2048 caractères) : extraction structurée **locale auto-hébergée** (`WebFetchDirect`, aucune clé — titre, métadonnées og:/twitter + canonical, JSON-LD schema.org, contenu principal Readability-lite nettoyé du boilerplate, titres h1–h6 et tableaux en markdown, URL finale après redirections) avec repli Ollama Cloud sur les pages anti-bot. |
| `new_releases` | Nouveautés TV depuis les sources web de `NewReleaseSources` (une par ligne) : URL seule = flux RSS/Atom auto-détecté ; `URL :: @showbizz` = extracteur Showbizz.net intégré (blocs « Saison 1 ») ; `URL :: regex .NET` = extraction personnalisée (groupe `title` requis, `url`/`date` optionnels). Cache 24h invalidé par tout changement de sources (sans redémarrage). La page de configuration fournit un bouton **« Tester les sources »** (scrappe les lignes éditées sans enregistrement : mode détecté, décompte et aperçu par source, erreurs HTTP/timeout/regex) ; chaque run loggue le décompte par source (`[LLM_AI] new_releases source … -> N item(s)`) et un Warn explicite sur une ligne qui extrait 0 item. |
| `system_audit` | **Audit santé** (voir [Audit santé](#audit-santé)) — 23 actions sur `action` : **inspection** `server_info`, `system_config` (configuration serveur via `IServerConfigurationManager`), `active_sessions`, `scheduled_tasks`, `list_logs`, `inspect_log` (grep + contexte, confiné au dossier des journaux), `transcode`, `gpu_transcode`, `host_metrics`, `disk_storage`, `processes` (orphelins ffmpeg + top RAM/CPU), `library_stats`, `missing_metadata`, `security_check` (mots de passe, HTTPS, accès externe, IP publiques), `upnp_check` (mapping UPnP/NAT), `metadata_health` (état des marquages `llmai-*` du plugin), `duplicates_check` (constat « Doublons » natif d'Emby — groupes à même `PresentationUniqueKey`, gestion manuelle), `ratings_check` (hygiène des cotes), `links_check` (validation des liens de fiches — incrémental à curseur, lecture seule ; voir [Validation des liens de fiches](#validation-des-liens-de-fiches-validate_links)), `security_metrics` (compteurs + événements de sécurité du plugin — détection) ; **remédiation** (gate `AuditRemediationEnabled`) `stop_session`, `trigger_task`, `send_message`. Ne lève jamais (erreur → JSON). |
| `validate_links` | **Validation des liens de fiches (admin, lecture seule)** — relit la fiche TMDB de chaque item sélectionné et rend un verdict **serveur** (corroboré / variante / à réviser / divergent / non vérifiable). Sélection : `items` (ids), `library` (nom/chemin), `since` (date) ou `full` (plafond 1000). Ne modifie jamais les ids, tags ou verrous. Voir [Validation des liens de fiches](#validation-des-liens-de-fiches-validate_links). |

---

## À regarder ce soir

Section **personnalisée par usager**, calculée à l'ouverture de la page (on-demand) par
l'endpoint `TonightApiService`. Le LLM reçoit **trois sources** :

1. **Profil de goût** — `BuildTasteProfile` : items joués récemment par l'usager (tri
   `DatePlayed` desc), titres/séries/genres préférés.
2. **EPG de ce soir** — via le tool-call `get_emby_info action=epg_tonight` (fenêtre
   `TonightWindowStart`→`TonightWindowEnd`, `HasAired=false`).
3. **Enregistrements récents non visionnés** — `BuildUnwatchedRecordings` : items
   enregistrés dans les `TonightRecordingsDays` derniers jours mais non lus
   (`IsPlayed=false`). Permet la règle : *si l'usager regarde la série X et qu'un nouvel
   enregistrement de X est disponible non visionné → le recommander.* Les lignes
   `kind=series` portent la **position réelle de l'usager** (v2.2.2) :
   `start=SxxEyy` (premier épisode non visionné du dossier — l'entrée de lecture
   réelle), `unwatched=N` (stock non visionné disponible) et
   `user_started=no|yes` (série déjà regardée ou non) : une série **jamais
   commencée** dont le stock démarre au milieu (les épisodes précédents n'ont
   jamais été enregistrés — la DVR n'enregistre souvent que les épisodes
   courants) n'est recommandée que si ses épisodes se suffisent à eux-mêmes
   (magazine, documentaire, divertissement). Sans ces faits, le LLM recommandait
   « le dernier épisode » d'une série jamais commencée (vécu 2026-10-08 en prod).
   Depuis la v2.20.1, les lignes peuvent aussi porter (quand la donnée existe) :
   `recent_play=N (dernière : aaaa-mm-jj, complète|partielle)` — le nombre de
   lectures récentes du titre **par l'usager du run**, lues à la volée dans le journal
   de télémétrie du plugin (`playback.json`, 30 jours, champs figés à l'écriture —
   pas de nouveau store). La donnée couvre ce que l'état « vu » d'Emby ignore :
   lectures partielles, extraits, « regardé puis effacé/transféré » — `user_started=no`
   + `recent_play=2` devient pour le modèle « une émission suivie chaque semaine sans
   être commencée ». Et `genres=[…]` : les genres de l'œuvre en bibliothèque, complétés
   quand la ligne d'enregistrement n'en porte pas en propre (vécu : « L'épicerie »,
   où le modèle transplantait « comédie dramatique » du profil de goût faute d'ancre —
   incident 2026-11-12 ; désormais le justificatif s'ancre sur les vrais genres et le
   journal : « magazine documentaire, fait partie de vos habitudes »).

**Réserve bibliothèque (fallback)** — `BuildLibraryFallbackPool` : items non visionnés
pré-fetchés, injectés comme **réserve**, à utiliser **seulement si** le LLM produit
**moins de `TonightMinRecommendations`** recommandations. Garantit au moins N recos même
si l'EPG est vide. Depuis la v2.2.2, une série y est représentée par son épisode non
visionné le **plus ancien** du pool (ordre saison/épisode), pas par le plus récemment
ajouté — même classe de défaut que le menu des enregistrements.

**Séries « prêtes à dévorer » (opt-in)** — `TonightBingeEnabled` : l'usager qui enregistre
une série et attend d'avoir plusieurs épisodes avant de commencer reçoit un signal
opportuniste quand le stock est suffisant. Détection **déterministe C#** (`BuildBingeReadySeries`,
pas de tool LLM) : épisodes non visionnés agrégés par série ; une série qualifie quand
(1) son stock atteint `TonightBingeThreshold` (défaut 4) **et** (2) au moins un épisode est
arrivé récemment (`TonightBingeActiveDays`, défaut 14) — le signal « enregistrement actif »
qui distingue une accumulation en cours d'une série **dormante** jamais commencée (une
série conservée « pour un jour de pluie » n'est **jamais** signalée). La série franchissant
le seuil est injectée dans le prompt (AU PLUS UNE recommandation par run,
`source="recording"` si elle figure aussi dans les enregistrements non visionnés, sinon
`source="library"` ; id du **premier épisode à regarder**, ordre saison/épisode) avec
mention du nombre d'épisodes en attente dans la raison. Chaque ligne porte aussi
`user_started=no|yes` (v2.2.2, même vocabulaire que le menu des enregistrements) :
un stock qui démarre au milieu de la série (`start=` ≠ début — les premiers
épisodes n'ont jamais été enregistrés) est signalé comme tel dans la raison.

> 📌 **Anti-spam** : le gate persistant `BingeNotified` (par usager et par série) ne
> signale chaque série qu'**une seule fois par cycle d'accumulation**. La suggestion se
> ré-arme quand le compte non visionné repasse sous le seuil — c'est-à-dire quand
> l'usager commence à regarder ; le cycle suivant d'accumulation re-déclenchera la
> suggestion. La bibliothèque `.strm` est exclue (garde anti-circulaire) et la détection
> est fail-open (une erreur ne casse jamais le run).

**Watched-guard (rediffusions)** — Une rediffusion EPG d'un épisode/ film que l'usager a
**déjà visionné** n'est plus recommandée comme du contenu neuf. Deux garde-fous
déterministes C# :

- **Déduplication « meilleure diffusion »** dans `epg_tonight` : pour chaque titre, la
  diffusion au contenu le plus récent gagne (n° saison/épisode le plus haut, repli sur
  l'heure la plus tardive) — la rediffusion de 19 h ne masque plus l'épisode inédit de
  21 h, seul visible du LLM.
- **Marquage `watched=true`** (`BuildWatchedIndex` + `ValidateAndFilter`) : index
  per-usager des épisodes joués (clés « s{S}e{E} », repli nom d'épisode) et des films
  joués ; toute reco live correspondante est **marquée, pas droppée** (le minimum de
  recos reste garanti) : badge « Déjà visionné », actions Programmer / Regarder en
  direct masquées, **aucun timer créé**, exclusion des popups et de la notification persistante.
  Fail-open (index indisponible → recos non marquées, jamais vidées) ; bibliothèque
  `.strm` exclue de l'index (anti-circulaire).

**Champ `source`** de chaque recommandation (drive les boutons de la carte) :

| `source` | Sens | Boutons |
|---|---|---|
| `live` | Programme EPG de ce soir | Programmer · Regarder en direct (si déjà commencé) · Regarder (bibli.) si possédé · Oublier — actions masquées si déjà diffusé (`aired`) ou déjà visionné (`watched`) |
| `recording` | Enregistrement récent non visionné | Regarder · Oublier |
| `library` | Réserve bibliothèque (fallback) | Regarder · Oublier |

**Mode compact (local)** — Si le serveur primaire est `OllamaLocal`, `TonightApiService`
passe en **mode compact** : les plafonds d'items injectés (profil, enregistrements,
réserve) et la troncature des résumés EPG sont réduits, pour éviter de surcharger un
modèle local (souvent plus lent / contexte limité). Les serveurs cloud reçoivent le
contexte complet.

**Cache par usager** — `Dictionary<userId, CacheEntry>` + verrou, TTL
`TonightCacheHours`. `Refresh=1` force un nouveau run (bouton **Rafraîchir**).

**Single-flight (v2.19.0)** — au plus **un run de production par usager** : le
registre en mémoire conserve le run en cours (source logguée) et tout
déclencheur simultané **joint son résultat** au lieu de doubler l'appel LLM
(deux runs ≈ 31 k tok d'entrée : au-dessus de la fenêtre TPM free tier
16 k/min → 429 mutuels). TTL de sécurité 10 min (run bloqué présumé mort →
un nouveau prend le relais) ; un `refresh=1` explicite joint aussi
(l'intention « donnée fraîche » étant servie par le run démarré une poignée
de secondes plus tôt). Le run survit à la déconnexion de la requête
déclencheuse.

**Comptes ignorés (v2.2.0)** — `TonightIgnoredUsers` (config, un nom d'usager
Emby par ligne, casse et accents tolérés — « elodie » = « Élodie ») exclut des
comptes des mécanismes **foyer**, à **trois endroits uniquement** :

1. **Résolution foyer** de la playlist publique « AI Tonight » : la position
   de visionnage d'un compte ignoré ne compte pas dans le « next-up le plus
   avancé » (le porteur lui-même peut y figurer) ;
2. **Repli du porteur** (champ usager vide) : le « premier admin » saute les
   comptes ignorés — il ne peut plus retomber sur un compte technique sans
   historique ;
3. **Déclencheur login** : le login d'un compte ignoré ne lance plus de run
   « À regarder ce soir » (fin des runs au profil vide et des favoris
   parasites).

**Jamais appliquée** à l'intersection parentale de la playlist publique
(tous les comptes restreints actifs comptent toujours) ni aux surfaces **par
usager** — un compte ignoré garde ses recos et SA playlist privée en
rafraîchissement manuel. Noms ne correspondant à aucun compte : journalisés
(warn) sans bloquer la sauvegarde. Liste vide = aucun changement.

## Boucle de rétroaction des recommandations

**Opt-in** (`RecoFeedbackEnabled`, défaut off) — le plugin apprend de ses
recommandations passées : une fois par semaine, il analyse l'écart entre *ce
qu'il a recommandé* et *ce que l'usager a réellement regardé*, en tire une
directive, et l'injecte dans les prompts des runs suivants.

**1. Journalisation** — chaque reco (« À regarder ce soir » : par usager ;
tâche planifiée d'enregistrement : globale au foyer) et chaque rejet explicite
(bouton **Oublier**, le signal négatif le plus fort) est ajouté au journal
`RecoLog` (fenêtre roulante 30 jours, plafond 500 entrées).

**2. Analyse hebdo** (`RecoAnalysisTask`, dimanche 4 h 10) — pour chaque usager
ayant du signal, un tableau de corrélation est construit **en C# déterministe**
(zéro LLM pour le rassemblement) : recos **REGARDÉES** (l'item/la série a été
joué après la reco — date exacte via `IUserDataManager`) vs **IGNORÉES**,
rejets explicites, et **visionnages SANS recommandation** (opportunités
manquées, avec genres). Puis un **seul appel LLM sans outils**
(`LlmRunner.RunSynthesisAsync`, repli multi-serveur) produit une **directive
concise** (≤ 1200 caractères, puces actionnables, repart de la directive
précédente, contrainte explicite de **préserver la diversité**).

**3. Réinjection** — la directive persistée (`PromptDirectives`) est injectée
dans le prompt : **par usager** pour « À regarder ce soir », **fusionnée
(étiquetée par usager)** pour la tâche planifiée d'enregistrement.

**Garde-fous** : directives **visibles et éditables** (JSON) dans la page de
config — les vider les retire des prompts ; fail-open total (sans directive,
prompts inchangés ; échec d'analyse → directive précédente conservée ; usager
sans signal sauté) ; bibliothèque `.strm` exclue de l'historique analysé.

## Auto-programmation & popup au login

Les recommandations LLM_AI ne s’affichent par défaut que sur la **page web**
`recommendations.html`. Les clients natifs (Android / Android TV) ne rendent
pas les pages plugin HTML — la reco n’y est pas « discoverable ». Deux leviers,
tous deux **configurables** (voir [Configuration](#auto-programmation--popup-au-login)) :

### Record bucket → badge EPG natif (auto-programmation)

Si `AutoProgram` est coché, après chaque run les recommandations **à enregistrer**
(programmes EPG à venir, non déjà possédées, non déjà programmées, hors drop
list) sont programmées en enregistrement :

- **Série** → `SeriesTimerInfo` (`RecordNewOnly=false` — tous les épisodes, le
  flag « nouveaux » de la grille n'étant pas fiable, v2.6.6 ;
  `SkipEpisodesInLibrary=true` — sauf ceux déjà en bibliothèque) via
  `ILiveTvManager.CreateSeriesTimer`.
- **Film / one-off** → `TimerInfoDto` via `ILiveTvManager.CreateTimer`.

Les valeurs par défaut (Start/End/Channel/paddings) sont dérivées du programme
via `GetNewTimerDefaults(programId)` — on ne poste jamais un timer minimal
(champs requis manquants : le serveur ne crée alors rien). Déduplication par
`GetTimers`/`GetSeriesTimers` (ProgramId + nom normalisé, avec retrait
d’article — cohérent avec l’exclusion EPG de `get_emby_info`).

Résultat : les recos portent le **badge d’enregistrement** dans le guide EPG
**natif** — le seul highlight fiable sur tous les clients TV. L’utilisateur
regarre rarement en direct (il enregistre + zappe les pubs) : programmer est
l’action juste ; il peut annuler un timer au besoin.

### Watch bucket → popup au login

À la connexion d’un usager, `TonightLoginService` (`IServerEntryPoint`,
pattern `Emby.ComSkipper`) branche `SessionManager.SessionStarted` :

1. **Cache frais** → toast immédiat (pas de run LLM).
2. **Cache froid** → run `TonightService` (~30–60 s), puis toast + notification persistante.
3. Garde-fou **in-flight** : un seul run par usager même sur plusieurs appareils
   connectés à la fois (cache partagé endpoint + login).
4. **Comptes ignorés** (v2.2.0) : le login d'un compte de la liste
   « comptes ignorés » ne déclenche **rien** (pas de run, pas de toast) —
   un login d'un compte technique ne lance plus un run LLM au profil vide
   avec favoris parasites sur le compte Tonight désigné.

Le **toast** (`SendMessageCommand`, gated `DisplayMessage` dans
`SupportedCommands`) est une **séquence de popups** — une par suggestion « À
regarder ce soir » (enregistrements non visionnés, bibliothèque **et**
programmes EPG live, plafond 5), au format « 🤖 À regarder ce soir (i/n) —
Titre (chaîne · heure · type) ». Comportements constatés (tests 2026-09-02) :

- Le champ `Header` de `MessageCommand` **n’est pas rendu** par les clients
  web / Android — tout (🤖, libellé, compteur) vit donc dans le `Text`.
- Le client **web** ignore `TimeoutMs` : son toast se fond sur une animation
  CSS fixe (~3 s). La séquence envoie donc le popup suivant à **4 s** sur le
  web (pas de temps mort), et à `LoginPopupSeconds` (défaut 8 s) ailleurs.
- L’app **Android TV** honore `TimeoutMs` : chaque popup y vit la durée
  configurée.

Une **notification Emby** (`INotificationManager`) accompagne toujours la
séquence, avec une description **multi-lignes** (une suggestion par ligne +
raison 🤖, retours à la ligne préservés dans le courriel). ⚠️ Les clients
standard Emby n’ont **pas de boîte de réception intégrée** : la notification
n’est visible que si elle est **activée dans le plugin de notifications**.

**Recevoir les notifications (ex. courriel SMTP)** :

1. Installer un notifier (ex. plugin SMTP `MediaBrowser.Plugins.SmtpNotifications`).
2. Dans les paramètres de l’usager → **Notifications**, configurer le service
   (serveur SMTP, destinataire…).
3. **Activer le type « External notification via emby API »** pour cet usager —
   c’est le type sous lequel les notifications envoyées par LLM_AI (popup au
   login, recommandations de la tâche planifiée, échecs de tâche) sont livrées.

`LoginPopup` est **indépendant** de `AutoProgram` : les suggestions à regarder
s’affichent au login même sans auto-programmation.

> **Gating `AutoProgram` (règle absolue)** : aucun timer n’est créé tant que
> `cfg.AutoProgram == false`. Le flag est vérifié dans les deux chemins
> (`LlmScheduledTask`, `TonightLoginService`) avant tout appel à
> `AutoProgrammer.Program`. Le popup (`LoginPopup`) n’est pas gatingé par
> `AutoProgram`.

---

## Surfaces natives des recommandations

Outre la page web `recommendations.html` et l'auto-programmation, trois leviers
**opt-in** exposent les recos directement dans Emby (tous générés par la tâche
planifiée). Voir [Configuration](#surfaces-natives-bibliothèque-strm-genre-collection).

### Bibliothèque `.strm` (record bucket)

`StrmLibraryGenerator` écrit, après chaque run, une carte **`.strm`+`.nfo`+poster**
par recommandation **à enregistrer** (programmes EPG à venir non possédés) dans une
bibliothèque Emby dédiée (option `StrmLibraryEnabled`, nom `StrmLibraryName`). Un
fichier marqueur `.llmai_reco` par dossier pilote le nettoyage des cartes périmées
au run suivant (`CleanPrevious`).

Le `.nfo` de chaque carte contient :

- un `<plot>` qui commence par le **synopsis natif de l'EPG** (langue d'origine du
  programme, lu sur le `BaseItem` EPG sous-jacent), suivi de l'enrichissement
  (synopsis TMDB + raison LLM + méta + diffusion à venir + lien fiche EPG) dans la
  **langue de l'usager** (`ResponseLanguage`). L'usager lit l'enrichissement dans sa
  langue tout en gardant le synopsis EPG d'origine — aucune déduction de la langue du
  programme nécessaire ;
- les **External IDs** `<tmdbid>` / `<imdbid>` / `<tvdbid>` quand ils sont disponibles
  (récupérés via `append_to_response=external_ids` de TMDB) → Emby génère les **liens
  profonds** TMDB / IMDb / TVDB sur la fiche de la carte ;
- la **classification `<mpaa>` (v1.13.18.0)** : la cote du programme EPG source,
  normalisée par le Classification Mapper (« 14+ » → « CA-14A », même pipeline que
  le gate EPG). Sans elle, la carte est « non cotée » et la limite parentale n'a
  aucune prise (cartes visibles des comptes restreints tant que
  `BlockUnratedItems` ne liste pas le type — constaté 2026-09-12) ; avec elle, la
  bibliothèque .strm est **filtrée nativement** dans les listings, comme les
  autres bibliothèques. Best-effort : programme sans cote → pas d'élément (la
  carte reste NR) ; les cartes existantes reçoivent leur cote au prochain run
  qui les réécrit.

Lire une carte déclenche l'endpoint **`GET /Plugins/LLMAI/Activate?programId=&kind=&card=&t=`** :
1. `AutoProgrammer.ProgramOneAsync` crée le timer d'enregistrement (une reco
   unique), avec dedup par ProgramId ;
2. l'endpoint notifie l'usager par **toast Emby** (succès / déjà programmé /
   échec / disque plein) et, en cas de succès, fait supprimer la carte par Emby
   après ~60 s (voir [Retour des cartes .strm (v1.12)](#retour-des-cartes-strm-v112)) ;
3. l'endpoint stream le clip embarqué `recording_activated.mp4` (8 s, 1280×720, sans texte ni audio — universel).

L'endpoint est **`[Unauthenticated]`** (les lecteurs média / `ffprobe` n'ont pas de
token Emby) ; le **jeton `StrmSecret`** (`t=`) est l'unique garde. Emby ne probe le
`.strm` qu'à la **lecture** (pas au scan), donc la programmation se déclenche au
clic de l'usager. Le clip joué marque la carte Emby **comme visionnée** (drapeau
vert) — activer « masquer les éléments visionnés » sur la bibliothèque auto-cache
les cartes activées.

> ⚠️ **Gestes requis côté Emby** : créer d'abord une bibliothèque **Films** (ou
> Contenu mixte) pointant vers un dossier vide, puis renseigner son **nom exact**
> dans `StrmLibraryName`. Un `localhost` comme URL de base fonctionne pour le
> client web (transcodage serveur) ; `EmbyPublicUrl` n'est requis que pour les
> clients en direct-play (TV, téléphones). L'authentification Emby 401 les
> requêtes sans token — d'où le `[Unauthenticated]` + `StrmSecret`.

### Tag `AI Tonight` (watch bucket)

`AiTagger` étiquette, sur les **runs frais** de Tonight (pas le cache), les
items Emby réels du **watch bucket** (enregistrements non visionnés + items
possédés) avec le **tag** `AI Tonight` (option `TonightGenreTagEnabled`).
L'usager retrouve les recos en **filtrant sur ce tag** dans n'importe quel
client Emby. Un tag est préféré au genre (v1.13.3) : « AI Tonight » est un
marqueur d'admin, pas un genre de contenu — il n'encombre ni la navigation par
genres ni le vocabulaire du genre cleaner.

- Mutate : `item.Tags = …; item.UpdateToRepository(ItemUpdateType.MetadataEdit)`.
- **Modifie les métadonnées réelles** (tableau `Tags`) — un refresh peut
  l'effacer, réajouté au prochain run frais.
- **Migration v1.13.3** : le nettoyage de 3 h retire aussi l'ancien *genre* du
  même nom des items qui le portent encore.
- Scope **isolé** du genre `AI Suggestion` utilisé par la bibliothèque `.strm`
  (nettoyage séparé).

### Collection `AI Tonight` (watch bucket)

`AiTonightCollectionManager` maintient une **collection** (BoxSet) **`AI Tonight`**
regroupant les items du watch bucket (option `TonightCollectionEnabled`). L'usager
la parcourt comme n'importe quelle collection dans n'importe quel client.

- **Non destructive** : les items sont **référencés** (regroupés), jamais copiés ni
  déplacés ; lire un membre joue le vrai item.
- **Agrège des items inter-bibliothèques** (enregistrements + films/séries
  possédés), ce qu'un filtre par genre ne permet pas aussi directement.
- **En cumul (v1.13.18.0)** : chaque run **AJOUTE** ses recommandations (dédup) —
  il ne remplace plus le contenu du run précédent (plus de course de remplissage
  entre comptes, symétrique du correctif playlist v1.13.16.0). Le mur du foyer
  s'accumule sur la journée ; le **nettoyage 3 h** le remet à zéro (coquille
  conservée). Sûr : Emby filtre nativement le listing du BoxSet par le contrôle
  parental de chaque compte (validé 2026-09-12). Indépendante du tag (les deux
  peuvent cohabiter). Vérifié : `CreateCollection(ParentId=0)` ressort dans la
  liste des Collections.

### Playlists « AI Tonight » : privée par usager + publique foyer (watch bucket)

`AiTonightPlaylistManager` maintient **deux familles de playlists jouables**
(option `TonightPlaylistEnabled`), détruites puis **recréées à chaque run
frais** de « À regarder ce soir » — la liste exacte des recommandations du
jour, sans accumulation — pour un enchaînement direct depuis n'importe quel
client Emby (miroir de la collection, même nettoyage de 3 h) :

- **Privée par usager** (v1.13.16.0) : « **AI Tonight · {usager}** »,
  `IsPublic=false` (invisible des autres comptes — défaut d'une playlist Emby
  créée sans MakePublic). Chaque run rafraîchit la playlist **du run** avec
  SES recos (déjà filtrées par sa policy parentale — v1.13.15.0) : un usager
  ne peut plus vider ni reconstruire la playlist d'un autre (la course de
  remplissage de l'ancien modèle unique disparaît).
- **Publique foyer** : « **AI Tonight** » (`IsPublic=true`, visible de tous —
  TV salon, invités), reconstruite **uniquement par les runs de l'usager
  « Tonight »** de la config, avec l'**intersection parentale** : un item du
  watch bucket est écarté si **un seul** usager actif porte une règle
  parentale qui l'interdit (même verdict que le gate des recos,
  `PermissionGate.IsParentallyAllowed`). Pourquoi : le contrôle parental Emby
  est **listing-only** (validé 2026-09-12 — un item visible dans une playlist
  est **lisible** par un compte restreint, la lecture n'est pas bloquée) ;
  l'intersection rend la surface foyer incapable d'exposer ce qu'un compte ne
  peut pas déjà voir. Le chat (`playlist_add`/`playlist_remove`, v1.13.18.0)
  vise la **playlist privée du compte admin** — un item ajouté au chat n'a
  pas traversé l'intersection du run « Tonight » ; la poser dans la privée
  de l'admin referme ce contournement, la publique reste remplie
  exclusivement par le run « Tonight ».
- **Résolution foyer « le plus avancé » (v2.2.0)** : dans la **publique**,
  une reco série/saison devient **l'épisode le plus avancé du foyer** (le
  max des positions (saison, épisode) résolues pour chaque compte actif
  non ignoré, porteur Tonight compris — `NextUpResolver.ResolveHouseholdEpisode`)
  et non plus le seul next up du porteur. Motif (vécu 2026-10-08, prod) : le
  porteur est souvent un compte technique sans historique (champ usager
  Tonight vide → premier admin) — sa résolution « premier épisode non vu »
  valait **l'épisode 1 pour chaque série**, quel que soit l'avancement réel
  du foyer. Le max rend un compte sans historique **neutre** : son épisode 1
  ne gagne que si personne n'a entamé la série (« nouvelle série pour le
  foyer ») ; à position égale, le porteur l'emporte (déterminisme). Tout vu
  pour tous = série sautée. La liste « **comptes ignorés** » (v2.2.0) retire
  des comptes de cet ensemble — leur position ne compte pas, porteur
  compris. Les **privées** restent résolues par usager.

- **Une feuille jouable par reco** : une reco **série ou saison** n'est jamais
  ajoutée telle quelle (Emby développe une série ajoutée à une playlist en
  TOUS ses épisodes — vérifié : un id série → 52 entrées) mais résolue en **un
  épisode « next up » non vu** — pour l'usager du run (playlists privées,
  `playlist_add` du chat) ou pour le foyer « le plus avancé » (publique,
  v2.2.0) ; les films/épisodes passent tels quels.
- **Repli next up (v1.13.10.1)** : sur ce build Emby, `GetNextUp` retourne
  **vide pour une série jamais commencée** — le repli prend le **premier
  épisode non vu** en ordre saison/épisode (donc S1E1 pour une série neuve),
  et aussi quand le next up retourné est déjà vu. La série n'est sautée que si
  **tout est vu**. S'applique aussi au `playlist_add` du chat.
- **Hygiène (v1.13.2)** : sur ce build Emby, `RemoveFromPlaylist` est inopérant
  — le reset passe par destruction + recréation ; le `playlist_remove` du chat
  signale honnêtement l'inopérance (les items tracés du tour
  restent retirables via l'interface Emby).
- **Modèle de visibilité Emby (validé 2026-09-12)** : playlist créée par un
  usager = **privée** (le propriétaire seul la voit), `POST /Items/{id}/
  MakePublic` = visible de tous, admin = voit tout ; la vue `?UserId=` + clé
  admin est **incohérente pour les playlists** — toute vérification passe par
  des tokens réels. Le nom (« AI Tonight » vs « AI Tonight · {usager} ») est
  le discrimineur in-process (l'entité Playlist n'expose pas de champ owner).
- **Poster par défaut (v1.14.0.7)** : chaque coquille (re)créée reçoit le
  poster embarqué **400×600** (même ressource que la collection, via
  `DefaultImageApplier`, idempotent) — coquille neuve = toujours sans image,
  le poster est donc (re)posé à chaque recréation, sur les privées comme sur
  la publique et les créations du chat. Stable : le collage dynamique Emby
  (`PlaylistDynamicImageProvider`) ne remplace qu'une image absente ou nommée
  `auto_poster_*`, jamais un `poster.jpg` standard.

### Nettoyage (tâche `AiTonightCleanupTask`)

Tâche planifiée **quotidienne 03:00**, **toujours active** (non gatingée) :

1. retire le tag `AI Tonight` de tous les items (+ l'ancien genre hérité du même
   nom, migration v1.13.3) via `AiTagger.RemoveAllAsync` ;
2. **vide** la collection `AI Tonight` (coquille conservée, re-remplie au prochain
   run frais) — best-effort ;
3. **détruit** les playlists `AI Tonight` (publique foyer et privées par
   usager, v1.13.16.0) — best-effort.

Les runs « ce soir » suivants réajoutent le tag / re-remplissent la collection /
recréent les playlists sur les recos toujours pertinentes.

---

## Audit santé

L'audit santé est **indépendant de la recommandation** : un run agent dédié interroge
l'outil `system_audit` (télémétrie système, journaux, transcodage, matériel/OS, disque,
bibliothèque) puis produit un **rapport Markdown** (constats tagués par gravité
🔴/⚠️/✅ + section « Actions recommandées »). Il se déclenche **à la demande** depuis la
page de config (bouton « Lancer l'audit santé ») ou l'endpoint `GET /Plugins/LLMAI/Audit`.

### Deux modes d'exécution (`AuditMode`)

- **`single` (boucle agent, défaut)** — l'LLM appelle lui-même `system_audit` de façon
  adaptative (il peut creuser un journal suite à un constat, enchaîner les actions dans
  l'ordre qui lui semble utile). Convient à un modèle costaud / cloud. **C'est le seul
  mode où la remédiation peut être exécutée** (si `AuditRemediationEnabled` est activé).
- **`deterministic` (rassemblement C# + rapport dosé)** — le C# rassemble **toutes** les
  sondes read-only lui-même (`GatherAuditDigestAsync`, zéro appel LLM pour le
  rassemblement), puis le rapport est rédigé **en sept doses de sections + un
  assemblage final** (un bloc Markdown par dose, prompt court et borné) : un modèle
  local/modeste (ex. gemma4) garde les règles de fidélité dans un contexte étroit, là
  où la rédaction d'un long rapport en une seule passe les perdait. **Fidélité dosée** :
  chaque constat est cité sous sa sévérité d'origine (critique → 🔴, avertissement → ⚠️,
  info → ℹ️, ok → ✅ — y compris les constats bénins, omettre est interdit), les valeurs
  (noms de comptes, nombres, âges, états) sont reprises **telles quelles** du JSON —
  jamais recomptées, arrondies ni interprétées. La remédiation y est **report-only**
  (l'LLM n'a pas d'outil pour l'exécuter).

### Actions de l'outil `system_audit`

| Famille | Actions (lecture seule, toujours disponibles) |
|---|---|
| Télémétrie & config | `server_info` (version, ports, chemins, redémarrage en attente, mise à jour, maintenance), `system_config` (configuration serveur complète via `IServerConfigurationManager.Configuration`), `active_sessions`, `scheduled_tasks` |
| Logs & flux | `list_logs` (dossier `LogPath`, `*.txt`), `inspect_log` (tail ou **grep + contexte**, confiné au dossier des journaux), `log_scan` (v1.15 — scan de motifs d'anomalies : exceptions groupées par classe, HTTP 4xx/5xx entrant/sortant, échecs ffmpeg, échec fournisseurs métadonnées + « Too Many Requests », Live TV/DVR, scans de bibliothèque, signal `[LLM_AI]` groupé par signature, refus d'authentification + verrouillages — profil `{error, fatal, warn}` **avec lignes témoins brutes**), `transcode`, `gpu_transcode` |
| Matériel & OS | `host_metrics` (BCL : process, GC, runtime, uptime, scan en cours, CPU transcodage agrégé — GPU uniquement par transcodage), `disk_storage` (`DriveInfo` + mapping chemins Emby), `processes` (détection d'**orphelins ffmpeg** par corrélation + top RAM/CPU + compteurs Emby) |
| Bibliothèque | `library_stats` (comptes par type + bibliothèques configurées + état du scan, via `ILibraryManager` — couche DB, pas FS brut), `missing_metadata` (échantillonnage des items sans synopsis/image/genres), `duplicates_check` (constat « Doublons » **natif** : groupes de films/séries partageant la même `PresentationUniqueKey` — même œuvre fichée en plusieurs dossiers ; cartes `.strm` et épisodes exclus) |
| Sécurité & hygiène | `security_check` (mots de passe manquants — **sonde suspendue près du seuil de verrouillage Emby** et jamais comptée dans ses échecs, comptes administrateurs multiples, clés API Emby avec âge/dernière utilisation, HTTPS, accès externe, IP publiques — volet sécurité ci-dessous), `upnp_check` (mapping UPnP/NAT), `metadata_health` (état des marquages `llmai-*` du plugin : comptes par tag, couverture DVR), `ratings_check` (hygiène des cotes, voir ci-dessous), `security_metrics` (compteurs d'activité + fenêtre d'événements de sécurité **du plugin** : SSRF bloqués, appels d'outils malformés/inconnus, échecs serveur, tours de chat refusés, actions déposées/approuvées/refusées — détection, voir ci-dessous) |

| Famille | Actions de **remédiation** (gate `AuditRemediationEnabled`) |
|---|---|
| Contrôle | `stop_session` (commande Stop à contrôleur admin, **confirmée par relecture** — repli `GoHome` si le client ignore l'arrêt direct, non confirmé rapporté honnêtement, v2.6.4), `trigger_task` (`QueueScheduledTask`), `send_message` (notification inbox **ou** toast OSD) |

Quand `AuditRemediationEnabled` est décoché, les actions de remédiation renvoient une
erreur JSON — le LLM doit alors **recommander** l'action dans son rapport sans
l'exécuter.

**Doublons de bibliothèque (`duplicates_check`, v2.1)** : le constat relaye le
critère **exact** du filtre natif « Doublons » du dashboard d'Emby — deux items
partagent la même `PresentationUniqueKey` (id TVDB + langue de métadonnées +
bibliothèque ; vérifié au item près contre `IsDuplicate=true`). Le plugin ne
détecte **rien** par lui-même : il regroupe ce qu'Emby voit déjà et rapporte les
groupes avec leurs dossiers (détail borné à 25 groupes), leurs angles morts étant
documentés dans la sortie (un même id porté dans deux bibliothèques ou sous deux
langues n'apparaît pas — le filtre natif a les mêmes). C'est le complément
*rapport* de la [prévention à la source](#ancrage-bibliothèque-sb-et-garde--fiche-déjà-portée--v21) :
celle-ci empêche les futurs cas à l'écriture, le constat prévient l'usager qu'une
**gestion manuelle** est requise sur les doublons déjà présents. Une clé
partagée ne prouve pas la même œuvre : deux œuvres voisines (une série et sa
dérivée) peuvent porter la fiche l'une de l'autre par erreur d'identification, et
le regroupement automatique des séries les amalgame alors dans l'interface. Le
constat demande donc de comparer les titres des dossiers avant toute action :
même œuvre, l'usager garde la meilleure copie ; œuvres différentes, il
réidentifie le dossier fautif au lieu de le supprimer ou de le fusionner — le
plugin ne fusionne ni ne supprime jamais. Cartes `.strm` et épisodes exclus (les cartes
partagent volontairement la fiche de leur source ; les épisodes dérivent de la
série). Le mode `deterministic` l'intègre à la dose « Bibliothèque et
métadonnées », le mode `single` l'appelle via le prompt d'audit par défaut.

### Sécurité

- **Admin-only** : l'endpoint résout l'usager appelant et vérifie `Policy.IsAdministrator`.
  Un non-admin reçoit `{Enabled:true, Error:"Réservé aux administrateurs."}`.
- **Confinement du système de fichiers** : il n'y a **pas d'outil générique de lecture
  de fichier**. `inspect_log` est épinglé au dossier des journaux avec trois gardes :
  `Path.GetFileName` (rejette tout slash/`..`), **whitelist d'extension**
  (`.txt`/`.log` uniquement) et **containment canonique** (`Path.GetFullPath` sous le
  dossier des journaux). Le LLM ne peut pas vaguer dans `/`.
- **Résolution des chemins Emby** : `server_info`/`list_logs`/`inspect_log`/`disk_storage`
  obtiennent les chemins Emby (program data, cache, transcode temp, métadonnées, **logs**)
  en résolvant `IServerConfigurationManager` via le host puis en lisant `.ApplicationPaths`
  par réflexion sur le nom. `system_config` expose `IServerConfigurationManager.Configuration`
  (la `ServerConfiguration` entière — cross-OS, lu en cours de processus, pas d'analyse XML).
  Repli : si l'appel `GetSystemInfo` échoue (sur certaines versions Emby il lève une
  `NullReferenceException`), les chemins proviennent quand même d'`ApplicationPaths` et le
  chemin des journaux est déduit par convention (`<ProgramDataPath>/logs`) — la couverture
  reste complète, seules les interfaces réseau manquent (signalé honnêtement dans le
  rapport).
- **Bibliothèque via DB** : `library_stats` / `missing_metadata` passent par
  `ILibraryManager` (couche DB) — aucun accès FS brut aux dossiers de la bibliothèque.
- **Remédiation gated** : `stop_session` / `trigger_task` / `send_message` vérifient
  `Plugin.Instance.Configuration.AuditRemediationEnabled` avant d'agir (défaut off).
  Le prompt d'audit demande en plus au LLM de ne **jamais** exécuter de remédiation sans
  demande explicite de l'usager (défense en profondeur). Depuis v1.13.30, ces actions
  ont aussi un chemin **chat** deux phases (carte, sans flag) — primitives partagées
  via `ServerRemediation`, un seul code métier pour les deux appelants. Depuis
  v1.13.30.1, les actions de remédiation n'apparaissent dans la description et le
  schéma de `system_audit` **que si le flag est activé** (sans flag, le LLM ne peut
  plus les voir ni les mal-router) ; notes de routage croisées : dans le chat, les
  tools DÉDIÉS sont la voie normale, l'erreur de gate redirige vers eux.
- **Processus : BCL pure** — `Process.GetProcesses()` n'expose que noms/temps CPU/âge,
  **jamais** les arguments ni le contenu : aucune fuite de secret.

### Monitoring de sécurité (détection)

À côté de la prévention (garde SSRF au connect, confirmation deux phases), le plugin
**se surveille lui-même** (`SecurityMonitor`, sans configuration) :

- **Compteurs** : appels/erreurs de `web_fetch`, hits de cache, SSRF bloqués
  (pré-contrôle et garde au connect), appels d'outils malformés ou inconnus,
  échecs serveur LLM, tours de chat refusés (rate limiter), actions déposées /
  approuvées / refusées / consommations refusées.
- **Journal borné** : les 200 derniers événements de sécurité (en mémoire, reset au
  restart). Chaque événement est **tracé durablement** dans le journal Emby sous la
  forme `LLM_AI[SEC] <kind> : <detail>` — un grep externe (`grep '\[LLM_AI\]\[SEC\]'`)
  conserve l'historique complet, rotation incluse.
- **Lecture** : sonde `system_audit action="security_metrics"` (intégrée au rapport
  d'audit, workflow 6c) et endpoint admin `GET /Plugins/LLMAI/SecurityMetrics`.
- **Signaux d'alerte** : `SSRF_BLOQUE` répété (tentative d'injection/SSRF),
  `TOOL_ERREUR`/`CHAT_REFUSE` en rafale, `ACTION_CONSOMMATION_REFUSEE` (un compte
  tente d'approuver une action d'un autre), `APPEL_TOOL_MALFORME` répété.

### Paramètre `Focus`

L'endpoint accepte un `Focus` libre (champ de la page de config) appendé au template
`AuditPrompt` pour orienter l'audit (ex. `disk`, `transcoding`) ou formuler une demande
explicite de remédiation (ex. « arrête la session XYZ » — qui n'aboutira que si la
remédiation est activée **et** le mode est `single`).

### Persistance du dernier rapport (v1.13.10)

Le rapport n'existait que dans le DOM de la page : quitter la page le perdait, et toute
relecture exigeait de relancer un audit (coût LLM inutile). Depuis v1.13.10, le
**dernier rapport réussi** est persisté dans `audit_report.json` (dossier de
configuration du plugin, écriture best-effort — `AuditReportStore.cs`), avec sa date,
son mode et son focus. Un seul enregistrement, écrasé à chaque run : la relecture ne
coûte **aucun LLM**.

- **Écriture à chaque run réussi** : les messages d'échec de `RunAuditAsync`
  (« Aucun serveur LLM configuré… », « Échec de l'audit… ») ne peuvent **jamais** écraser
  le dernier vrai rapport.
- **`GET /Plugins/LLMAI/Audit?Last=true`** : lecture seule du dernier rapport persisté,
  **sans exécuter d'audit** (zéro LLM), admin-only. La réponse porte
  `LastReport` / `LastGeneratedAt` / `LastMode`.
- **Page de config** : au chargement, la zone rapport affiche par défaut le dernier
  rapport persisté (« Dernier rapport persisté — [date] (mode …) ») ; le bouton
  « Lancer l'audit » régénère et écrase. Toute réponse admin porte aussi les champs
  `Last*` (jamais peuplés pour un non-admin — le rapport expose l'état du serveur).
- **Run détaché + single-flight (v1.15)** : le clic **répond immédiatement** et le run
  continue **en arrière-plan** — fermer la page ne l'interrompt pas, le rapport est
  persisté à l'arrivée (relecture gratuite par `?Last=true`). Une rafale de clics ne
  lance qu'**un seul** run (single-flight) ; la page affiche la progression
  (« Dose n/7 » en mode déterministe).

### Qualité du rapport (v1.13.9.13)

Deux garde-fous sur la restitution du rapport (et de la réponse de chat) :

- **Filet `LlmRunner.SanitizeReport`** : les petits modèles émettent parfois de la
  notation math LaTeX (`$\rightarrow$`) et du HTML cru (`<code>`) que la restitution
  Markdown rend illisible. Le filet remplace les flèches LaTeX par leur glyphe texte
  (« → »), retire les dollars de math-mode résiduels et dénude les balises
  d'habillage — best-effort, appliqué aux sorties audit (les deux modes) **et** chat.
- **Règle « Markdown pur »** injectée dans les prompts d'audit (boucle agent +
  doses déterministes + assemblage, FR + EN) : jamais de LaTeX, jamais de balises HTML.
- **`upnp_check` à constats structurés (v1.15)** : les trois issues de la sonde portent
  un tableau `findings` avec sévérité explicite — routeur silencieux = constat **ok**
  (« ÉTAT SAIN, jamais critique » — `upnp_available=false` n'est **pas** une panne),
  passerelle sans URL de contrôle = constat info, mappings présents = verdict par
  mapping. La sévérité vient de la structure C#, jamais du jugement du modèle : un
  routeur UPnP muet ne peut plus fabriquer de 🔴.
- **`log_scan` : jamais de compte nu (v1.15)** : le profil `{error, fatal, warn}` est
  accompagné de ses lignes témoins brutes (5 warn / 3 error / 3 fatal, tronquées à
  200 car.) — le rapport dit **ce qu'étaient** ces lignes (catégorie + propos), même
  bénignes ; un témoin déjà couvert par un motif renvoie à son groupe, et chaque motif
  non vide est cité groupe par groupe avec sa gravité suggérée.

---

## Identification des enregistrements orphelins

Quand Emby termine un enregistrement DVR, il l'**importe dans une bibliothèque**
(Movies/Series) et tente de l'identifier, puis écrit les métadonnées dans un `.nfo`.
Pour les **titres québécois**, le lookup TMDB/TVDB échoue souvent (le catalogue utilise
les titres de France ou originaux) : l'item finit **sans id IMDb/TMDB** — un
**orphelin**. L'usager corrige alors à la main (recherche web → id IMDb) puis
**verrouille** les champs. La tâche planifiée **`OrphanIdentifyTask`** (quotidienne
**04:00**, juste après le nettoyage 03:00) automatise cette démarche.

> ℹ️ **Découverte** : la tâche **scanne les items `Movie`/`Series` de la bibliothèque**
> (`ILibraryManager.GetItemList`, `Recursive=true`) et retient ceux sans id
> IMDb/TMDB/TVDB. Elle n'utilise **pas** `ILiveTvManager.GetRecordings`, qui ne retourne
> que les enregistrements **actifs/à venir** — les enregistrements **terminés** vivent
> en bibliothèque comme des items normaux. Les cartes `.strm` sont exclues
> (extension `.strm`).

> 💡 **Liste d'exclusion (v2.17.0, étendue au watcher en v2.20.20)** : avant
> toute résolution, la passe 04 h **et la validation de fin d'enregistrement**
> appliquent le champ « Titres exclus » (`OrphanExcludedTitles`) — un item dont
> le titre correspond (égalité exacte, ou préfixe suivi d'une frontière de mot ;
> casse et accents tolérés) est ignoré sans aucun appel d'identification
> (S0/S1/S2/S3) ni étiquette, et chaque exclusion est logée nominativement. Voir
> [Configuration](#identification-des-enregistrements-orphelins).

> 💡 **Téléchargeurs natifs décochés sur la bibliothèque DVR (option selon le besoin :
> identification plus sûre ; studio/distribution/équipe via Emby — v2.20.17)** : la source des fausses fiches d'Emby est **éliminée à l'origine** —
> sans téléchargeurs cochés sur la bibliothèque d'enregistrements, `MetadataService`
> ne relance aucune recherche par titre après l'import ; c'est le plugin qui
> identifie seul via la vérité EPG (audit de fin d'enregistrement + passe 04 h) et
> pose la fiche (ids TMDB/TVDB/IMDb, synopsis, genres, affiche), les verrous et les
> tags. Nuance vérifiée en réel : `EmbyTV` interroge quand même TVDB/TMDB **au
> démarrage de l'enregistrement** pour nommer le dossier (« Titre (Année) ») et
> écrire les premiers ids dans le `tvshow.nfo` — le filet d'audit du plugin couvre
> ces ids-là ; en revanche **plus aucune fiche erronée n'est posée à l'import** (le
> scénario qui motivait la correction après coup ne se produit plus). Sur les
> bibliothèques permanentes, gardez les téléchargeurs natifs cochés : le `.nfo`
> transmet les ids validés par le plugin et l'enrichissement se fait par id exact.
> Le plein rendement suppose toutes les sources branchées : clé **TMDB** (recherche
> multilingue S1, validation S2/S3, fiches), instance **SearXNG** (S3), clé
> **TVDB** (ids de séries proposés en S2 et validés via `TMDB /find tvdb_id` ;
> l'outil `tvdb_search` du chat pour enquêter sur les cas têtus) et serveurs
> **LLM** (propositions S2 + juge de synopsis) — voir [Clés API](#clés-api) et
> [Serveurs LLM](#serveurs-llm).

### Flux (trois stages)

1. **S1 — nettoyage + recherche multilingue.** Le titre EPG est débarrassé de son
   bruit par `CleanEpgTitle` (marqueurs `HD`/`VOSTFR`/`VF`/`VO`, « Rediff. »/« Inédit »,
   `S##E##` / `Saison \d` / `Épisode \d`, parenthèses, **dates ISO**) puis recherché
   sur TMDB en plusieurs langues : **la langue du contenu en tête** (voir
   [Langue des fiches](#langue-des-fiches-v115) ci-dessous), l'autre langue
   standard, puis la langue de l'usager. Un candidat est retenu si le **titre normalisé**
   correspond (garde-fou contre un mauvais match ambigu), avec contrôle de l'année.
   **S1 est lancé aussi sans `ProductionYear` (v1.13.28)** : sans année fiable,
   la doctrine de corroboration s'applique — seule l'**égalité exacte** du titre
   du guide avec la fiche est une preuve (un homonyme dont le titre diffère —
   inclus, traduit… — ne passe pas) ; cas réel : « La foudre, un éclair de
   génie », fiche movie 2026 au titre identique, atteignable par la recherche
   seule alors que le LLM hallucinait à chaque essai. **Cas
   particulier (v1.13.27) — marqueur de date d'Emby** : quand le titre se termine
   par une date ISO collée par Emby (échec d'identification : la date est celle de
   la diffusion, pas l'année de l'œuvre), l'année est dite **soft** : S1 part sans
   filtre d'année, la garde ±1 est désactivée, l'acceptation repose sur le titre
   lexicale + le juge synopsis. La recherche filtrée par année qui échoue est de
   plus **rejouée sans filtre** (cascade annuelle, tout orphelin). **Repli
   d'année depuis le chemin (v2.20.22)** : quand ni la vérité EPG figée ni
   `ProductionYear` ne portent d'année, le résolveur déduit l'année de la partie
   `(xxxx)` du **chemin** de l'item, selon la convention de nommage Emby — le
   dossier de la série seul pour une série ; le nom du fichier puis au plus le
   dossier parent immédiat pour un film (en sautant un dossier disque
   `VIDEO_TS`/`BDMV`, jamais plus haut). Variants couverts : multi-versions
   (`300 (2006) - 1080p.mkv`), stacking (`Avatar (2009)-cd1.mkv`), ISO
   (`Alien (1979).dvd.iso`), tags d'id (`Casino Royale (2006) [tmdbid=36557]`),
   titres à points (`Mr. Robot (2015)`), titres numériques (`1945 (2017)`,
   `Film (1984) (2020)` → dernière occurrence dans `[1900 .. année courante + 2]`).
   L'année déduite ne sert qu'à la garde — jamais d'écriture sur une année
   connue ; usage traçable au log.
2. **S2 — proposition LLM validée par TMDB** (si S1 échoue). `LlmRunner.ResolveIdsAsync`
   demande au LLM un id IMDb/TMDB — **ou TVDB pour une série** (v1.13.27, validé via
   `TMDB /find` par `tvdb_id`) — à partir du titre EPG + overview + chaîne (appel
   one-shot, multi-serveur avec repli). La proposition n'est **jamais appliquée telle
   quelle** : elle est validée via `FindByExternalIdAsync` (TMDB `/find` par
   `imdb_id`/`tvdb_id`) ou `LookupMetaByIdAsync` (détail par `tmdb_id`) — **TMDB est
   la source de vérité**, un id halluciné renvoie null. À défaut, le titre original
   proposé est passé à S1.
   Chaque candidat doit ensuite passer une **porte d'acceptation sémantique** :
   - **garde-fou année** (`YearCompatible`, ±1 an ; toute année inconnue ou
     aberrante `< 1900` — « 0 si inconnu » du LLM, gracenote `Year=1` —
     lève la garde). **Année-thème** (v2.4.4, cas réel « 1945: l'année qui
     a changé l'histoire » — documentaire de 2020 dont le guide porte
     `ProductionYear=1945`, l'année-SUJET, ≥ 1900 donc invisible au garde
     aberrante) : un enregistrement DVR ne peut pas précéder son œuvre —
     une fiche postérieure de plus d'un an à l'année de l'item désigne une
     année-thème, l'année de l'item est traitée comme **non fiable** pour
     ce candidat (garde levée, preuve par égalité exacte du titre du guide
     ou juge synopsis — un homonyme d'une autre époque reste rejeté par le
     titre) ;
   - **juge LLM de synopsis** (`LlmRunner.JudgeSynopsisMatchAsync`) qui compare le
     synopsis EPG au synopsis TMDB et confirme qu'ils décrivent la *même œuvre* — un id
     qui existe mais qui pointe vers un film homonyme d'une autre époque (ex. « Le
     guérisseur » 1953 vs 2017) est **rejeté**, et on continue de chercher. Reproduit la
     méthode manuelle de l'usager (comparaison synopsis + date). Skippé quand l'EPG n'a
     pas de synopsis comparable — mais sur les voies **par id**, la branche « sans
     synopsis » exige alors une **corroboration** : titre lexicale (EPG nettoyé vs titre
     TMDB, inclusion acceptée) **ou** années présentes des deux côtés ; sinon rejet
     explicite (« preuve insuffisante »). Sans cette garde, un id halluciné tombant sur
     une fiche réelle mais sans rapport (fiche vide : ni synopsis, ni année) était
     accepté sur la seule foi de l'id. Le verdict + la justification sont logués.
   - **juge web du bras faible (v2.20.21)** : sur les voies **par id** sans synopsis
     comparable, la corroboration par la seule année ne suffit plus — quand l'année des
     deux côtés concorde mais qu'aucune correspondance de titre n'existe, le résolveur
     consulte une recherche web SearXNG **partagée entre les étapes**
     (`WebEvidenceContext`) et ancre chaque résultat par **clé exacte de titre**
     (suffixes de site et qualificateurs année/type retirés — jamais par contenance) :
     **Confirme** (un résultat ancré résout sur le même id TMDB) → acceptation normale ;
     **Infirme** (les résultats ancrés désignent un autre id compatible) → candidat
     rejeté, S3 prend le relais sur ces mêmes résultats déjà en mémoire ; **Silence**
     (SearXNG désactivé, indisponible, ou aucun résultat ancré) → rejet vers
     `llmai-needs-review` — visible et récupérable, jamais un gel silencieux. Le cas
     générateur : une fiche au titre totalement étranger au titre local qui passait la
     porte sur la seule coïncidence d'année. Les chemins forts (juge de synopsis,
     égalité lexicale exacte, ancrage bibliothèque) restent strictement inchangés.
3. **S3 — recherche web (SearXNG) → ids IMDb/TMDB** (si S1 et S2 échouent, et
   `OrphanSearXngEnabled`). La tâche interroge l'instance **SearXNG** auto-hébergée
   (champ `SearXngUrl`, moteurs éventuellement forcés via `SearXngEngines`,
   déjà utilisé par l'outil `web_search` du LLM —
   [SearXNG](https://docs.searxng.org/) ; repli Ollama
   cloud), extrait les **ids IMDb et TMDB** des URLs de résultats (regex
   `imdb.com/.../title/tt…` et `themoviedb.org/(movie|tv)/<id>`, ordre
   d'apparition = pertinence SearXNG — les fiches sans présence IMDb
   deviennent atteignables, v1.13.27), puis valide chaque id via
   `FindByExternalIdAsync`/`LookupMetaByIdAsync` + la **même porte
   d'acceptation** (année + juge synopsis). Reproduit **exactement** la méthode
   manuelle de l'usager (web-search du titre → id IMDb → Emby tire TMDB →
   comparaison synopsis+date) et résout les **titres paraphrasés québécois**
   qu'aucun catalogue ne connaît (ex. « L'histoire de Jean Seberg » → film
   « Seberg » 2019 → tt1780967). Un candidat accepté **sans synopsis à
   comparer** est logué « à confirmer visuellement » (on fait confiance au classement
   SearXNG, comme l'usager le ferait avant de valider à la main).

### Ancrage bibliothèque (SB) et garde « fiche déjà portée » (v2.1)

Emby type l'import DVR d'après le **titre EPG du programme** : chaque variation de
titre (suffixe « (année) », traduction, renommage du guide) enfante un **nouveau
dossier** — Emby ne fusionne jamais par fiche, son identité est le dossier. Un
enregistrement est donc souvent le **double d'une œuvre déjà identifiée** en
bibliothèque, possiblement dans une autre bibliothèque. Or la chaîne S0→S1→S2→S3
ré-identifie l'œuvre **depuis les banques** et peut *diverger* de la fiche du
dossier existant — deux dossiers d'une même œuvre finissent avec deux fiches
différentes (ou pire : une fiche erronée écrite sur l'un d'eux). Deux mécanismes
(v2.1) ferment cette faille, **à la source**, sans scanner la bibliothèque ni
dupliquer le filtre natif « Doublons » d'Emby :

1. **SB — ancrage bibliothèque (dossier frère)** : avant toute banque externe,
   la bibliothèque de l'usager est interrogée — un item homonyme (± « (année) »,
   parenthèses et bruit EPG retirés) portant déjà une fiche la propose comme
   **candidat n° 0 à la porte d'acceptation commune** (titre/année/juge). La
   curation de l'usager prime sur les catalogues ; quand l'ancrage réussit,
   S0/S1/S2/S3 ne courent pas. Règle d'année dédiée aux séries : un
   enregistrement ne peut pas **précéder** la première diffusion de sa série
   (année item ≥ année fiche − 1 — les saisons d'une série longue se diffusent
   des années après la première : un enregistrement 2020 peut être la série
   fichée 2011), mais un dossier frère homonyme d'une **autre époque** sans
   synopsis à arbitrer est rejeté (reboot/homonyme). Rejet → la chaîne S0→S1→S2→S3
   suit son cours. Fiche du frère illisible dans le type de la passe (fiche
   croisée) : pas d'ancrage — le repli de type s'en charge.
   **Porte de durée (films seulement, v2.23.2)** : après chaque étape (SB, S0,
   S1, S2, S3), une fiche film dont le ratio durée du fichier / durée TMDB sort
   de la bande **0,70–1,60** est rejetée à l'étape qui l'a trouvée (log avec les
   deux durées) et la chaîne continue — un homonyme en bibliothèque de 43 min ne
   « prouve » plus un fichier de 124 min. Bande large à dessein : la durée d'un
   enregistrement varie (pubs incluses, version télé coupée, marges DVR). Séries
   exclues ; durée inconnue d'un côté → pas de rejet. Valable pour la passe
   nocturne ET le chat.
2. **Garde « fiche déjà portée »** : à la porte d'acceptation, pour **tout
   candidat de toute voie** (SB/S0/S1/S2/S3), avant d'écrire — qui d'autre dans
   la bibliothèque porte déjà ce tmdb/tvdb/imdb (requête indexée par id
   provider, la plomberie du repli IMDb des recommandations) ?
   - **aucun autre porteur** → passage (fiche neuve pour la bibliothèque) ;
   - **porteur au même titre** (± « (année) ») → passage + ligne de log
     « même œuvre en deux dossiers » — le signalement de doublons tombe
     **gratuitement, en passant** ; la fusion manuelle reste à l'usager (le
     plugin ne touche jamais les fichiers) ;
   - **porteur au titre divergent** → le juge LLM de synopsis arbitre le
     synopsis EPG contre l'overview du porteur (tout en processus, zéro appel
     web) : même œuvre renommée/traduite → passage ; **œuvres différentes**,
     juge indisponible ou aucun synopsis à arbitrer → **rejet par prudence**
     (l'item finit `llmai-needs-review` si la chaîne échoue — l'humain tranche :
     doublon de dossiers ou fiche erronée sur le porteur ?) ;
   - garde déterministe préalable : un candidat qui **contredit un id déjà
     porté par l'item** est rejeté (défensif — le retrait d'ids de l'audit
     Emby est best-effort, un échec y laisse l'ancienne fiche en place pendant
     la reprise S1/S2/S3).

**Effet systémique** : les fiches **convergent** — deux dossiers d'une même
œuvre portent la même fiche, et le filtre natif « Doublons » d'Emby (même id
TVDB) devient fiable. Le plugin ne duplique pas ce filtre : il l'alimente en
données correctes, le signale en passant quand le pipeline rencontre un
doublon, et l'[audit santé](#audit-santé) en relève le constat complet
(action `duplicates_check`) pour prévenir l'usager qu'une gestion manuelle
reste requise sur les dossiers déjà doublés.

### Langue des fiches (v1.15)

La fiche TMDB recherchée/relue par S1/S2/S3 suit la langue du **contenu** — même règle
qu'Emby (une chaîne française reçoit des métadonnées françaises, une chaîne anglaise des
métadonnées anglaises) :

1. **Langue de la bibliothèque Emby** de l'item (`PreferredMetadataLanguage`, réglable
   par bibliothèque dans Emby — les configurations d'Emby priment, rien n'est codé en
   dur côté plugin) ;
2. à défaut, **langue du programme** : le synopsis EPG d'abord (la langue de l'entrée
   de guide — une chaîne FR y parle français même quand le titre de l'œuvre reste
   anglais, ex. « The Walking Dead » sur une chaîne française), le titre en repli
   (détection déterministe : accents + mots-outils, zéro LLM ; ex æquo → indéterminé) ;
3. à défaut, la langue de l'usager (comportement historique, ordre de cascade
   inchangé).

La langue retenue passe **en tête de la cascade de recherche S1** — le titre de la
fiche devient lexicalement comparable au titre du guide pour la porte d'acceptation
(une œuvre française ne revient plus avec un synopsis anglais parce que la cascade
partait en `en-US`). Les pastilles `.strm` ne suivent **pas** cette règle : leur
enrichissement (prose LLM et fiche) reste dans la langue de l'usager (voir
[Langue de réponse du LLM](#langue-de-réponse-du-llm)).

#### Priorité des langues du synopsis (v2.20.18)

L'option **« Priorité des langues TMDB »** (`TmdbLangPriority`, page de configuration —
codes séparés par des virgules, par ordre de préférence, ex. `fr-CA, fr-FR, en-US`)
gouverne la langue du **synopsis** des fiches appliquées aux enregistrements.
**Vide (défaut) : comportement décrit ci-dessus, inchangé au bit près.** Non vide :

1. **contenu d'abord** : la langue détectée du contenu (synopsis EPG d'abord, titre en
   repli) met sa **famille** en tête de la liste — `fr-CA` et `fr-FR` devant `en-US`
   pour un contenu français, miroir pour un contenu anglais ; détection indéterminée →
   langue de la bibliothèque de l'item ;
2. la fiche est lue **une seule fois** avec `append_to_response=translations` et le
   synopsis est pris dans la **première langue disponible de la liste** : un rang muet
   (vide sur TMDB) passe au suivant, le **dernier rang sert de repli** ;
3. le **titre** reste lu dans la langue du contenu (doctrine des portes lexicales,
   inchangée).

Le point structurel que l'option débloque : TMDB **ne fait aucun repli croisé** entre
variantes régionales d'une même langue — une fiche dont le synopsis français n'existe
que sous `fr-CA` revient **vide** pour un fetch `language=fr-FR`, et le pipeline se
repliait alors sur l'anglais (synopsis en-US posé sur un enregistrement français).
Sans l'option, `fr-CA` ne peut pas non plus s'écrire dans la requête : l'expansion
canonique du plugin ne connaît que `fr-FR` pour la famille française. Codes à deux
lettres acceptés (étendus : `fr` → `fr-FR`, `en` → `en-US`), familles inconnues
conservées telles quelles (`bg`, `nl`…), entrée non valide ignorée et journalisée.
Configuration vivante : sans redémarrage.

### Application non destructive + verrouillage

Quand un candidat est validé (et hors dry-run), `OrphanIdentifyTask` :

- remplit les **ids provider** absents (`SetProviderId` `tmdb`/`imdb`/`tvdb`) ;
- remplit un `Overview` **vide**, des `Genres` **vides**, un poster `Primary`
  **manquant** (téléchargé depuis TMDB, `IProviderManager.SaveImage`), une
  `ProductionYear` **absente** (v2.20.19 : l'année de l'**œuvre** portée par la fiche
  validée — sortie d'un film, première diffusion d'une série — jamais l'année de
  diffusion EPG ; une année déjà présente n'est jamais écrasée) — jamais n'écrase
  une valeur existante ;
- **verrouille `MetadataFields.Name`** (le titre EPG n'est **jamais modifié** — préservé
  pour scanner l'EPG plus tard à la recherche de nouveaux programmes) ainsi que les
  champs remplis (`Overview`/`Genres`) — **add-only** : aucun verrou existant n'est
  retiré, reflétant la pratique manuelle de l'usager. `ProductionYear` n'est pas
  verrouillable champ par champ (l'enum `MetadataFields` du SDK Emby 4.10 n'a pas ce
  membre) : l'année posée est protégée par le tag `llmai-identified` — un item
  identifié n'est jamais re-traité ;
- ajoute le tag **`llmai-identified`** et persiste (`UpdateToRepository`).

Les échecs du pipeline sont distingués selon la nature de l'échec (v1.13.20.0) :

- **candidats vus mais rejetés** (une banque liste le titre, la porte le refuse) →
  tag **`llmai-needs-review`** (à revérifier à la main — une action humaine reste
  possible) ;
- **aucun candidat vu dans aucune banque** (SB/S0/S1/S2/S3 sans aucun résultat) → tag
  **`llmai-not-found`** — état **terminal** : rien à réviser, la fiche EPG est la
  meilleure métadonnée disponible. Gelé pour la passe nocturne (plus aucun appel) ;
  réactivable en retirant le tag (éditeur de métadonnées Emby) si une banque ajoute
  le titre plus tard.

Dans les deux cas aucun id n'est écrit ; un item `needs-review` retraité bascule
automatiquement vers le bon tag.

### Idempotence & dry-run

Les items déjà tagués `llmai-identified` sont **ignorés** au passage suivant
(idempotence par tags). Avec **`OrphanRetryNeedsReview`**, les items `llmai-needs-review`
sont **retraités** (au lieu d'être ignorés) — pour y repasser S3 une fois SearXNG
configuré ; en cas de résolution, le tag `needs-review` est **remplacé** par
`identified`. Les items `llmai-not-found` sont **toujours ignorés** (état terminal).
Avec **`OrphanIdentifyDryRun`**, la tâche n'écrit
rien : elle logue chaque orphelin + la résolution proposée (S1/S2/S3) et un bilan
(résolus / needs-review / ignorés / erreurs) — pour valider la qualité des résolutions
avant de basculer en application. Best-effort : un item en erreur n'interrompt jamais le
passage (per-item try/catch). Scope : **items de bibliothèque `Movie`/`Series`**
(enregistrements DVR terminés importés en bibliothèque), pas les cartes `.strm`.

> ⚠️ **Année de référence** : l'année utilisée par S1 (filtre `primary_release_year`) et
> par la garde-fou année de S2/S3 est `ProductionYear` **uniquement**. Pour un
> enregistrement DVR, `PremiereDate`/`DateCreated` sont des dates de **diffusion** ou
> d'enregistrement (ex. 2024), pas l'année de sortie du film — les utiliser filtrait
> TMDB à tort et ratait des films existants. Les orphelins sans `ProductionYear`
> sautent la **garde d'année** de S1 : la recherche tourne, mais sans année
> fiable seule l'**égalité exacte** du titre du guide avec la fiche est une
> preuve (doctrine de corroboration v1.13.28) — un homonyme au titre
> différent ne passe pas.

> 📌 **Vérification recommandée** : activer `OrphanIdentifyEnabled` **avec**
> `OrphanIdentifyDryRun` coché, déclencher la tâche manuellement (Dashboard ▶ Tâches
> planifiées) et inspecter les lignes `[LLM_AI] OrphanIdentify` du journal avant de
> décocher le dry-run pour une vraie application.

### Fiches croisées film/série — cascade de type (repli series→movie)

Toutes les lectures TMDB (recherche S1, validations S2/S3, audit) interrogent le
**type Emby de l'item** (`Movie` → `/movie`, `Series` → `/tv`). Or Emby type
l'import DVR d'après le guide : un film/documentaire diffusé avec des
métadonnées d'épisode (titre d'épisode, saison, marqueur IsSeries du programme)
atterrit en `Series`/`Episode` alors que l'œuvre est un film — la banque « tv »
de TMDB ne la connaîtra jamais, et le `/find` d'un id IMDb de film ne regarde
que `movie_results` (cas réel du 2026-09-20 : « La foudre, un éclair de génie »,
film `tmdb=1674784`, importé comme série puis taggé `llmai-needs-review` après
une résolution tentée uniquement en kind series).

**Cascade implémentée (repli de type series→movie)** — quand l'item est une
série et que la chaîne échoue en kind series, le pipeline complet
(SB → S0 natif Emby → S1 → S2 → S3) est **rejoué en kind movie** sur le même item,
avec la même porte d'acceptation (année ±1 + garde lexicale — inclusion
contiguë **ou sous-séquence ordonnée de tokens**, p. ex. « ADN business :
la face cachée des tests grand public » vs « ADN, la face cachée des tests
grand public » — + juge synopsis) :

- la passe nocturne peut relayer une **vérité EPG différée** (v2.16.3) : quand
  le watcher a gelé l'entrée d'un épisode « couvert par l'audit de sa série à
  la passe 04 h », cette passe relit du store (`recording_validate.json`)
  l'entrée la plus récente dont le chemin vit sous le dossier de la série et
  l'injecte dans ce repli **film seulement** — l'année du guide y vaut année de
  l'œuvre, le repli part donc avec l'année et le synopsis EPG. **La passe série
  reste volontairement sans vérité** (l'année EPG d'un épisode vaut celle de sa
  SAISON — l'injecter casserait la garde ±1 des séries longues orphelines) ;
  le titre de l'entrée différée est ignoré à dessein (titre d'épisode ≠ titre
  de série — repli sur le nom de l'item).
- une fiche croisée acceptée est **appliquée** (non destructive + verrous — le
  type de l'item, fixé par Emby à l'import, n'est jamais modifié) mais taguée
  **`llmai-needs-review`** avec un log explicite (« fiche de type film
  appliquée sur un item série — à confirmer ») plutôt que `llmai-identified` :
  Emby ne peut jamais relire une fiche croisée au refresh (les providers
  interrogent selon le type de l'item) ;
- à la passe suivante, l'audit `OrphanAuditTaggedIds` — et l'audit des
  identifications Emby avec vérité EPG — relit la fiche **sous le type opposé**
  quand elle est illisible sous le type de l'item : match lexical du titre →
  confirmation (tag `llmai-identified`, verrous déjà posés). Un item
  `needs-review` portant une fiche croisée correcte **converge donc tout seul**
  au passage suivant ; une confirmation humaine reste possible (éditeur Emby :
  retirer l'id si la fiche est fausse, sinon laisser converger).
- **Tag + notification** : la fiche croisée appliquée pose un tag add-only
  `llmai-cross-kind` (survit à la confirmation — filtrable dans Emby) et une
  notification courte et nominative est envoyée aux administrateurs
  (v2.4.6 : route admin-only de la page de configuration, usagers « Autoriser
  la gestion du serveur » seulement — limitée aux
  nouvelles : l'œuvre y est nommée avec le sens du croisement). Le lien de la
  notification est un lien profond — fiche Emby de l'œuvre pour un item unique, file
  « cross-kind » de la page de configuration (section dépliée) pour plusieurs.
  Le lien voyage dans le champ `Url` d'Emby **et en fin de description**
  (v2.4.5 : les canaux de lecture — webhooks, courriel — ignorent le champ
  `Url` mais rendent la description) ; l'envoi est journalisé avec le lien
  construit (« — lien : … », ou « (aucun) » en fail-open).
  Pour replacer l'œuvre dans la bibliothèque de son type : déplacez le fichier
  (Emby le ré-importe avec le bon type et le plugin le ré-identifie) — le
  plugin ne déplace jamais de média.

Le repli est **unidirectionnel** (series→movie seulement) : l'inverse (œuvre
sérielle importée comme Movie) n'est pas observé, et un vrai film homonyme
d'une série risquerait un faux match. Restent hors cascade : S1 via
`/search/multi` (le repli rejoue la recherche par kind, pas en multi) et S3 qui
lirait le type dans l'URL TMDB elle-même.

**Validé en production (2026-09-20, première passe).** 4730 items scannés,
0 erreur : 7 fiches croisées appliquées et notifiées à tous les usagers, dont
« ADN, la face cachée des tests grand public » résolue dès **S0** (recherche
native Emby + garde par tokens : TMDB l'indexe sous « ADN business : la face
cachée des tests grand public ») ; un item coincé en `needs-review`
(« Les voleurs d'identité ») a convergé tout seul via la relecture croisée de
l'audit ; un titre à horodaté underscore (« Alerte en orbite
2023_10_23_20_00_00 ») validé par l'audit contre le sous-titre officiel.

> **Piège TMDB — les pièges du chemin « titre proposé par le LLM ».** La
> recherche S2 passe `primary_release_year=<année devinée>` : (1) pour une
> œuvre récente que le modèle ne connaît pas, l'année devinée peut être
> fausse et le filtre rend la vraie fiche invisible (« La foudre, un éclair
> de génie » — fiche movie 2026, année devinée ≠ 2026 → 0 résultat à chaque
> passe, alors que la même requête **sans filtre d'année** la trouvait) —
> corrigé par une **cascade annuelle en repli** ; (2) plus sournois : le LLM
> répond `"year":0` (sa convention « 0 si inconnu »), qui était parsé en
> `expectedYear=0` — et TMDB **ignore** `primary_release_year=0` (la fiche
> est donc trouvée) tandis que la garde d'année rejetait
> `YearCompatible(0, 2026)`… en silence. Corrigé : « 0 si inconnu » reste
> null, toute année `< 1900` est traitée comme inconnue partout, et sans
> année fiable côté item un **titre exact** prime sur l'année devinée (une
> correspondance lâche garde la garde d'année, et est rejetée sans année
> fiable ni synopsis comparable — une proposition non exacte du LLM ne doit
> jamais suffire). (3) Enfin, même la corroboration des voies par id peut se
> valider elle-même : l'année et l'id viennent tous deux du LLM, et un
> halluciné (`tt1054588`, « Un Éclair de génie » 2008) a passé le fil via un
> titre de fiche **suffixe** du titre EPG + une année devinée cohérente-fausse.
> Désormais, sans synopsis comparable : sans année fiable, seule l'**égalité
> exacte du titre du guide** avec la fiche est une preuve sur les voies
> LLM/web ; avec une année fiable, la garde lexicale (titre du guide) ou
> l'année corroborante suffit. Les rejets de la porte et
> les ids extraits par S3 sont désormais logués — des impasses qui étaient
> totalement invisibles (fiche correcte rejetée sans trace ; id IMDb réel
> `tt40791857` extrait du web puis refusé par `/find`, plus récent que le
> mapping TMDB). Rappel : le cache TMDB 24 h n'archive que les résultats
> valides, jamais les erreurs — un « aucun film » se rejoue donc
> intégralement à la passe suivante. Pour diagnostiquer : re-boucler la
> recherche avec et sans `primary_release_year`, puis regarder les lignes
> « rejeté — année incompatible / garde de titre / voie LLM sans synopsis »
> du journal avant d'incriminer le pipeline.

---

## Traduction IA des genres EPG (GenreCleaner)

**GenreCleaner** (plugin officiel du catalogue Emby) normalise les genres : à chaque
scan/refresh, il remappe les genres bruts des items vers un **vocabulaire curaté**
(`AllowedGenres` — ex. votre liste française « Comédie », « Documentaire »,
« Sport »…) via une table `GenreMappings` (`brut → curaté`), et retire ce qui n'y
figure pas. Les deux plugins forment une **boucle fermée** :

- **GenreCleaner agit** — il écrit les genres de la bibliothèque et de l'EPG ;
- **LLM_AI cure** — il détecte les genres que GenreCleaner ne connaît pas encore et
  fait proposer par le LLM les mappages manquants, que l'admin valide avant écriture
  directement dans `GenreCleaner.xml`.

Sans ce pont, maintenir la table `GenreMappings` à la main est un travail sans fin :
l'EPG émet des centaines de variantes brutes (`Bus./financial`,
`Track/field`, `Political News Satire & Talk`…), et un seul canal thématique peut
introduire dix genres inconnus en une mise à jour EPG.

### Genres curatés dans les outils EPG

Le pont ne s'arrête pas à l'écriture des mappages : les outils EPG du LLM
(`epg_series`, `epg_movies`, `epg_tonight`) **émettent eux-mêmes des genres curatés** —
`GenreCleanerMap.MapGenres` applique la table de sa section (films/séries) aux genres
bruts avant de les injecter dans les résultats. Le LLM voit donc le **même vocabulaire**
que le profil de goût de l'usager (bibliothèque, déjà curatée par GenreCleaner) :
« Comédie », « Drame », « Sport »… au lieu de `Sitcom`, `Dark comedy`, `Track/field`.

Les **whitelists et exclusions de genres** (`GenreWhitelist`, exclusions
`documentary`/`news` en mode premieres_only) matchent la clé **brute ET mappée**
(`GenreCleanerMap.GenreKeys`) : une whitelist saisie dans le vocabulaire EPG brut
continue de matcher après activation du mapping — et inversement. Les exclusions par
défaut sont bilingues (`documentary`/`news` + `documentaire`/`nouvelles`).

### Analyse (bouton « Analyser »)

`GET /Plugins/LLMAI/GenreProposals` (admin) :

1. **Collecte** — `CollectUnmapped` requête les programmes EPG **à venir**
   (`IncludeItemTypes=Program`, `HasAired=false` — ce sont eux que les
   recommandations émettent), séparément pour la classe films (`IsMovie=true`) et
   séries (`IsSeries=true`), et retient chaque genre **non couvert** : ni mappé dans
   la table de sa section, ni présent tel quel dans son `AllowedGenres`.
   Requête library calquée sur `BuildGenreMap` (les DTO de `GetPrograms` ne portent
   pas `Genres` sur ce build). Plafond : 60 genres non mappés par section.
2. **Prompt LLM** — un appel one-shot (`ChatWithFallbackAsync`, mêmes
   serveurs/priorités que le reste du plugin, repli multi-serveur) reçoit les deux
   listes **et** les deux vocabulaires curatés. La langue des propositions suit la
   cascade de langue du plugin (`ResponseLanguage` → langue d'affichage Emby →
   `TmdbLanguage`).
3. **Réponse à trois niveaux** :

| Niveau | Affichage (page de config) | Action « Appliquer » |
|---|---|---|
| **Proposition** — le LLM a trouvé un équivalent dans le vocabulaire existant | case `Genre → Cible` (`Movies · Series` selon les sections où le genre apparaît) | ajoute le mappage `Genre → Cible` dans `GenreMappings` |
| **Suggestion de nouveau genre** — aucun équivalent ; le LLM propose un nom court et général (ex. un cluster de genres techniques → « Technologie »), étiqueté *nouveau genre* | case `Genre → NouveauNom` + badge *nouveau genre* | ajoute `NouveauNom` à `AllowedGenres` **et** le mappage `Genre → NouveauNom` — en un clic |
| **Orphelin** — le LLM juge le genre trop spécifique/intraduisible | ligne d'information « sans équivalent possible (aucune action) » | rien (information seulement) |

L'admin **coche/décoche** chaque ligne avant d'appliquer — rien n'est écrit sans
validation explicite.

### Application, redémarrage, auto-guérison

`POST /Plugins/LLMAI/GenreApply` re-valide côté serveur (cible dans le vocabulaire
sauf nouveaux genres, rejet des mappages identité type `Action → Action`), écrit dans
`GenreCleaner.xml` de façon **idempotente** (dedup par clé normalisée — appliquer deux
fois ne crée rien), enregistre chaque mappage appliqué dans
`PluginConfiguration.GenreAliasApplied` et déclenche `NotifyPendingRestart()` — la
bannière Emby « redémarrage requis ».

> ⚠️ **Ordre d'adoption** : les recommandations LLM_AI lisent `GenreCleaner.xml` **en
> direct** et utilisent aussitôt les mappages fraîchement écrits ; mais GenreCleaner,
> lui, a chargé sa config **au démarrage** — le redémarrage signalé par la bannière
> est requis pour que GenreCleaner lui-même adopte le fichier réécrit.

**Auto-guérison** — si le XML revient à une version antérieure (restauration,
ré-écriture depuis la page de config de GenreCleaner, qui sérialise sa copie mémoire),
`GenreCleanerMap.HealApplied` (au GET analyse et à chaque run de la tâche planifiée)
ré-écrit les mappages enregistrés dans `GenreAliasApplied` qui manquent ; les entrées
`new:true` restaurent **aussi** l'entrée `AllowedGenres` correspondante. Rien ne se
perd.

### Pourquoi des genres curatés améliorent les recommandations

Le bénéfice dépasse l'esthétique de la fiche — **toute la chaîne de recommandation
travaille sur des genres propres** :

1. **Profil de goût non fragmenté.** `BuildTasteProfile` agrège les genres des items
   joués par l'usager pour décrire ses goûts au LLM. Avec des genres bruts, « Comédie »
   éclate en `Sitcom`, `Talk`, `Variety`, `Dark comedy`, `Musical comedy`… : le profil
   compte quinze micro-genres d'un item chacun et le LLM ne voit aucune dominante.
   Avec le vocabulaire curaté, tous convergent vers « Comédie » — le profil révèle
   **ce que l'usager regarde vraiment**.
2. **Filtres qui filtre(nt) vraiment.** `GenreWhitelist` de LLM_AI (et tout filtre
   genre côté Emby) ne matche que si le genre brut est déjà le vôtre ; normalisés en
   amont, un seul terme de la whitelist couvre toutes ses variantes EPG.
3. **Prompt LLM plus net.** Les listes EPG injectées dans les prompts montrent des
   genres cohérents et peu nombreux — moins de bruit de token, moins de confusion
   (surtout pour un modèle local), de meilleures justifications.
4. **Surfaces Emby cohérentes.** Cartes `.strm` (genres du `.nfo`), badges, filtres
   par genre dans n'importe quel client : l'usager parcourt « Documentaire » et retrouve
   aussi bien `Nature` que `How-to` que `Consumer` — au lieu de trente étiquettes
   redondantes dispersées dans l'interface.
5. **La boucle se referme.** Mieux recommandé → mieux regardé → profil encore plus
   précis. Et quand un nouveau canal introduit des genres inconnus, l'analyse les
   détecte au prochain passage — la maintenance du vocabulaire devient un clic au lieu
   d'une session d'édition manuelle du XML.

---

## Classifications officielles (Classification Mapper)

**Classification Mapper** (plugin compagnon) réécrit les classifications
officielles (`OfficialRating`) de la **bibliothèque** vers un vocabulaire
canonique maintenu dans son UI (« CA-G », « CA-PG », « CA-14A », « CA-18A »,
« CA-R », « CA-A », « NR »…). Mais l'**EPG émet des classifications
brutes hétérogènes** (« PG-13 », « TV-14 », « 13+ », « 14A »…) : sans pont, les
classifications vues par le LLM viennent de **deux vocabulaires différents**, et
un filtre demandé « 13+ » raterait à la fois « PG-13 » (EPG) et « CA-14A »
(biblio réécrite). `ClassificationMap.cs` referme cet écart, en **miroir du
pont [GenreCleaner](#traduction-ia-des-genres-epg-genrecleaner)** (qui lui fait
la même chose pour les genres) :

- **Normalisation des deux côtés** — `ClassificationMap.Normalize` convertit
  chaque classification officielle vers sa valeur canonique Classification
  Mapper (« 13+ » → « CA-14A », « PG-13 » → « CA-14A »). Appliquée aux
  résultats **et au filtre** de l'action `find` de `get_emby_info` : une
  classification demandée dans n'importe quelle forme brute matche la
  bibliothèque **et** l'EPG, et le champ `classification` émis au LLM est
  toujours canonique.
- **Lecture paresseuse de `classification_mapper_config.json`** — le fichier
  que Classification Mapper dépose dans le dossier de configuration du
  **serveur** (`ConfigurationDirectoryPath`, ex. `/var/lib/emby/config` — pas
  le dossier des configurations de plugins). Rechargement dès que le fichier
  change (mtime, re-stat throttlé à 30 s) : les mappings édités dans l'UI de
  Classification Mapper sont suivis **sans redémarrage** d'Emby.
- **Index inverse brut → canonique** : le canonique est lui-même indexé (les
  items déjà réécrits par Classification Mapper ressortent inchangés). Le
  pliage de clé est trim + minuscules + suppression des espaces internes
  (« PG 13 » ≡ « PG-13 ») ; la casse canonique d'affichage du JSON est
  préservée dans la sortie (« CA-14A », pas « ca-14a ») — les classifications
  émises au LLM restent lisibles.
- **Neutre si Classification Mapper n'est pas installé** : fichier absent ou
  JSON illisible → table vide, chaque classification ressort simplement
  normalisée en casse (uppercase) — le comportement d'un serveur sans le
  plugin. Le lecteur ne lève jamais (fail-open).

Contrairement à la traduction IA des genres (qui **écrit** dans
`GenreCleaner.xml`), ce pont n'a **ni flag de config ni endpoint** : lecture
seule de la config de l'autre plugin, jamais une écriture.

---

## Chat LLM (admin)

Onglet **« 💬 Direct »** (chat en direct) de la page de configuration (v2.9.0 — la page
autonome « LLM_AI Chat » du menu Serveur a été supprimée ; le chat est embarqué dans
la config, hors du formulaire) : conversation multi-tours **plein cadre** avec
l'agent LLM — les mêmes outils que la tâche planifiée (`get_emby_info`,
`tmdb_lookup`, `web_search`, `new_releases`…, **pas** les actions de remédiation
d'audit), les serveurs/priorités du plugin. Le module JS (`chat.js`) est chargé en
lazy au premier affichage de l'onglet.

- **Endpoint :** `POST /Plugins/LLMAI/Chat`, corps
  `{Message, History:[{role,content}], Session}` — la page garde l'historique
  (historique propre à chaque visite de page), les rôles autres que
  user/assistant sont filtrés, le system prompt (doc outils + directives) est construit
  serveur-side. `Session` : identifiant de la mémoire de conversation (retourné par la
  première réponse puis rejoué ; vide = nouvelle conversation).
- **Gating :** v2.9.0, plus de flag `ChatEnabled`. **Admin uniquement** — la page de
  config elle-même est admin-only (dashboard Emby), et l'endpoint re-vérifie
  `Policy.IsAdministrator` : il expose l'introspection de la bibliothèque et de l'EPG.
- Usage : explorer la bibliothèque en langage naturel, préparer/évaluer une soirée,
  questionner l'agent sur ce qu'il peut recommander — sans consommer un run complet.

### Liens profonds vers les fiches Emby (v1.13.9.12)

Quand une réponse cite un item (film, série, épisode, enregistrement, programme EPG)
dont un outil a fourni l'identifiant, le titre est rendu **cliquable vers sa fiche
Emby**, ouverte dans un nouvel onglet — de là, mettre en favori ou enregistrer selon
le cas.

- **Côté serveur** : un bloc `### LIENS PROFONDS EMBY` est injecté dans le workflow du
  chat (`LlmRunner.cs`) avec le gabarit exact `[Titre](/web/index.html#!/item?id=ID&serverId=…)`
  (`&asSeries=true` pour la vue groupée des séries). Le `serverId` est obtenu une
  seule fois via `GetPublicSystemInfo` et mis en cache (bloc omis, fail-open, si
  indisponible). Règle explicite : sans id connu, le titre est cité **sans** lien —
  jamais d'id inventé. Depuis la v2.6.9, le gabarit interdit aussi explicitement tout
  préfixe d'hôte (le lien est **relatif**) et un **filet serveur** (`NormalizeDeepLinks`)
  réécrit dans la réponse finale tout lien fiche vers la forme canonique relative avec le
  vrai `serverId` — les petits modèles « absolutisent » parfois le gabarit avec un hôte
  inventé (vécu en production : `emby.example.com`), ce qui casse le lien et fait
  disparaître le bouton de projection de l'app compagnon.
- **Côté page** (`chat.js`, `inline()`) : rendu des liens Markdown avec deux
  garde-fous — **même origine uniquement** (l'URL doit commencer par `/` ; tout lien
  absolu proposé par le LLM reste du texte brut, pas de redirection contrôlée par le
  modèle) et `target="_blank" rel="noopener noreferrer"`.
- Les projections des outils émettent déjà un `id` partout — bibliothèque
  (`i.InternalId.ToString()`) comme EPG (`p.Id` des DTO de `GetPrograms`, la même
  forme que les liens `EpgLink` des NFO .strm) ; aucune modification de
  `GetEmbyInfoTool.cs`.

### Mémoire de conversation

Opt-in `ChatMemoryEnabled` (défaut off) — reprendre le dernier chat et raffiner les
goûts de l'usager :

- **Persistance** : chaque session est journalisée par usager dans
  `chat_memory.json` (5 sessions, 30 jours) — tours verbatim, total, résumé.
- **Condensation paresseuse** : la session précédente est résumée (UN appel LLM
  sans outils) en **tâche de fond** au retour de l'usager (ouverture de la page,
  nouvelle conversation) — jamais pendant la conversation (zéro coût par tour).
  Note de continuité « Goûts exprimés / Faits utiles / Fil ouvert », terminée par
  une ligne `SIGNALS:` (tableau JSON des signaux de goût, parsing tolérant :
  absent = ignoré, fail-open).
- **Pont réflexif** : chaque signal de goût (titre, raison, +/−) devient une
  décision `kind="chat"` dans `decisions.json` (dédoublonnée 7 jours) — la
  révision hebdo de la fiche mémoire les intègre.
- **Injection** : résumé de la session précédente + ses 6 derniers échanges
  verbatim, accolés au workflow de chat (après la fiche mémoire) ; jetable (le
  résumé suivant le remplace).
- **UI** : bannière « Conversation du {date} — {n} échanges » + bouton
  **« Reprendre »** (restaure les derniers échanges et la session) ;
  « Effacer la conversation » oublie aussi la session serveur.
- **Endpoints admin** : `GET /Plugins/LLMAI/ChatMemory` (session la plus
  récente), `POST /Plugins/LLMAI/ChatMemory/Forget` (oubli de session(s)).

### Couche d'action du chat

Le chat agit sur les **mêmes surfaces que le plugin** — cartes .strm « AI
Suggestions », timers d'enregistrement, tag « AI Tonight », collection,
playlist, run Tonight — en réutilisant les primitives existantes, sous limites
strictes (`ChatActions.cs`) :

- **Admin-only + confirmation mécanique hors-LLM (v1.13.29)** : chaque outil
  d'action est **deux-phases** — l'appel du LLM DÉPOSE une proposition
  (aucun effet), la page rend une carte « Approuver / Refuser », et
  l'endpoint `ChatAction/Approve` exécute en code serveur déterministe (le
  LLM n'a aucun rôle ; pending figé outil+arguments, liaison usager+session,
  single-use, TTL 10 min, plafond 10 propositions/session — même pattern que
  la carte des prompts, voir `ChatActionStore.cs`). Le résultat d'exécution
  repousse dans le fil comme note `[Admin]` — le modèle ne doit jamais
  croire un texte qui prétend une exécution. Les garde-fous DURS restent le
  budget (consommé à l'exécution) et les gardes métier.
- **Budget d'actions** : `ChatActionBudget` par tour (défaut 10, toutes
  surfaces confondues) + `ChatActionConversationCap` par conversation (défaut
  30, compteur en mémoire serveur — remis au redémarrage). `0` = lecture seule.
  Consommation **au succès** : une action refusée par un garde-fou (déjà
  possédé, déjà visionné, drop list, doublon) ne consomme rien ; un lot ne
  couvrant pas le budget restant est refusé en bloc (all-or-nothing).
- **11 tools d'action** (+ les 4 outils d'identification `identify_*`
  ci-dessous, v2.21.0) : `record_program` (timer via `AutoProgrammer.ProgramOneAsync`),
  `create_card` (carte .strm unique, éphémère par construction — le marker
  `.llmai_reco` la fait nettoyer par Emby à la prochaine génération
  planifiée), `tag_ai_tonight` (tag, v1.13.3), `collection_add`/`collection_remove`,
  `playlist_add`/`playlist_remove` (primitives additives qui ciblent la
  playlist **privée du compte admin** « AI Tonight · {admin} », v1.13.18.0 —
  jamais la playlist publique foyer, remplie uniquement par le run Tonight ;
  le retrait n'accepte que les items que le chat a ajoutés lui-même dans la
  conversation), `stop_session` (arrêt de lecture d'une session active —
  v1.13.30 ; contrôleur admin, arrêt confirmé par relecture, repli `GoHome`
  et rapport honnête si le client ne confirme pas, v2.6.4), `trigger_task` (déclenchement d'une tâche planifiée, tâches
  cachées exclues — v1.13.30), `send_message` (notification inbox ou toast
  OSD à un usager — v1.13.30) et `run_tonight_run`.
- **Remédiation et run : toujours proposables (v1.13.30)** — `stop_session`,
  `trigger_task`, `send_message` et `run_tonight_run` sont proposables en
  permanence : la carte « Approuver / Refuser » du chat remplace l'opt-in
  config (`ChatTonightRunEnabled` retiré ; l'audit garde son chemin direct
  derrière `AuditRemediationEnabled`, primitives partagées via
  `ServerRemediation`). Le clic admin est le consentement — la config ne
  gouverne que les chemins automatiques. Gate dure restante pour le run :
  `TonightEnabled` (module éteint = refus à l'exécution).
- **`run_tonight_run(directives?)`** :
  déclenche le run Tonight sur le chemin exact de la tâche planifiée et du
  login. Directives de session **éphémères** (≤ 500 caractères, valables pour
  ce run uniquement, jamais persistées) ; un seul run chat à la fois, 2 par
  conversation ; runId préfixé `c` (diagnostic) ; badge discret « générée via
  chat — directives : … » sur la page Recommandations (la métadonnée survit
  au cache par usager). Les résultats sont livrés par les surfaces habituelles
  (page, tag, collection, playlist selon la config).
- **Cartes enrichies de la remédiation (v1.13.30)** : `stop_session` affiche
  QUI regarde QUOI (nom d'usager + titre en cours) ; `trigger_task` résout la
  tâche au dépôt et affiche son NOM (un id halluciné est refusé avant le
  clic) ; `send_message` affiche le destinataire, le mode de livraison et le
  texte (tronqué). Un dépôt qui ne se résout pas (session terminée, usager
  introuvable) est refusé avant d'arriver à la carte.
- **Trace visuelle des actions** : chaque action réussie émet un libellé vers
  deux sorties (v1.13.1/v1.13.4) — (1) un **toast Emby** 🤖 vers toutes les
  sessions admin (visible sur les pages normales d'Emby, autre appareil… ; le
  client web ne le rend PAS sur la page de configuration, constat 2026-09-06),
  et (2) une **ligne discrète dans la page de chat** sous la réponse du LLM
  (« 🤖 1 item(s) tagué(s) « AI Tonight » » — champ `actions` de la réponse
  HTTP, non rejoué par l'historique). Succès seulement : rien pour les refus
  de garde-fous.
- **Hygiène playlist (v1.13.2)** : sur ce build Emby, `RemoveFromPlaylist`
  est inopérant (no-op interne / HTTP 500) et une série ajoutée est
  développée en TOUS ses épisodes. Les ajouts (tools chat compris) passent
  donc par une **normalisation en feuilles** (série/season → épisode *next
  up*, skip si tout vu) et le comptage honnête par re-listing (les items
  déjà présents ne consomment pas de budget). Le reset complet reste le
  destroy+recréate du run Tonight ; `playlist_remove` signale l'inopérance
  du retrait à l'usager.

### Identification de bibliothèque par le chat (v2.21.0)

Le chat admin peut auditer et corriger l'identification du serveur —
l'orchestration LLM, la preuve calculée côté serveur, l'approbation humaine
sur carte (`ChatIdentifyTools.cs`) :

- **Lecture** : `identify_list` liste les items à traiter — tags
  `llmai-needs-review`/`llmai-not-found`, orphelins sans id — et ceux à
  valider (identifiés natifs jamais audités, racines DVR en priorité).
  `identify_resolve` rejoue la **cascade complète** en dry-run observé
  (`PipelineTrace.CollectMode`) sur l'item demandé : candidat retenu avec son
  niveau/source de preuve, candidats rejetés avec leurs raisons, provenance de
  la vérité EPG (`recording_validate.json` ou `item.Overview`). Sans filtre
  orphelin : sert aussi à auditer ou corriger une fiche déjà posée. Plafond
  **10 résolutions par conversation**.
- **Preuve serveur, jamais LLM** : la preuve du candidat retenu (ids, affiche
  TMDB, niveau/source — « forte », « intermédiaire », « faible ») est capturée
  côté serveur lors du resolve (`ResolveCache` clé `itemId|tmdbId`,
  instantané figé) ; la carte n'affiche que ces preuves recalculées — le LLM
  ne peut ni inventer ni modifier une preuve. Un niveau faible (année seule,
  guess LLM) déclenche une bande d'avertissement sur la carte.
- **Deux phases** : `identify_propose` dépose une carte **posters côte à côte**
  (affiche actuelle/EPG de l'item vs affiche TMDB proposée), liens directs Emby
  + TMDB, extrait de synopsis, **diff exact avant/après** (ids, tag, verrous),
  indices non bloquants (comparaison durée fichier/fiche, synopsis muet, fiche
  croisée, porteurs/conflits en bibliothèque) et résumé des candidats écartés.
  Quand la preuve ne départage pas plusieurs candidats plausibles, le workflow
  enseigne au LLM de déposer **une carte par candidat** (plafond 3, un seul tour,
  du plus probable au moins probable — v2.23.2) : l'admin compare les affiches et
  approuve la bonne ; le serveur impose le plafond (3 par item) et retire les cartes
  sœurs dès qu'une est approuvée. `identify_resolve` accepte aussi des indices admin
  optionnels (`hint_imdb_id`, `hint_tmdb_id`, `hint_title`, `hint_year`) : la fiche
  est relue sur TMDB et présentée comme candidat « indice admin », jamais comme preuve.
  La carte est l'aperçu : le modèle la dépose dès qu'un candidat existe (même
  faible), sans demander la permission — rien ne s'exécute avant le clic. L'action
  `find` de `get_emby_info` expose `path` et `provider_ids` au chat admin pour
  départager des homonymes (enregistrement DVR vs bibliothèque, fichée vs vierge).
  À l'approbation : re-validation **anti-TOCTOU** (ids de fiche figés
  `tmdb`/`imdb`/`tvdb` dans la proposition — refus si l'item a changé
  entre-temps), consommation du budget, puis application en mode
  remplacement (nettoyage des anciens ids fautifs, `llmai-identified`,
  verrous, `llmai-cross-kind` si applicable). `identify_undo` dépose la carte
  de retrait inverse (ids provider, tags `llmai-*`, verrous ; restauration du
  synopsis EPG s'il vit encore au store).
- **Post-approbation (v2.21.1)** : après une approbation réussie (hors fiche
  croisée — Emby relirait le mauvais catalogue), la carte propose un bouton
  **« Actualiser les métadonnées (manquantes, sans images) »** : mise en file
  `IProviderManager.QueueRefresh` (`MetadataRefreshMode.FullRefresh` +
  `ReplaceAllMetadata=false`, images en `ValidationOnly` sans remplacement,
  récursif) qui complète casting, réalisateurs, studios, cotes… sans
  télécharger ni remplacer aucune image. Zéro LLM, hors budget d'action.

### Édition des prompts par le chat

Un cas d'usage de bout en bout : *« ajoute la règle X à ma directive films »* dit dans
le chat, approuvé sur la page — sans jamais ouvrir la page de configuration à la main.

- **Contextes d'édition (v1.13.8)** : une liste déroulante de la page chat sélectionne
  un mode parmi cinq (un par prompt éditable — Directives RAG, Tâche séries, Tâche
  films, Run « ce soir », Audit santé). À CHAQUE tour, le serveur réinjecte un bloc
  système portant le **guide d'édition** du mode (rôle du prompt, invariants à
  préserver), son **texte courant** relu de la config (règle read-modify-write — des
  règles de l'usager peuvent n'exister que dans sa config live) et la **langue cible**
  (résolue serveur : `ResponseLanguage`, sinon langue d'affichage Emby). Changer de
  mode n'exige jamais de réinitialiser la conversation ; au changement, la page envoie
  une note `[Admin]` automatique qui ancre le texte courant.
- **Tool `plugin_prompts` (two-phase, opt-in `ChatPromptsEnabled`)** : `list`/`get`
  lisent les cinq champs ; `set` ne fait que **proposer** — la proposition est
  sérialisée dans `chat_pending.json` (expiration 10 min, une par conversation) et la
  page affiche une **carte de diff** Approuver/Refuser. L'écriture n'a lieu qu'au clic
  « Approuver », en C# déterministe (endpoint `ChatPrompt/Approve` ; le refus passe par
  `ChatPrompt/Refuse`, qui n'écrit rien) : le LLM n'a
  AUCUN chemin d'écriture direct, l'approbation n'est pas contournable par prompt.
  Garde-fous : liste blanche des champs, plafond 8000 caractères, **validation
  croisée champ ↔ mode** (un set ne peut viser que le prompt du mode actif) et
  **avertissement de divergence** (recouvrement lexical < 25 % avec le texte courant
  → bandeau sur la carte).
- **Le bloc ```text comme canal de livraison (v1.13.9.11)** : toute révision proposée
  se termine par le texte COMPLET du prompt révisé dans un bloc clôturé ```text — le
  seul canal par lequel le texte parvient à l'interface, qui active le bouton de
  sauvegarde 💾 (message autoporteur : le clic vise SON bloc). La confirmation porte
  sur l'exécution du bloc déjà livré (carte de diff), jamais sur sa production — le
  modèle ne doit jamais demander « voulez-vous que je prépare le texte ? » avant de
  livrer. Les règles sont injectées à chaque tour (`CommonRules`) ET portées par la
  description du tool.
- **Filet structurel** : en mode d'édition, une réponse sans aucune clôture et qui se
  termine par une question (pattern de déférence, vécu gemma4:26b) déclenche côté
  serveur UN nudge automatique (« livrez maintenant le texte complet en bloc
  ```text ») — seule la réponse corrigée part à la page. Un seul par tour, réponse
  d'origine rendue en cas d'échec ; un bouton de secours au niveau du tour reste
  disponible.
- **Après approbation** : le LLM rappelle de recharger la page de configuration — un
  enregistrement ultérieur de la page avec des valeurs affichées périmées écraserait
  la modification.

---

## Mémoire réflexive

**Opt-in, expérimental** — le LLM observe ses propres résultats et tient à jour sa
stratégie. Cycle complet : **données → réflexion → réinjection**.

### Les stores (Phase A/B, `DecisionStore` / `PlaybackWatcher` / `EpgSnapshotStore`)

Tous fichiers JSON dans le répertoire de configuration du plugin, opt-in, plafonnés,
rétention bornée, fail-open (fichier absent/corrompu → vide, jamais d'exception) :

| Fichier | Contenu | Rétention |
|---|---|---|
| `decisions.json` | Chaque reco émise (Tonight / enregistrement / rejet « Oublier » / **signal de goût du chat**) avec sa **raison LLM**, sa priorité, et la **version de fiche en vigueur** (`mv` — clé de la calibration) | 30 j |
| `run_pool.json` | Le « menu » de candidats soumis à chaque run (EPG capté par `get_emby_info`, réserve bibliothèque, enregistrements non visionnés) — distingue une **mauvaise reco** d'une **erreur de classement** | 30 j |
| `playback.json` | Chaque lecture terminée : item, usager, durée réelle, **fraction lue**, source (bibliothèque/.strm/direct), chaîne, client, appareil, **titre + nom de série figés au moment de la lecture** (v2.7.2 — un enregistrement DVR est souvent déplacé ou supprimé avant l'analyse hebdo ; l'id seul devient non joignable) ; **profil enrichi v2.14.0** : genres + classification normalisés, année, type, position dans la série (id/saison/épisode), début de lecture, méthode, langues, ids de session — tous figés | 30 j |
| `epg_snapshot.json` | Métadonnées EPG **figées** à l'émission au LLM / la création de timer (titre, synopsis, chaîne, **durée de diffusion** — dénominateur du % du direct, genres normalisés) | 90 j |

Catégorisation comportementale dérivée : **rejet immédiat** < 5 %, **abandon**
5–50 %, **partiel** 50–80 %, **validé** > 80 % (le % du direct = durée lue ÷ durée
de diffusion du snapshot, joint par chaîne + fenêtre de diffusion).

**Corrélation reco → visionnage, en cascade** (v2.7.2) : id d'item → fenêtre du
direct → **titre/série** figé dans la télémétrie. Un foyer consomme une reco
live/à-enregistrer par son **enregistrement** — un item distinct du programme
EPG pointé, souvent déplacé entre-temps ; la jointure titre/série est la seule
qui rattrape ce chemin dominant. L'**activation d'une carte `.strm`** (clic →
programmation) est un signal positif distinct, jamais une « vue sans reco ».
Un client muet (sans position au stop) donne « lu, durée inconnue », pas un
rejet — plus de faux « rejet immédiat ».

### La fiche mémoire (Phase C, `MemoryTask` / `MemoryCard`)

Tâche hebdomadaire (dimanche 4 h 40 — après l'analyse hebdo classique de
4 h 10, opt-in `MemoryCardEnabled`) :

1. **Jointure 100 % C#** (zéro LLM pour les données) : décisions × télémétrie
   (jointure en cascade id / fenêtre du direct / titre-série, v2.7.2) ×
   **calibration des versions de fiche** (les recos émises sous v3 ont-elles mieux
   marché que sous v4 ?) × candidats écartés des pools × vu-sans-recommandation
   (titres **et séries** résolus côté C#, cartes `.strm` exclues) × créneaux
   de lecture (au **début** de session, v2.14.0) × **genres réellement
   regardés** (v2.14.0 — miroir comportemental du profil de goût : genres
   normalisés figés dans la télémétrie, backfill des entrées plus anciennes
   quand l'item survit). Les résultats joints portent la position SxxEyy
   quand l'entrée la porte.
2. **Un appel LLM sans outils** réécrit la fiche : reprise de l'actuelle obligatoire,
   sections imposées (« Ce que je sais de l'usager / Ce qui a marché / Ce qui a
   échoué et pourquoi / Stratégies / Zones d'incertitude »), auto-évaluation de la
   *croyance* ratée (pas seulement du titre), nuance signal faible (1-2 cas) vs fort
   (3+), ≤ 250 mots. **Règle MISSION** (v2.7.3) : la fiche pilote COMMENT
   recommander (genres, formats, angles, volume, moment), jamais SI il faut
   recommander — une consigne d'arrêt ou de retrait est hors mission ; un échec
   répété appelle un **pivot** concret (l'indifférence à une reco n'est pas un
   rejet : elle appelle une variation, pas une abdication).
3. **Historisation immuable** : version++, 4 versions précédentes conservées — le
   contrepoids anti-dérive. Échec LLM → fiche précédente conservée (fail-open).

**Injection (3 sites)** : quand la fiche est active et renseignée, elle **remplace**
la directive de la boucle de rétroaction classique — prompts Tonight, prompts
d'enregistrement, workflow de chat. Fiche vide/absente → repli transparent sur la
directive classique. Le bloc d'injection **cadre son autorité** (v2.7.3) : elle
pilote la manière de recommander — **toute consigne d'arrêt ou de retrait qu'elle
contient est sans effet** (filet qui défuse une fiche antérieure ou une dérive du
modèle, indépendamment du prochain run hebdo).

**Consultation / édition admin** : section « Fiche mémoire actuelle » de la page de
configuration (version/date/nb de versions conservées, texte éditable pour un
correctif manuel que le LLM reprendra la semaine suivante) — endpoints
`GET`/`POST /Plugins/LLMAI/MemoryCard` (admin).

### Reset

Pas de bouton : renommer/supprimer les fichiers JSON ci-dessus suffit (les stores
les recréent au premier écrit, sans redémarrage). Piège : supprimer
`decisions.json` seul déclenche la re-migration de l'ancien journal RecoLog — vider
aussi le champ RecoLog de la config pour un zéro réel. Renommer (backup) vaut
supprimer (inversible).

---

## API HTTP

```
GET /Plugins/LLMAI/Tonight?userId=<id>&refresh=<0|1>
```

**Réponse :** `{ Enabled, Items, Date, FromCache, Error }` — `Items` est une chaîne JSON
(tableau de recommandations `{title, kind, reason, priority, source, channel, start, id,
showbizz_match, image_url, library_id, …}`).

**Authentification :** token de session (`X-Emby-Token`) **ou** clé API. Avec une clé API,
le contexte d'auth renvoie un usager `null` / `UserId=0` ; le plugin résout alors l'usager
via le paramètre `userId`, à défaut par le **premier usager** (usage domestique / clé API).
Un usager normal ne peut pas consulter l'historique d'un autre : `userId` est vérifié
contre l'usager authentifié (sauf admin).

**Test :**
```bash
curl -H "X-Emby-Token: <token>" \
  "http://localhost:8096/emby/Plugins/LLMAI/Tonight?userId=<id>&refresh=1"
```

```
GET /Plugins/LLMAI/Activate?programId=<id>&kind=<series|movie>&t=<StrmSecret>
```

**Activation d'une carte `.strm`** : appelé par le lecteur média à la lecture d'une
carte de la bibliothèque `.strm`. Crée l'enregistrement (`AutoProgrammer.ProgramOneAsync`,
dedup par `programId`) puis stream `recording_activated.mp4` (8 s, 1280×720). Supporte le
`Range` (206 + `Content-Range`).

**Authentification :** **aucune** (DTO `[Unauthenticated]`) — les lecteurs / `ffprobe`
n'ont pas de token Emby. L'unique garde est le jeton **`StrmSecret`** (`t=`),
auto-généré et comparé en temps constant. Un `t` invalide → 403.

**Test :**
```bash
curl "http://localhost:8096/emby/Plugins/LLMAI/Activate?programId=<id>&kind=movie&t=<StrmSecret>" -o clip.mp4
```

```
GET /Plugins/LLMAI/Audit?focus=<texte optionnel>
GET /Plugins/LLMAI/Audit?Last=true
```

**Audit santé à la demande** : lance un run agent dédié (outil `system_audit`) et
renvoie un **rapport Markdown** de santé du serveur. Voir [Audit santé](#audit-santé).
`?Last=true` : lecture seule du **dernier rapport réussi persisté**, sans exécuter
d'audit (zéro LLM) — c'est l'appel du chargement de la page de config.

**Réponse :** `{ Enabled, Report, Date, Error, LastReport, LastGeneratedAt, LastMode }` —
`Report` est le rapport Markdown brut (rendu côté config.js via un mini-convertisseur
Markdown→HTML sûr) ; les champs `Last*` portent le dernier rapport persisté (`Last=true`
ou run réussi). `Enabled=false` si `AuditEnabled` est off ; `Error="Réservé aux
administrateurs."` si l'appelant n'est pas admin.

**Paramètre `focus` :** orientation libre de l'audit (un domaine à inspecter, ou une
demande explicite de remédiation). Appendé au template `AuditPrompt`. Laisser vide pour
un audit complet.

**Authentification :** **admin uniquement**. Résolution de l'usager via le token de
session (`X-Emby-Token`) ou la clé API, puis vérification `Policy.IsAdministrator`. Un
non-admin reçoit `Error` (pas de run LLM).

**Test :**
```bash
curl -H "X-Emby-Token: <token-admin>" \
  "http://localhost:8096/emby/Plugins/LLMAI/Audit?focus=transcoding"
```

```
GET /Plugins/LLMAI/SecurityMetrics
```

**Relevé de sécurité (admin, lecture seule, zéro LLM)** : compteurs d'activité et
fenêtre des derniers événements de sécurité du plugin (`SecurityMonitor`) — SSRF
bloqués, appels d'outils malformés/inconnus, échecs serveur, tours de chat refusés,
actions déposées/approuvées/refusées. Volatile (en mémoire, reset au restart) ; la
trace durable est le journal Emby (`LLM_AI[SEC]`). Voir [Monitoring de
sécurité](#monitoring-de-sécurité-détection).

**Test :**
```bash
curl -H "X-Emby-Token: <token-admin>" \
  "http://localhost:8096/emby/Plugins/LLMAI/SecurityMetrics"
```

```
GET /Plugins/LLMAI/Recos
```

**Recommandations pour la page usager** : dernières recommandations de la tâche
planifiée (payload JSON brut + date du run). Route créée pour les **usagers
non-admin** — la page `recommendations.js` lisait auparavant la config plugin via
l'endpoint hôte `/Plugins/{id}/Configuration` (réservé ManageServer → 403).

**Réponse :** `{ Items, Date, Error }` — `Items` est la chaîne JSON des recommandations
(même forme que le champ `Recommendations` de la config).

**Authentification :** tout usager authentifié (token de session ou clé API). La route
ne sert **que** `Recommendations`/`RecommendationsDate` — jamais la config complète
(clés API, prompts, chemins).

```
POST /Plugins/LLMAI/Forget        corps : {"Title":"..."}
```

**Bouton « Oublier » serveur-side** : ajoute le titre à la drop list persistante
`DroppedTitles` (via `SaveConfiguration`). Était fait côté page par un round-trip
config admin, donc 403 pour un non-admin.

**Réponse :** `{ Added, Error }` — `Added=false` si déjà présent (idempotent).

**Authentification :** tout usager authentifié.

```
POST /Plugins/LLMAI/Chat          corps : {Message, History:[{role,content}], Session}
```

**Chat LLM admin** : un tour de conversation avec l'agent (tous les outils, serveurs/
priorités du plugin). `History` est renvoyé par la page, filtré aux rôles user/assistant ;
`Session` (optionnel) active la mémoire de conversation — l'identifiant est retourné
dans chaque réponse et rejoué par la page. Voir
[Chat LLM (admin)](#chat-llm-admin) et [Mémoire de conversation](#mémoire-de-conversation).

**Réponse :** `{ Reply, Enabled, Error, Session }`.

**Authentification :** admin uniquement.

```
GET  /Plugins/LLMAI/MemoryCard
POST /Plugins/LLMAI/MemoryCard    corps : {"Text":"..."}
```

**Fiche mémoire réflexive** (admin) : `GET` renvoie `{Version, Updated, Text,
HistoryCount, Error}` (fiche actuelle + nombre de versions conservées) ; `POST`
enregistre un correctif manuel du texte (version et historique inchangés — le LLM
reprendra ce texte à la prochaine révision hebdo). Voir [Mémoire réflexive](#mémoire-réflexive).

**Réponse :** `{Version, Updated, Text, HistoryCount, Error}`.

**Authentification :** admin uniquement.

**Test :**
```bash
curl -H "X-Emby-Token: VOTRE_CLE_API" \
  "http://localhost:8096/emby/Plugins/LLMAI/MemoryCard"
```

```
GET  /Plugins/LLMAI/ChatMemory
POST /Plugins/LLMAI/ChatMemory/Forget    corps : {"Session":"c..."} (optionnel)
```

**Mémoire de conversation** (admin) : `GET` déclenche la condensation paresseuse des
sessions passées (tâche de fond) et renvoie `{Current:{Id, Date, Turns, HasSummary,
Summary, Last:[{role,content}]}, Enabled, Error}` — la session la plus récente avec
des tours (utilisée par la bannière « Reprendre » de la page chat). `POST …/Forget`
supprime la session indiquée (sans `Session` : toutes les sessions de l'admin courant).

**Réponse Forget :** `{Forgotten, Error}`.

**Authentification :** admin uniquement.

**Test :**
```bash
curl -H "X-Emby-Token: VOTRE_CLE_API" \
  "http://localhost:8096/emby/Plugins/LLMAI/ChatMemory"
```

```
GET /Plugins/LLMAI/GenreProposals
```

**Analyse des genres EPG** (admin) : collecte les genres des programmes **à venir**
non couverts par GenreCleaner (par section films/séries) et retourne les propositions
LLM à trois niveaux (cibles existantes / nouveaux genres suggérés / orphelins).
Aucune écriture à ce stade. Voir
[Traduction IA des genres](#traduction-ia-des-genres-epg-genrecleaner).

**Réponse :** `{ Proposals:[{Genre, Movies, Series, New, InMovies, InSeries}],
UnmappedMovies, UnmappedSeries, Orphans:[], Message, Error }`.

```
POST /Plugins/LLMAI/GenreApply    corps : {Mappings:[{Name, Value, Section, NewGenre}]}
```

**Écriture des mappages validés** (admin) : re-validation serveur (vocabulaire, rejet
des mappages identité), écriture idempotente dans `GenreCleaner.xml` (AllowedGenres +
GenreMappings), enregistrement dans `GenreAliasApplied` (auto-guérison),
`NotifyPendingRestart`.

**Réponse :** `{ Applied, RestartRequired, Error }`.

**Authentification :** admin uniquement (GenreProposals et GenreApply).

```
GET /Plugins/LLMAI/Update
```

**Vérification de mise à jour** : compare le tag de la dernière release GitHub du
plugin (`reneboulard/LLM_AI`, workflow `release.yml`) à la version d'assembly
installée. **Lecture seule** — aucun téléchargement ni installation ; la page de config
affiche un bandeau avec le lien de la release. Cache 1 h sous verrou (limite API
GitHub) ; `?Force=1` pour bypasser (debug).

**Réponse :** `{ Current, Latest, Available, ReleaseUrl, ZipUrl, CheckedAt, Error }`.
Erreur réseau → `Error` (pas de bannière, pas de bruit).

**Test :**
```bash
curl -H "X-Emby-Token: <token>" \
  "http://localhost:8096/emby/Plugins/LLMAI/Update?Force=1"
```

```
GET /Plugins/LLMAI/I18n[?base=1][?missing=1&lang=<clé>]
```

**i18n** (v1.16.0) : sans drapeau — tranches de l'overlay communautaire pour
les langues valides (`{ fr: {…}, es: {…} }`, fail-open `{}`) **;** `?base=1` —
la base EN native à chaud (`{ web: …, server: …, ext: … }`) **;**
`?missing=1&lang=es` — les clés EN sans valeur es dans l'overlay, en forme
RAW collable. Forme canonique des drapeaux : `?base=1` (paramètre nu non
lié — toujours `=1`).

**Réponse :** objet JSON par famille et par langue.

**Authentification :** standard (token de session ou clé API — libellés UI
seuls, aucun secret).

```
GET /Plugins/LLMAI/I18nExt?Token=<secret>
```

**i18n de l'app compagnon** (v1.16.0 ; blindage v1.17.1.4) : la tranche
`ext` de la langue résolue côté plugin (`ext.*` chrome + `srv.*` messages
Python) + méta `_lang`. Famille servie **overlay-seul** (aucun repli natif
autrement) : le pivot natif EN complète **par clé** pour toute langue
≠ fr — une fresh install à culture d'affichage EN rend son chat externe
en anglais sans fichier, et la section « en » du fichier devient
optionnelle ; le repli fr reste le FR embarqué de l'app (décision
v1.16.0). Gate dédiée (loopback sans XFF + secret, [Unauthenticated] —
l'app n'a pas de token Emby), `Cache-Control: no-store`. Échec/gate →
`{ "Error": … }` sans `_lang` (l'app replie en FR).

**Réponse :** `{ "<clé>": "<texte>", …, "_lang": "es" }`.

**Authentification :** secret partagé du chat externe (param `Token`), appel
loopback uniquement.

---

## i18n (FR / EN)

**Côté navigateur** (`i18n.js`) : dictionnaire `STRINGS { fr, en }`, fonction
`t(key, …args)`. Chargé via `require([ApiClient.getUrl("web/ConfigurationPage",
{name:"LLMAII18n"})])`. Toutes les étiquettes visibles (sections, boutons, champs de
config, messages d'erreur/vide/loading) passent par `t(...)`. Pour ajouter une langue,
ajouter une branche dans `STRINGS` et un sélecteur de langue côté page.

**Côté serveur** (`I18n.cs`) : dictionnaires inline FR/EN (`s_res`) + résolution de langue.
**Deux buckets** distincts :

- **métadonnées** (`ResolveMetaLangKey`) — `<plot>` du `.nfo`, synopsis TMDB, prose LLM :
  précédence `ResponseLanguage` → langue d'affichage Emby → legacy `TmdbLanguage` →
  anglais ;
- **interface** (`ResolveDisplayLangKey`) — nom/description des tâches planifiées,
  chaînes affichées du chat admin (libellés des cartes de diff et d'action, détails
  d'exécution, toasts), messages d'erreur des endpoints des pages (v1.15.0.2) et
  fenêtre d'audit santé : jalons du run détaché (« Step n/7 » des doses, assemblage)
  et messages d'échec (v1.15.0.5) : langue d'affichage Emby (`UICulture`), repli
  anglais.

Helpers `ToTmdbLang` (clé 2 lettres → code TMDB `fr-FR`/`en-US`…) et `ToLangName` (→ nom
humain pour la cible de traduction LLM). Extensible par la donnée : ajouter une entrée
`I18n.s_res` (les langues sans dictionnaire retombent sur l'anglais pour les courts
libellés ; le synopsis TMDB et la prose LLM restent dans la langue de l'usager via la
cascade TMDB + traduction LLM en dernier recours).

---

## Langues d'interface communautaires

Un **fichier overlay** `LLM_AI_i18n.json`, déposé dans le dossier de
configuration du plugin (le même que `LLM_AI.xml`), ajoute des **langues
d'interface** à toutes les surfaces — sans recompiler, sans redémarrer : le
chargeur relit le fichier dès que son contenu change.

Trois familles (sections facultatives par langue — une langue peut n'en
porter qu'une) :

- **`web`** — les pages du plugin (configuration, recommandations…) ;
- **`server`** — les chaînes C# du serveur : tâches planifiées, chat admin,
  erreurs des endpoints, fenêtre d'audit, réponses localisées du chat
  externe ;
- **`ext`** — l'**app compagnon** du chat externe ([`chat-external/`](../chat-external/)) :
  chrome de sa page (`ext.*`) et messages de son serveur Python (`srv.*`).

```json
{
  "es": {
    "web":    { "…": "…clés natives EN → traductions es…" },
    "server": { "err.chatext.user": "Usuario no autorizado para el chat externo." },
    "ext":    { "ext.title": "🤖 Chat de Emby",
                "ext.hello": "¡Hola {0}! …",
                "srv.err.badrequest": "Solicitud no válida." }
  }
}
```

**Règles** :

- Les noms de clés sont toujours les libellés **EN natifs** (source de
  vérité) ; sections **facultatives**.
- **Validation par clé** au chargement : le multiset des placeholders
  `{0}…{n}` — et des balises HTML pour `web`/`server` — doit être
  **identique** au natif EN ; `ext` = texte brut, règles `{n}` seules.
  Une clé invalide ou inconnue est **sautée** avec une ligne de log — le
  reste de la langue reste servi ; une langue sans aucune clé valide n'est
  pas rattachée.
- **Repli par clé** : une clé absente ou sautée retombe sur le natif
  (EN — ou français embarqué pour la page de l'app) ; jamais de texte
  manquant, jamais un fichier entier refusé pour une clé fautive.
- **Patches `fr`/`en` acceptés** : une section fr ou en **remplace** les
  natives clés par clé (ajustements locaux).

**Résolution de langue** : la **langue d'affichage du serveur Emby**
(tableau de bord → Général) pilote l'ensemble — basculer la langue du
tableau de bord bascule les pages, les chaînes serveur **et** l'app
compagnon en un seul rechargement (l'app résout la langue **côté plugin** ;
le navigateur ne pilote que la voix 🎤).

**Endpoints pour le traducteur** (authentification standard) :

- `GET /Plugins/LLMAI/I18n?base=1` — la **base EN native complète** à chaud
  (web + server + ext) : point de départ d'une langue ;
- `GET /Plugins/LLMAI/I18n?missing=1&lang=es` — le **diff des clés restant à
  traduire** une fois votre overlay posé (sortie RAW, collable telle
  quelle) ; sert aussi aux **nouveautés** : les clés ajoutées par une
  nouvelle version du plugin ne sont pas dans votre overlay — le diff les
  liste ;
- `GET /Plugins/LLMAI/I18n` — les tranches réellement servies (natives +
  vos patches) ;
- `GET /Plugins/LLMAI/I18nExt?Token=<secret chat externe>` — la tranche
  `ext` de la langue résolue, servie à l'app compagnon (overlay-seul +
  complément natif EN par clé pour une langue ≠ fr — v1.17.1.4 ;
  gate loopback + secret — utile surtout au débogage).

**Traduction assistée par LLM** : donnez la base EN (`?base=1`) à votre LLM
par **blocs** (une famille ou un sous-domaine à la fois — moins d'oublis),
avec la consigne : conserver à l'identique les `{0}…{n}` et les balises HTML
de chaque valeur, sortir un JSON pur. Recette de contrôle : `?missing=1` pour
la couverture, recharger une page et lire le journal du chargement (clés
sautées listées).

**Atelier de langues (v1.17.0 — panneau, admin)** : le panneau
**« Langues d'interface »** de la configuration du plugin génère ou complète
une langue d'un clic. Renseignez un code de langue libre (`es`, `pt-BR`…),
choisissez le mode — **Générer** (toutes les clés) / **Compléter**
(manquantes + clés sautées, le mode par défaut) / **Re-traduire les clés
sautées** (garde de péremption) — et **Lancez** : la couverture par famille
est affichée en direct (endpoints ci-dessus), la campagne tourne **en tâche
de fond** (survit à la fermeture de l'onglet ; reprise du fil et progression
au rechargement de la page), traduisant par **doses famille-atomiques**
(≤ 50 clés) servies au LLM avec les **paires EN+FR en contexte**, le
**glossaire officiel Emby** (`dashboard-ui/strings/<lang>.json` du serveur
quand il existe, sinon résolu par réflexion), chaque clé passe une
**batterie mécanique de validation** (v2.0.0) : placeholders `{n}`, balises
HTML (`ext` = texte brut), **emojis** (même symbole et même nombre que la
native — 🤖 ne devient jamais 😀), **bords** (parité des espaces
initial/final de la native), **étiquettes de données** (« AI Tonight »,
« AI Delete », « AI Suggestions », `llmai-*` — recopie exacte ; la dose
porte l'inventaire quand la clé en porte), **entités HTML littérales**
(`&lt;movie&gt;` — inventaire préventif, jamais dés-échappées) et
détection des copies identiques-EN ; les clés refusées bénéficient d'une
**réparation ciblée** (raison réelle, clé par clé). Une dose rendue
imparsable par un serveur est **re-tentée sur les serveurs suivants** ;
seul le nombre d'**appels LLM réels** est affiché. Fin de campagne : **écriture atomique**
tmp+move + `.bak` (n'écrit que si ≥ 1 clé acceptée — les autres langues du
fichier sont conservées) et **rapport final** (acceptées / refusées /
suspects identiques-EN). La **revue humaine** des valeurs générées se fait
ensuite dans le **chat admin** (`i18n_get` / `i18n_set_key`) : la correction
se dépose sur une carte Avant/Après « Approuver / Refuser » — l'écriture
n'a lieu qu'au clic de l'admin, les gates structurelles étant re-courues à
l'approbation — et quand la clé porte des éléments structurels (balises
HTML, `{n}`, sauts de ligne), `i18n_get` sert au modèle un **contrat
explicite** (v1.17.1) : inventaire exact des éléments immuables + directive
de recopie, pour que balises et placeholders survivent à la traduction.
Comme toujours :
l'Atelier ne touche qu'aux libellés d'interface du plugin — aucun média,
aucune donnée de bibliothèque ne sont modifiés.

**Terminologie officielle (v2.0.0)** : les langues générées suivent le
terme officiel de **leur propre langue** — l'interface Emby ne dit jamais
« plugin » (fr « extension », es « complemento »…) ; la liste des mots
recopiés verbatim n'exclut que les vraies marques (`LLM_AI`, Emby, TMDB…)
et les données (`llmai-*`). Le glossaire officiel du serveur sert d'ancre.

**Péremption** : si le natif EN d'une clé évolue dans une version future,
une valeur devenue incohérente (placeholders divergents) est sautée à la
validation → la clé retombe au natif EN le temps d'une re-traduction ; la
ligne de log du chargement liste les clés en cause.

**App compagnon** (détails) : au chargement sa page fetch `/api/i18n.js`
(wrap `window.LLMAI_EXT_I18N`, `no-store`, micro-cache 30 s côté app) ;
plugin injoignable ou langue absente → repli français par clé, l'app reste
utilisable.

---

## Gestion bibliothèque (évaluation IA des suppressions)

Nouvel onglet **« Bibliothèque »** (gestion de la bibliothèque) de la page de configuration
(admin-only). Le LLM évalue la bibliothèque et **classe chaque candidat en
trois sections** — ❌ à supprimer, ⚠️ peut être supprimé, ✅ à conserver —
affichées sous forme de cartes groupées par section, chacune introduite par un
**en-tête à la `emby-delete.sh`** (« 1. À SUPPRIMER — N item(s) · X Go » — le
total Go donne le gain de place réel du verdict), avec **« 🗑️ Effacer /
✔️ Conserver »**.

- **Deux runs indépendants** (mêmes prompts séparés que la tâche EPG :
  `LibReviewTask` = « planification | prompt FILMS », `LibReviewTaskSeries` =
  prompt SÉRIES) : films (vus + jamais vus anciens) d'un côté, séries
  partiellement vues de l'autre — deux contextes LLM séparés. Le contrat du
  LLM est un tableau `[{id, section, reason}]` (id = InternalId, une entrée
  PAR candidat — pas d'échappatoire « vide si rien ne se justifie », c'est ce
  qui fiabilise les petits modèles locaux) ; le serveur valide chaque id
  contre le pool envoyé (hors pool = hallucination écartée et loguée). Le run
  est **sans aucun outil** : la liste des candidats est complète dans le
  message, un seul format de sortie à respecter.
- **Profil de goûts** (v2.11.0, étendu v2.13.0) : historique de visionnage +
  favoris injectés au prompt pour des justifications motivées (« sans lien
  avec les goûts constatés »). L'usager du profil est **désignable** (champ
  « Usager du profil de goûts », même mécanique que l'usager « AI Tonight » —
  nom exact, casse tolérée ; vide = premier administrateur) et le profil
  couvre films **et** séries — le profil séries reprend `emby-delete-series.sh` :
  épisodes vus groupés par série (« série (année) [genres] — N épisode(s)
  vu(s) ») + séries favorites. Portée **strictement** le profil : les pools de
  candidats restent calculés sur la bibliothèque entière (union des vus de
  tous les usagers).
- **Médiathèques exclues** (v2.16.2) : le sélecteur « Médiathèques évaluées » de
  l'onglet permet de cocher les médiathèques à exclure de l'évaluation — une
  médiathèque cochée ne fournit aucun candidat (ni film ni série), c'est un
  « Conserver » à l'échelle de la médiathèque, valable aussi pour tout média
  ajouté à l'avenir. Trois exclusions sont **automatiques et non décochables**,
  recalculées à chaque run : les médiathèques dont le type de contenu n'est pas
  vidéo (musique, livres, jeux, photos, collections, listes de lecture…), la
  bibliothèque de cartes `.strm` du plugin, et toute médiathèque dont une racine
  disque tombe sous une racine DVR des enregistrements. Si la liste des
  médiathèques est illisible ou si la bibliothèque `.strm` activée est
  introuvable, le run est **annulé avec une erreur explicite** (fail-closed) :
  jamais d'évaluation sans les exclusions de sécurité.
- **Lancement** : bouton « Lancer l'évaluation » (consigne libre facultative)
  ou tâche planifiée « Gestion bibliothèque » (désactivée par défaut ;
  planification en tête du champ `LibReviewTask`, ex. « 10 5 * * 0 » —
  crontab restreint, 0=dimanche).
  Le run est **détaché** (quitter la page ne l'annule pas), résultat persisté
  dans `libreview_report.json`.
- **Validation à l'affichage** : à chaque lecture, le serveur re-résout chaque
  id — un média déjà supprimé (via Emby, votre routine matinale, ou le bouton)
  ou marqué « Conserver » (`LibReviewKeptIds`, exclu aussi des prochains runs)
  **ne réapparaît jamais** dans la liste.
- **Le plugin ne supprime JAMAIS lui-même.** « 🗑️ Effacer » appelle
  `POST /Plugins/LLMAI/LibReviewDelete` (admin, re-vérifie l'id au moment du
  POST) qui délègue à Emby (`DeleteItem(DeleteFileLocation=true)` — pour une
  série, Emby emporte tous ses épisodes, comme votre script
  `emby-delete-series.sh`). « ✔️ Conserver » appelle
  `POST /Plugins/LLMAI/LibReviewKeep` et inscrit l'id dans la liste
  « à ne plus proposer ».
- L'étiquette **« AI Delete » reste réservée à la passe disque** (pression
  disque des enregistrements, `RecordingTaggingEnabled`) — aucune interférence
  entre les deux mécanismes.

---

## Dépannage

**Le LLM local « choke » sur « À regarder ce soir » :**
Le contexte injecté est trop volumineux pour un modèle local. Le mode compact s'active
automatiquement si le primaire est `OllamaLocal`. Ajuster : réduire `MaxTonightBatch`,
vérifier que le serveur local a la plus haute `Priority`, ou utiliser un serveur cloud.

**L'EPG renvoie 0 programmes :**
Vérifier `TonightWindowStart`/`TonightWindowEnd` (format `HH:mm`) et que l'EPG est peuplé.
Le fallback « réserve bibliothèque » garantit quand même `TonightMinRecommendations` recos.

**Plus de toast au login alors que la section fonctionne à la demande :**
Vérifier `TonightProductionWindow` (« période de grande écoute », format `HH:mm-HH:mm`) : hors
fenêtre, le login est volontairement silencieux (ni run, ni toast) et la page Recommandations
sert la dernière sélection en lecture seule. Une valeur mal formée est signalée dans le log
(`TonightProductionWindow … invalide`) puis ignorée (fail-open : production 24 h). « Rafraîchir »
et le chat produisent toujours.

**Analyse des genres : « tout est déjà couvert » alors que des genres semblent manquer :**
L'analyse ne couvre que les programmes EPG **à venir** (`HasAired=false`) — c'est le
périmètre des recommandations ; un genre présent uniquement sur des programmes déjà
diffusés n'est pas proposé. Vérifier aussi que GenreCleaner a bien **redémarré** depuis
la dernière écriture de mappages (bannière « redémarrage requis ») : sans redémarrage,
GenreCleaner travaille sur sa copie mémoire et peut réécrire le XML sans vos mappages —
l'auto-guérison les restaure au passage suivant.

**Bibliothèque `.strm` : « bibliothèque introuvable » :**
`StrmLibraryName` doit correspondre au **nom exact** affiché dans le dashboard Emby.
L'UserView est slugifié avec des **tirets** (`ai-suggestions`) tandis que le dossier
CollectionFolder porte souvent le nom typé (`ai_suggestions`). En cas de mismatch,
recopier le nom du dashboard. Créer d'abord une bibliothèque **Films** (ou Contenu mixte)
pointant vers un dossier vide avant d'activer `StrmLibraryEnabled`.

**Carte `.strm` : « No compatible streams » / ffprobe « Input/output error » :**
Les lecteurs / `ffprobe` n'ont pas de token Emby → 401 avant le `Get()` de l'endpoint.
Le DTO est `[Unauthenticated]` (gated par `StrmSecret`). Vérifier que le `t=` dans le
`.strm` correspond au `StrmSecret` courant (comparaison temps constant ; invalide → 403).
Pour `Range: bytes=0-` (EOF), l'endpoint sert le corps complet + `Content-Range: 0-<len-1>/<len>`.

**Seul le bouton « Oublier » s'affiche :**
La lecture utilise `playbackManager` (module AMD), pas `ApiClient.play`. Recharger le JS
du plugin (cache navigateur). Pour les recos `library` sans `id`, l'enrichissement
`EnrichWithLibrary` remplit l'id rétroactivement — vérifier que le titre correspond à un
item bibliothèque.

**Clé API : « Utilisateur non authentifié » :**
Une clé API authentifie mais ne fournit pas d'usager (`User=null`). Le plugin retombe sur
le paramètre `userId` puis sur le premier usager. Passer `?userId=<id>` explicite.

**Boutons/labels non traduits :**
Hard-reload (cache JS Emby). Vérifier que la clé `i18n` existe dans `STRINGS.fr` **et**
`STRINGS.en`.

**Build : 0 warning / 0 erreur attendu :** `bash deploy.sh` doit terminer sans erreur ni
warning. Les JS sont embarqués dans la DLL par le build (aucune étape JS distincte).

---

## Licence

[MIT](../LICENSE).