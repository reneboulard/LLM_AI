# Changelog

Tous les changements notables de ce plugin sont documentés ici.
Le format s'inspire de [Keep a Changelog](https://keepachangelog.com/),
et ce projet adhère au [Semantic Versioning](https://semver.org/lang/fr/).

All notable changes to this plugin are documented here.
Format based on [Keep a Changelog](https://keepachangelog.com/),
and this project adheres to [Semantic Versioning](https://semver.org/).

---

## [2.26.0] — 2026-12-02

Version centrée sur le journal d'Emby : vous choisissez maintenant la quantité de détails que le plugin y écrit.

### Ajouté
- **Niveau du journal du plugin.** Sur la page de configuration, la case « Mode debug » est
  remplacée par une liste « Niveau du journal du plugin » : Normal (bilans, avertissements
  et erreurs), Détaillé (ajoute les détails de décision) ou Très détaillé (écrit aussi les
  prompts et réponses complets du LLM et le détail de chaque élément traité). Trois surcharges
  permettent de régler séparément l'agent LLM, l'identification des enregistrements et le
  guide TV. Une case « Mode debug » déjà cochée devient « Très détaillé » : rien ne change pour vous.

### Modifié
- **Journal plus léger par défaut.** Le détail ligne par ligne de la tâche d'identification
  (trois lignes par film ou série : état, langue de recherche, ordre des synopsis) n'est
  plus écrit qu'au niveau « Très détaillé ». Sur une grande bibliothèque, cela retire
  l'essentiel de ce que le plugin écrivait chaque nuit.
- **Échec d'un favori : message complet.** Quand un favori « À regarder ce soir » ne peut pas
  être enregistré, le journal indique maintenant le type et l'identifiant de l'élément ainsi
  que la cause complète.
- **Page de configuration plus lisible.** Les onglets ont des titres courts (« IA & services »,
  « Guide TV », « Direct », « Bibliothèque »…) pour tenir sur une seule ligne ; une infobulle
  donne le nom complet. Le volet « IA & services » est découpé en quatre zones de couleur :
  serveurs et clés de l'IA (jaune), services d'information (vert), instructions de l'IA et
  tâches planifiées (mauve) et journal du plugin (bleu). Les clés Ollama et Gemini se trouvent
  maintenant avec les serveurs.
  L'onglet « Guide TV » est découpé de la même façon : ce que l'IA analyse (vert, avec la
  traduction des genres), enregistrements automatiques (orange), affichage et alertes (rose,
  où la notification de fin de tâche rejoint les badges et les popups) et apprentissage de
  l'IA (mauve).
  L'onglet « Ce soir » l'est aussi : où apparaissent les recommandations (rose), ce que l'IA
  prend en compte (vert), instructions de l'IA et limites (mauve) et séries « prêtes à
  dévorer » (orange). Deux libellés sont plus clairs : « Instructions de l'IA « ce soir »
  (prompt) » et « Durée de validité du résultat (cache, heures) ».
  L'onglet « Médias » aussi : notifications et messages à l'écran (rose), bibliothèque .strm
  (orange), identification des enregistrements orphelins et file de régularisation (sarcelle).
  L'identification est rangée en quatre blocs (fonctionnement, sources de recherche, reprises,
  exclusions) et la recherche « Identifier » assistée y est intégrée. Trois libellés sont plus
  parlants, avec le terme technique entre parenthèses (étape S3, étape S0, cross-kind).
  L'onglet « Mémoire » aussi : ce que l'IA enregistre (vert), fiche mémoire de l'IA (mauve)
  et langues d'interface (sarcelle, la couleur des outils d'entretien). Trois libellés disent
  « IA » au lieu de « LLM ».
  L'onglet « Chat » aussi : mémoire de la conversation (vert), actions du chat (orange),
  modification des instructions de l'IA (mauve), chat externe (jaune, qui devient la couleur
  des connexions et des clés) et enregistrements à la voix (orange). Le sous-titre « Chat
  externe — app compagnon » est maintenant traduit.
  Les onglets « Audit » (activation et permissions, instructions, lancement) et « Bibliothèque »
  (instructions de l'IA, ce que l'IA évalue, lancement et rapport) suivent le même principe.
  Cinq libellés sont plus clairs, par exemple « Activer l'audit de santé du serveur ».
- **Textes de la page de configuration sans jargon.** Dans la version française, « LLM » est
  remplacé par « IA » ou par « serveur d'IA » dans les libellés et les descriptions (par
  exemple « Langue de réponse de l'IA », « + Ajouter un serveur d'IA »).

### Corrigé
- **Réponses de l'IA plus souvent réparées.** Quand la réponse finale de l'IA oublie des
  virgules entre les éléments, elle est réparée sur place au lieu de redemander une réponse
  au modèle : les recommandations arrivent plus vite.

## [2.26.0] — 2026-12-02

This release is about Emby's log: you now choose how much detail the plugin writes there.

### Added
- **Plugin log level.** On the configuration page, the "Debug mode" checkbox is replaced by
  a "Plugin log level" list: Normal (summaries, warnings and errors), Debug (adds decision
  details) or Trace (also writes the full LLM prompts and responses and the detail of every
  processed item). Three overrides let you set the LLM agent, the recordings identification
  and the TV guide separately. A "Debug mode" box that was already checked becomes "Trace":
  nothing changes for you.

### Changed
- **Lighter log by default.** The line-by-line detail of the identification task (three
  lines per movie or series: status, search language, synopsis order) is now written at the
  Trace level only. On a large library, this removes most of what the plugin used to write
  every night.
- **Failed favorite: full message.** When an "À regarder ce soir" favorite cannot be saved,
  the log now shows the item's type and identifier and the complete cause.
- **Clearer configuration page.** Tabs have short titles ("AI & services", "TV guide",
  "Live", "Library"…) so they fit on a single line; a tooltip shows the full name. The
  "AI & services" tab is split into four colored areas: AI servers and keys (yellow),
  information services (green), AI instructions and scheduled tasks (purple) and plugin log
  (blue). The Ollama and Gemini keys now sit with the servers.
  The "TV guide" tab is split the same way: what the AI analyzes (green, with the genre
  translation), automatic recordings (orange), display and alerts (pink, where the end-of-task
  notification joins the badges and popups) and AI learning (purple).
  The "Tonight" tab is too: where the recommendations appear (pink), what the AI takes into
  account (green), AI instructions and limits (purple) and "ready to binge" series (orange).
  Two labels are clearer: "“Tonight” AI instructions (prompt)" and "Result validity (cache,
  hours)".
  The "Media" tab too: notifications and on-screen messages (pink), .strm library (orange),
  orphan recordings identification and the regularization queue (teal). Identification is
  arranged in four blocks (how it runs, search sources, retries, exclusions) and the assisted
  "Identify" search is part of it. Three labels are clearer, with the technical term in
  parentheses (S3 stage, S0 stage, cross-kind).
  The "Memory" tab too: what the AI records (green), the AI memory card (purple) and the
  interface languages (teal, the color of maintenance tools). Three labels say "AI" instead
  of "LLM".
  The "Chat" tab too: conversation memory (green), chat actions (orange), changes to the AI's
  instructions (purple), external chat (yellow, which becomes the color of connections and
  keys) and voice recordings (orange). The "External chat — companion app" subtitle is now
  translated.
  The "Audit" tab (activation and permissions, instructions, run) and the "Library" tab (AI
  instructions, what the AI evaluates, run and report) follow the same principle. Five labels
  are clearer, for example "Enable the server health audit".
- **Configuration page texts without jargon.** In the French version, "LLM" is replaced by "IA"
  (AI) or "serveur d'IA" (AI server) in the labels and descriptions. The English text is unchanged.

### Fixed
- **AI replies repaired more often.** When the AI's final reply forgets commas between
  items, it is repaired in place instead of asking the model again: recommendations
  arrive faster.
