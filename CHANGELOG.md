# Changelog

Tous les changements notables de ce plugin sont documentés ici.
Le format s'inspire de [Keep a Changelog](https://keepachangelog.com/),
et ce projet adhère au [Semantic Versioning](https://semver.org/lang/fr/).

All notable changes to this plugin are documented here.
Format based on [Keep a Changelog](https://keepachangelog.com/),
and this project adheres to [Semantic Versioning](https://semver.org/).

---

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
