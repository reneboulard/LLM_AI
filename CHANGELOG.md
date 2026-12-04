# Changelog

Tous les changements notables de ce plugin sont documentés ici.
Le format s'inspire de [Keep a Changelog](https://keepachangelog.com/),
et ce projet adhère au [Semantic Versioning](https://semver.org/lang/fr/).

All notable changes to this plugin are documented here.
Format based on [Keep a Changelog](https://keepachangelog.com/),
and this project adheres to [Semantic Versioning](https://semver.org/).

---

## [2.26.1] — 2026-12-04

Version qui rend le chat plus fiable : il retrouve les bons visionnements et les bonnes diffusions.

### Ajouté
- **Indicateur d'attente dans le chat de l'application compagnon.** « L'IA réfléchit… »
  clignote doucement après l'envoi, puis est remplacé par la réponse.
- **Derniers visionnements.** Le chat connaît la date du dernier visionnage de chaque titre
  (pour une série, celle de son dernier épisode vu) et peut lister ce que vous avez regardé
  récemment, du plus récent au plus ancien.

### Modifié
- **Le chat cherche aussi dans le guide TV.** Sans précision, une recherche couvre la
  bibliothèque et le guide TV, au lieu de la bibliothèque seule.
- **Chat de l'application compagnon : vos visionnements seulement.** Les titres vus, les
  favoris et les dates sont ceux du profil connecté ; demander ceux d'un autre profil est refusé.
- **Fiche mémoire.** La documentation précise qu'elle décrit le foyer, pas un profil.

### Corrigé
- **Accents dans les réponses de l'IA.** Les accents et apostrophes ne s'affichent plus sous
  forme de codes (par exemple « \u00EA ») dans le chat.
- **Filtres ignorés signalés.** Quand une recherche du chat contient un critère non reconnu,
  l'IA en est avertie au lieu de répondre comme s'il avait été appliqué.

## [2.26.0] — 2026-12-02

Version qui rend la configuration plus claire et le journal d'Emby plus facile à maîtriser.

### Ajouté
- **Niveau du journal du plugin.** Vous choisissez la quantité de détails que le plugin écrit
  dans le journal d'Emby : Normal, Détaillé ou Très détaillé, pour l'ensemble ou séparément
  pour l'IA, l'identification des enregistrements et le guide TV. En Normal, le journal est
  beaucoup plus léger. Une case « Mode debug » déjà cochée devient « Très détaillé ».

### Modifié
- **Configuration plus lisible.** Les onglets ont des titres courts et les réglages sont
  regroupés en zones de couleur, chacune avec son titre. Quelques réglages sont déplacés là où
  on les attend, par exemple les clés Ollama et Gemini, maintenant avec les serveurs.
- **Vocabulaire plus simple.** Les textes français de la page de configuration parlent d'« IA »
  plutôt que de « LLM », et les libellés les plus techniques sont reformulés. Le terme
  technique reste entre parenthèses quand il aide à retrouver une ligne du journal.

### Corrigé
- **Réponses de l'IA plus souvent réparées.** Quand la réponse de l'IA oublie des virgules
  entre les éléments, elle est réparée sur place au lieu de redemander une réponse au modèle :
  les recommandations arrivent plus vite.

## [2.26.1] — 2026-12-04

This release makes the chat more reliable: it finds the right viewings and the right broadcasts.

### Added
- **Waiting indicator in the companion app chat.** "The AI is thinking…" blinks gently after
  sending, then is replaced by the answer.
- **Last viewings.** The chat knows the last-watched date of each title (for a series, that of
  its last watched episode) and can list what you watched recently, newest first.

### Changed
- **The chat also searches the TV guide.** Without specifics, a search covers the library and
  the TV guide instead of the library only.
- **Companion app chat: your viewings only.** Watched titles, favorites and dates are those of
  the signed-in profile; asking for another profile's is refused.
- **Memory card.** The documentation states that it describes the household, not a single profile.

### Fixed
- **Accents in AI replies.** Accents and apostrophes no longer show up as codes (for example
  "\u00EA") in the chat.
- **Ignored filters are flagged.** When a chat search contains an unrecognized criterion, the AI
  is told instead of answering as if it had been applied.

## [2.26.0] — 2026-12-02

This release makes the configuration clearer and Emby's log easier to control.

### Added
- **Plugin log level.** You choose how much detail the plugin writes to Emby's log: Normal,
  Debug or Trace, for everything or separately for the AI, the recordings identification and
  the TV guide. At Normal, the log is much lighter. A "Debug mode" box that was already checked
  becomes "Trace".

### Changed
- **Clearer configuration.** Tabs have short titles and settings are grouped into colored
  areas, each with its own title. A few settings are moved where you would expect them, for
  example the Ollama and Gemini keys, now with the servers.
- **Simpler wording.** The most technical labels of the configuration page are reworded, with
  the technical term kept in parentheses when it helps to find a line in the log. The French
  texts also say "IA" (AI) rather than "LLM".

### Fixed
- **AI replies repaired more often.** When the AI's reply forgets commas between items, it is
  repaired on the spot instead of asking the model again: recommendations arrive faster.
