using System;

namespace LLM_AI
{
    /// <summary>Niveau de détail du journal du plugin (indépendant du niveau Debug d'Emby).</summary>
    internal enum PluginLogLevel
    {
        Normal = 0,
        Debug = 1,
        Trace = 2,
    }

    /// <summary>Domaines dont le niveau peut être surchargé séparément du niveau global.</summary>
    internal enum LogDomain
    {
        General,
        Llm,
        Orphan,
        Epg,
    }

    /// <summary>
    /// Filtre de verbosité du plugin. Emby écarte les messages <c>Debug</c> tant que son propre
    /// niveau Debug est inactif : le plugin décide donc lui-même, et émet en <c>Info</c> ce qui
    /// passe le filtre. Les avertissements et erreurs ne passent jamais par ici (toujours écrits).
    /// </summary>
    internal static class LogGate
    {
        internal const string TagDebug = "[DEBUG] ";
        internal const string TagTrace = "[TRACE] ";

        /// <summary>
        /// Lit un niveau de configuration (« normal », « debug », « trace », insensible à la casse).
        /// Vide ou inconnu → <paramref name="fallback"/> (jamais d'exception : la config vient d'un XML éditable).
        /// </summary>
        internal static PluginLogLevel Parse(string value, PluginLogLevel fallback)
        {
            if (string.IsNullOrWhiteSpace(value)) return fallback;
            return Enum.TryParse(value.Trim(), true, out PluginLogLevel lvl)
                && Enum.IsDefined(typeof(PluginLogLevel), lvl) ? lvl : fallback;
        }

        /// <summary>
        /// Niveau effectif d'un domaine : surcharge du domaine si valide, sinon niveau global.
        /// Sans niveau global, <c>DebugVerbose</c> (ancienne case) vaut Trace — comportement d'avant la migration.
        /// </summary>
        internal static PluginLogLevel Effective(PluginConfiguration cfg, LogDomain domain)
        {
            if (cfg == null) return PluginLogLevel.Normal;
            var global = Parse(cfg.LogLevel, cfg.DebugVerbose ? PluginLogLevel.Trace : PluginLogLevel.Normal);
            string over;
            switch (domain)
            {
                case LogDomain.Llm: over = cfg.LogLevelLlm; break;
                case LogDomain.Orphan: over = cfg.LogLevelOrphan; break;
                case LogDomain.Epg: over = cfg.LogLevelEpg; break;
                default: return global;
            }
            return Parse(over, global);
        }

        /// <summary>Un message de niveau <paramref name="message"/> est écrit si le niveau effectif l'atteint.</summary>
        internal static bool Allows(PluginLogLevel message, PluginLogLevel effective)
            => effective >= message;

        internal static bool IsDebug(PluginConfiguration cfg, LogDomain domain)
            => Allows(PluginLogLevel.Debug, Effective(cfg, domain));

        internal static bool IsTrace(PluginConfiguration cfg, LogDomain domain)
            => Allows(PluginLogLevel.Trace, Effective(cfg, domain));
    }
}
