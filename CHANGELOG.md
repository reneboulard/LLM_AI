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
  « Guide TV », « Direct », « Bibliothèque »…) qui tiennent sur une seule ligne, avec une
  infobulle qui donne le nom complet. Chaque onglet est découpé en zones de couleur, chacune
  avec son titre : jaune pour les serveurs et les clés, vert pour ce que l'IA analyse ou
  enregistre, mauve pour les instructions de l'IA, bleu pour le journal, orange pour les
  enregistrements, rose pour l'affichage et les alertes, sarcelle pour l'entretien et les
  outils. Quelques réglages changent de place : les clés Ollama et Gemini rejoignent les
  serveurs, la notification de fin de tâche rejoint les autres alertes, la recherche
  « Identifier » assistée rejoint l'identification des orphelins et la traduction des genres
  rejoint les filtres du guide. Une quinzaine de libellés sont plus clairs, avec le terme
  technique entre parenthèses quand il aide à retrouver une ligne du journal (par exemple
  « Détaillé (Debug) », « étape S3 », « cross-kind »).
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
- **Clearer configuration page.** Tabs have short titles ("AI & services", "TV guide", "Live",
  "Library"…) that fit on a single line, with a tooltip showing the full name. Each tab is
  split into colored areas, each with its own title: yellow for servers and keys, green for
  what the AI analyzes or records, purple for the AI's instructions, blue for the log, orange
  for recordings, pink for display and alerts, teal for maintenance and tools. A few settings
  move: the Ollama and Gemini keys join the servers, the end-of-task notification joins the
  other alerts, the assisted "Identify" search joins the orphans identification and the genre
  translation joins the TV guide filters. About fifteen labels are clearer, with the technical
  term in parentheses when it helps to find a line in the log (for example "Detailed (Debug)",
  "S3 stage", "cross-kind").
- **Configuration page texts without jargon.** In the French version, "LLM" is replaced by "IA"
  (AI) or "serveur d'IA" (AI server) in the labels and descriptions. The English text is unchanged.

### Fixed
- **AI replies repaired more often.** When the AI's final reply forgets commas between
  items, it is repaired in place instead of asking the model again: recommendations
  arrive faster.
