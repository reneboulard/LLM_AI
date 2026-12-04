# LLM_AI — Technical reference

> For advanced administrators and developers: components, detailed configuration options, AI tools, HTTP API, version history. For a plain-language introduction and installation, see the [README](../README-EN.md). Version française : [reference.md](reference.md).

---

## 📡 One recommendation, several outputs

The plugin shows its recommendations on a **web page** (Recommendations,
after login) and notifies on login — that page changes nothing in Emby. As an
option, the same recommendations can be delivered **inside Emby itself**,
where you watch: each output is **independent** (check only what you need) and
**reversible** (cleaned every night at 3 AM, or rebuilt on the next run) —
everything cleans up on its own, and the plugin never deletes anything
itself.

| I want to… | Check (config) | What it creates in Emby |
|---|---|---|
| **Chain tonight's watch session** | "AI Tonight" playlist | Private per-user playlist ("AI Tonight · {me}") + public household playlist with parental intersection |
| **Group / browse freely** | "AI Tonight" collection | Navigable BoxSet, cumulative for the day (3 a.m. reset) |
| **Find recos by a filter** | "AI Tonight" tag | Emby tag (the "Tags" filter) |
| **Heart-mark the recos** | "AI Tonight" favorites | Favorites of the chosen user |
| **Record automatically** what isn't owned | Auto timers (DVR) | Emby recording timers |
| **Record with one click, on demand** | .strm library "AI Suggestions" | Playable .strm cards (program rating in `<mpaa>` — native parental filtering) |
| **Be told what to delete** when the disk is full | "AI Delete" tag | Emby tag (no auto deletion) |

Per-option details in the
[Native recommendation surfaces](#native-recommendation-surfaces) section.

An Emby plugin that uses a large language model (LLM — local [Ollama](https://ollama.com), Ollama Cloud, or
Google Gemini) to produce **series and movie recording recommendations** (scheduled at the
server level) and a per-user personalized **"À regarder ce soir" (Watch tonight)** section.
The LLM has tools to query the Emby library, the EPG, TMDB, TVDB, the web, and configurable
new-releases sources (RSS/Atom feed or HTML page + regex — the `new_releases` tool); it
decides which tool calls to make on its own (agent / tool-calling loop).

It also exposes an **on-demand server health audit** (`GET /Plugins/LLMAI/Audit`,
admin-only): an LLM agent queries the `system_audit` tool (sessions, scheduled tasks,
transcoding, disks, logs, host metrics, library) and produces a **Markdown health
report** (severity-tagged findings + recommended actions). The **last successful report
is persisted** and displayed by default when the config page loads — reading it costs no
LLM. **Remediation** (stop a session, trigger a task, notify a user) is disabled by
default (opt-in). See [Server health audit](#server-health-audit).

The plugin also ships two bridges: an **AI genre translation** feature that teams up
with **GenreCleaner** (the official Emby-catalog genre-cleanup plugin) — for every EPG genre
GenreCleaner doesn't cover yet, the LLM proposes an equivalent from your curated
vocabulary, or even a **new genre** to add, and the accepted mappings are written
straight into `GenreCleaner.xml` (see
[AI genre translation](#ai-genre-translation-genrecleaner)) — and an **admin LLM chat**
("LLM_AI Chat" page, the agent's full toolset in a conversation, see
[LLM chat](#llm-chat-admin)).

It also implements an **opt-in reflective memory** (experimental): the LLM journals its
own recommendations (with reasons), watch telemetry and an EPG snapshot, then a weekly
task rewrites a **versioned memory card** — its own strategy, ≤ 250 words — which is
re-injected into its prompts (see [Reflective memory](#reflective-memory)). The chat
adds a **conversation memory** (persisted sessions, lazy summarization, "Resume"
button, taste signals feeding the same journal, see
[Conversation memory](#conversation-memory)).

---

## Table of contents

1. [Overview](#overview)
2. [Installation](#installation)
3. [Configuration](#configuration)
4. [Optimizing the plugin](#optimizing-the-plugin)
5. [Components](#components)
6. [LLM tools](#llm-tools)
7. [Watch tonight](#watch-tonight)
8. [Recommendation feedback loop](#recommendation-feedback-loop)
9. [Auto-programming & login popup](#auto-programming--login-popup)
10. [Native recommendation surfaces](#native-recommendation-surfaces)
11. [Server health audit](#server-health-audit)
12. [Orphan recording identification](#orphan-recording-identification)
13. [AI genre translation (GenreCleaner)](#ai-genre-translation-genrecleaner)
14. [Official ratings (Classification Mapper)](#official-ratings-classification-mapper)
15. [LLM chat (admin)](#llm-chat-admin)
16. [Reflective memory](#reflective-memory)
17. [HTTP API](#http-api)
18. [i18n (FR / EN)](#i18n-fr--en)
19. [Community interface languages](#community-interface-languages)
20. [Library management (AI deletion review)](#library-management-ai-deletion-review)
21. [Troubleshooting](#troubleshooting)
22. [License](#license)

See also: [LICENSE](../LICENSE) (MIT).

---

## Overview

The plugin adds a **Recommendations** page to Emby (main menu) showing:

- **Series to record** and **Movies to record** — produced by a **scheduled task**
  (`LlmScheduledTask`) running at the server (admin) level. The LLM scans the upcoming
  EPG, cross-references the library and whitelists, and recommends what to schedule.
  Results are stored in `PluginConfiguration.Recommendations` and shown to all users. Emby
  notifications can be sent.

- **À regarder ce soir / today** — a **per-user, on-demand** section computed by a plugin
  endpoint (`TonightApiService`). The LLM cross-references the user's watch history,
  tonight's EPG, and recent unwatched recordings to recommend what to watch *now*. A
  per-user cache avoids re-running the LLM on every page open.

Card buttons let you **Schedule** (SeriesTimer for a series, single Timer for a movie),
**Watch** / **Watch live** / **Watch (library)**, and **Forget** (adds the title to the
`DroppedTitles` drop list).

---

## Installation

> **The plugin is self-contained in the DLL**: all web files (HTML/JS/i18n/icon) are
> embedded as resources — a single `LLM_AI.dll` file is enough.

### From a release (end user)

1. Download the latest `LLM_AI-<version>.zip` archive from the repository's
   **[Releases][releases]** page on GitHub.
2. Unzip the archive.
3. Run the installer (as root):
   ```bash
   sudo bash install.sh
   ```
   `install.sh` detects the Emby plugins folder (`/var/lib/emby/plugins` by default) and
   service (`emby-server`), removes the old plugin DLL, copies the DLL, and
   restarts Emby. Optional env vars: `EMBY_PLUGINS_DIR`, `EMBY_SERVICE`.
4. In Emby: **Plugins** → **LLM_AI** → configure (see [Configuration](#configuration)).
5. Simply reload the page (**F5**) once Emby has restarted — **a fresh browser
   session is enough**. The built-in cache busting (v1.13.4.3) guarantees a
   network read of the plugin assets on every session (`?v=` parameter per
   session), and the version module rewrites the HTTP caches then reloads the
   page whenever it detects a server version change. A hard reload
   (Ctrl+Shift+R) is only useful when an intermediate cache (proxy) sits
   beyond the browser's reach.

### From source (developer)

Prerequisites: Emby Server (net8.0 build), .NET SDK 8.

- `bash deploy.sh` from the project root: builds `Release net8.0`, copies `LLM_AI.dll`
  to `/var/lib/emby/plugins/`, removes the old plugin DLL, restarts `emby-server`,
  and tails the log.
- `bash package.sh`: builds + produces `dist/LLM_AI-<version>.zip` (self-contained
  release, see above).

[releases]: https://github.com/reneboulard/LLM_AI/releases

---

## Configuration

The config page (`config.html` / `config.js`, localized via `i18n.js`) exposes:

### LLM backends

Multiple backends can be enabled at once, each with a **priority**. The highest-priority
enabled backend is the **primary**. Each backend:

| Field | Role |
|---|---|
| `Provider` | `OllamaLocal`, `OllamaCloud`, `Gemini`, or `OpenAiCompat` (`openai_compat` in the config: llama.cpp, LM Studio, vLLM…) |
| `Url` | API URL (e.g. `http://localhost:11434` for local [Ollama](https://ollama.com)) |
| `Model` | Model name (e.g. `llama3.1`, `gemini-1.5-flash`) |
| `ApiKey` | Optional Bearer key specific to this server (`OpenAiCompat` only; empty = no `Authorization` header) |
| `Enabled` | Enable this backend |
| `Priority` | Preference order (higher = primary) |

> Recommended local models (measured with the plugin, 2026-10-19): **ministral-3:14b**
> — the strongest so far (batched tool calls, very fast on large contexts), needs
> ~16 GB VRAM — or **gemma4:latest** (fast, ~8 GB VRAM) on a smaller GPU. Both handle
> the plugin's JSON tool protocol; the agent loop ships self-repair nets for modest
> models (schema-bearing retry request, JSON repair crutches).

**OpenAI-compatible server** (`OpenAiCompat`: llama.cpp, LM Studio, vLLM…):

- **URL**: server root (`http://host:8080`); a URL already ending in `/v1` or
  `/v1/chat/completions` is accepted as-is. The plugin calls
  `POST {url}/v1/chat/completions`, without streaming.
- **Key**: `ApiKey` is sent as `Authorization: Bearer` when set; empty = no header
  (open LAN server).
- **Context**: set at **server launch** (`--ctx-size` for llama.cpp), not per request.
  Provide at least **32,768** tokens, like the Ollama threshold: the audit and heavy runs
  approach 29,000 tokens, and a full context truncates the answer.
- **Reasoning**: a "thinking" model returns its reasoning in `reasoning_content`, which the
  plugin ignores — only `content` is read. It lengthens the response time (roughly half of
  the generated tokens) but does not disturb the format.
- **Budget**: same adaptive timeout as a local Ollama (3 min + 1 s per 100 characters,
  capped at 9 min), logged on the call line. No 429 gate: a 429 is an ordinary HTTP error
  and the plugin falls back to the next backend.
- **Parallelism**: capacity depends on the server's slots; adjust
  `LlmMaxConcurrentTasks` accordingly (see below).
- **Tool-call format**: the plugin expects a JSON array. Some models (the Gemma family
  served by llama.cpp, seen in the field) sometimes write their native syntax
  `<|tool_call>call:tool{…}<tool_call|>` instead. The anti-narration guard then asks again
  for the right format (one extra iteration, logged as a warning); the final result is
  unaffected.

Legacy fields `LlmUrl` / `ModelName` are still supported (legacy fallback: a non-empty
`LlmUrl` is treated as a local backend).

**Max concurrent LLM tasks** (`LlmMaxConcurrentTasks`, default `1`): concurrency gate for
the scheduled LLM tasks (daily EPG agent, weekly feedback analysis and reflective memory) —
a task arriving while a run is in progress **waits its turn, then proceeds** (no nightly
pass is lost, instant wake on release). Default `1` for a local Ollama, which processes one
conversation at a time; raise it if your backend handles several conversations in parallel
(cloud or multi-slot Ollama). Chat, "Watch tonight" and the audit always stay immediate
(outside the gate — the timeout → next-backend fallback chain protects them). The capacity
is re-read on every pass: a change applies without restarting.

> **Gemini free tier — TPM window and protections (v2.19.0, measured
> 2026-11-10)**: on Google's free-tier `gemma-4-31b-it`, the only real
> constraint is the TPM window (16,000 tok/min as observed in the field). A
> full "Watch tonight" run (~15.5k input tokens) fits inside it; the EPG task
> (~54k tokens over 6 calls) goes through with a single gate wait (21 s). Two
> built-in protections: the **429 gate** (`LlmRateLimitGate` — TPM/RPM/RPD
> motif classified from the HTTP body, pre-check before every call, capped
> wait 90 s for tasks / 20 s interactive then same-backend resume; an
> individual call above the window cannot be remedied and switches to the
> next backend) and **"Watch tonight" single-flight** (one run per user — see
> the dedicated section).

### Config page helpers

- **Per-backend "Test" button** (`POST /Plugins/LLMAI/TestLlm`, admin-only): quick call
  to the backend **as edited** (one probe question in the configured language, 30 s
  timeout) — testable before saving. API keys are not posted by the page: the server
  re-reads them from the saved configuration. Inline result under the row header: OK +
  latency or failure message.
- **TMDB / TVDB / SearXNG "Test" buttons** (`POST /Plugins/LLMAI/TestTmdb`,
  `TestTvdb`, `TestSearxng`, admin-only): real connection probes under each field of
  the "Information services" area. TMDB: `/3/configuration` (validates the key without
  consuming search quota); TVDB: the tool's real `POST /v4/login` (authentication IS
  the validation — token obtained, valid ~23 h); SearXNG: a real JSON search against
  the URL **as edited** (testable before saving — a 403 from a disabled
  `format=json` yields an explicit message); SearXNG also tests the field's
  engines **as edited** — the probe lists the engines that actually answered and
  flags the mismatch if unknown names make the instance silently fall back to its
  general surface. Keys are re-read from the **saved**
  config (save the page before testing a new key); TVDB follows the tool's real key
  resolution (`TVDB_API_KEY` env fallback). Reply {Ok, Ms, Reply, Error}, 20 s
  timeout, no configuration write.
- **"Reset" button on the five editable prompts** (RAG directives, Series task, Movies
  task, "tonight" prompt, health audit): restores the clean version in the response
  language (forced `?Lang=`, else `ResponseLanguage` if set, else Emby display
  language). A fresh install ships French; an English user clicks Reset and gets the
  English directive. The button fills the textarea without saving. Single source:
  `DefaultPrompts.cs` (FR + EN), also used as the field defaults for a new
  installation.
- **Collapsible sections**: each section title folds its content (chevron, Enter/Space
  keyboard support); global "Collapse all / Expand all" button; per-section state is
  remembered per browser. The "Save" button stays always visible.

### API keys

API keys are stored in config **OR** read from environment variables (if the config field
is empty):

- `OllamaApiKey` ← `OLLAMA_API_KEY` (Ollama Cloud)
- `GeminiApiKey` ← `GEMINI_API_KEY` (Google Gemini)
- `TmdbApiKey` ← `TMDB_API_KEY`, `TvdbApiKey` ← `TVDB_API_KEY`
- `EmbyPublicUrl` — Emby URL exposed to the LLM (for `item_details` / posters).

> ⚠️ Keys are never read or printed in the clear by the assistant; they flow directly from
> the config field (or env) into the API call.

### Filters and lists

- `ChannelWhitelist` (channels to consider, empty = all), `GenreWhitelist` (same for genres).
- `SeriesFlags` / `MovieFlags` — Kids / News / Sports flags (inclusion).
- `DroppedTitles` — excluded titles (populated by the **Forget** button).
- `MaxSeriesBatch` / `MaxMovieBatch` — recommendation caps per scheduled task.

### "Tonight" section

- `TonightEnabled` (bool, default `true`) — enables the section + the endpoint.
- `TonightWindowStart` / `TonightWindowEnd` (HH:mm, defaults `""` = now / `23:59`) — EPG
  time window for `epg_tonight`.
- `TonightPrompt` — prompt template (history/EPG/recordings are injected at runtime, not in
  this field).
- `MaxTonightBatch` (default 10) — recommendation cap.
- `TonightCacheHours` (default 4) — per-user cache TTL.
- `TonightRecordingsDays` (default 7) — "recorded within the last N days" window.
- `TonightProductionWindow` (`"HH:mm-HH:mm"`, e.g. `"17:00-02:00"`, **default empty = always active**)
  — prime viewing period: window during which login triggers the "tonight" run (an end before the
  start crosses midnight). Outside the window: no run or toast at login, and the Recommendations
  page serves the last selection read-only. Explicit requests ("Refresh", chat tool
  `run_tonight_run`) always produce, 24/7.
- `TonightMinRecommendations` (default 3) — guaranteed minimum (see [Watch tonight](#watch-tonight)).
- `TonightBingeEnabled` (bool, **default `false` — explicit opt-in**) — surfaces **binge-ready**
  series: the user records a series and waits for several episodes before starting; when the
  unwatched stockpile reaches the threshold, the tonight run suggests starting (once per
  accumulation cycle, see [Watch tonight](#watch-tonight)).
- `TonightBingeThreshold` (default 4) — unwatched-episode count that triggers the
  "time to start" suggestion.
- `TonightBingeActiveDays` (default 14) — activity window: at least one episode of the
  series must have arrived within these last N days (the "actively recording" signal that
  tells an ongoing stockpile from a dormant, never-started series).

### Recommendation feedback loop

- `RecoFeedbackEnabled` (bool, **default `false` — explicit opt-in**): enables the
  feedback loop — the plugin learns from its past recommendations (see
  [Feedback loop](#recommendation-feedback-loop)).
- `PromptDirectives` (JSON `[{"u":"userId","n":"name","d":"date","text":"…"}]`) —
  directives produced by the weekly analysis, re-injected into run prompts.
  **Displayed and editable** on the config page: the admin can fix or clear the
  JSON to remove a directive from prompts.
- `RecoLog` (internal) — rolling log of recos/rejections (30 days, 500-entry
  cap), server-maintained (carried forward by the config page).

### Auto-programming & login popup

Native **Android / Android TV** clients don't render plugin HTML pages:
recommendations are only visible on the web page. Two levers make recos
**discoverable on the TV**:

- `AutoProgram` (bool, **default `false` — explicit opt-in**): when checked,
  after each run (scheduled task **and** login), the **record bucket** (upcoming
  EPG programs not already owned, not already scheduled, outside `DroppedTitles`)
  is **automatically scheduled as recordings** (SeriesTimer for a series, single
  Timer for a movie). They then show up in the **native EPG guide** with a record
  badge on every client, including TV. **No scheduling while unchecked.**
- `LoginPopup` (bool, default `true` — independent of `AutoProgram`): on user
  login, a **popup sequence** — one per "watch tonight" suggestion (unwatched
  recordings, library **and** live EPG programs) — plays on the connecting
  client: "🤖 À regarder ce soir (1/3) — Title (channel · time · type)".
  Pacing is **adapted per client**: 4 s on the web client (its toast ignores
  `TimeoutMs` and fades on a fixed ~3 s animation), otherwise
  `LoginPopupSeconds` (default 8 s), honored by the Android TV app. An
  **Emby notification** accompanies the sequence — delivered through the
  configured notifiers (e.g. SMTP email, see
  [Watch bucket → login popup](#watch-bucket--login-popup)).

> ⚠️ Auto-programming occupies tuners/disk: it's an opt-in action. The user can
> cancel an unwanted timer in Emby. The login popup shows even without
> auto-programming (watch suggestions only).

#### Early "AI Tonight" production (v2.7)

The scheduled task **"Early AI Tonight production"** (daily trigger, default
**5 PM**, adjustable in the Emby scheduler) produces every non-ignored user's
"Watch tonight" recommendations **ahead of time**. At login the toast becomes
**instant**: the same-day cache is served directly, with no LLM-run wait
(30-60 s, possibly several minutes on a slow backend). Two gains:

- **Instant toast at login** — that's when the popup has the most impact,
  before the user explores the Emby UI. The **persistent notification**
  (full digest, one line per suggestion with its reason) goes out at
  pre-run time through the configured notifiers (e.g. SMTP email); the
  ephemeral toast recalls the titles when the client connects.
- **Auto-programming lead time** — record-bucket timers are created 2-3 h
  earlier: suggestions for 5:45-7:30 PM broadcasts become recordable (a
  7:30 PM login run can no longer catch what already started).
  Auto-programming stays gated by `AutoProgram` (opt-in), same logic as
  the login path.

Anticipated-data completeness: the evening EPG grid is complete well in
advance; the evening's recordings do not exist yet at 5 PM — they are
represented by their **already-scheduled timers**, exposed to the LLM by the
new "UPCOMING TONIGHT RECORDINGS" prompt block ("tonight" window identical to
`epg_tonight`). The evening the LLM sees at pre-run time is equivalent to the
one a login-time run would see.

Guards: no-op when `TonightEnabled` is unchecked; ignored accounts skipped; a
same-day cache is never re-produced (no double LLM cost); the anti-parallel-run
guard is shared with the login trigger; a greppable Warn suggests raising
`TonightCacheHours` when the TTL doesn't cover up to the end of the
prime-time window (default 4 h — plan ≥ 6 h for a 5 PM pre-run). The
prime-time window is left untouched: login and page stay inert outside the
window — the pre-run is an explicit server-side demand, like the chat tool.

#### Recordings-disk threshold (v1.11)

Two **non-destructive** guards around the disk that receives Live TV recordings
(`RecordingDiskManager.cs`):

- `RecordingDiskThresholdGb` (int, default 25, `0` = disabled): when free space
  on the recordings volume drops below this threshold, **no new timer** is
  created (scheduled task, login popup and the Activate endpoint) — timers
  already created keep recording (Emby owns them). An Emby notification reports
  the block. The gate **fails open**: an unknown recordings path or unreadable
  volume never blocks recording.
- `RecordingTaggingEnabled` (bool, **opt-in**, default `false`): when the
  threshold is crossed, **watched** recordings (by any user) are tagged with the
  **"AI Delete"** (tag), oldest first (with their real file sizes), until
  deleting them brings free space back above the threshold (×1.2 margin).
  **Pure suggestion — the plugin never deletes any file**: the user filters their
  recordings library by this tag (the "Tags" filter) and deletes manually. Each pass first removes
  previous tags (reset): tags always mirror the latest evaluation, and if space
  was freed everything clears. A daily probe (3 AM, via the nightly cleanup task)
  performs the reset even without an auto-program event. Unwatched recordings
  are never tagged.

#### .strm card feedback (v1.12)

Playing an "AI Suggestions" card is no longer a silent gesture
(`ActivateFeedback.cs`):

- **Emby toast** on the client playing the card — "🤖 Recording scheduled:
  Title" (success), "Already scheduled" (an existing timer already covers the
  program), "Recording failed" or "Recordings disk full — scheduling suspended"
  (v1.11 gate). The session is found by the `.strm` path being played; **no persistent
  notification** — the user clicked the card, the toast is enough.
- **Card deletion on success**: ~60 s after activation (end of the clip
  playback), the plugin asks **Emby** to delete the card item (`FindByPath` →
  `DeleteItem`, `DeleteFileLocation`) — the item AND the `.strm` file leave the
  library, and the plugin itself never deletes **any file** (same philosophy as
  the disk threshold). Failure or full disk → the card stays, retryable.
  Verified on this server: Emby removes the **entire card folder** (`.strm` +
  `.nfo` + marker + poster), leaving nothing to clean up.
- A single playback triggers several Activate calls (ffmpeg probe, Range
  requests): a 5-min TTL cache ensures only the first one triggers feedback.
  Pre-v1.12 cards (without the `card` param) still play, without toast or
  deletion.

#### Recording permission gate (v1.13.11.0)

Scheduling a recording is a **household-level** decision, driven by the native
`EnableLiveTvManagement` permission; viewing interest (Watch Tonight) remains
per user. An account without that permission:

- **cannot trigger a recording by playing a .strm card** — .strm requests carry
  no Emby auth and the playing session only becomes visible after the stream
  opens, so the check is asynchronous (same mechanism as the toast): once the
  reader is identified, the timers created by that playback are **cancelled**
  (only those of this activation — a pre-existing legitimate timer is never
  touched) and a dedicated toast informs them ("🤖 Recording not allowed for
  this account: Title"); the card stays in the library. Unidentifiable account
  (server probe, api_key) → behavior unchanged, logged (`PermissionGate.cs`).
- **does not see the recording sections of the Recommendations page** —
  `/Plugins/LLMAI/Recos` now answers `CanRecord` (policy read live) and the page
  hides Series/Movies sections without that permission; the "Watch tonight"
  section stays visible. The "Schedule" button is anyway natively protected by
  Emby's LiveTv API.

Setup recommendation: reserve the "AI Suggestions" library (per-folder access
in the dashboard) to accounts holding the recording permission — the dashboard
remains the master of access, the plugin never modifies accounts.

#### Viewing recommendations respect user permissions (v1.13.12.0)

Viewing interest is **per user**, so the "Watch Tonight" recommendation now
respects the requesting user's permissions (policy read live, never cached):

- **Live TV** (`EnableLiveTvAccess`): **the EPG is only consulted when the user
  holds this permission**. Without it, the run's EPG tools
  (`epg_tonight`/`epg_series`/`epg_movies` and the EPG leg of `find`) return an
  **empty but legitimate result** (explicit note, the LLM reorients), the
  validation EPG snapshot is skipped and pure live recos are dropped (kept only
  when enriched with a `library_id`, i.e. watchable from the library). With the
  permission, behavior is unchanged.
- **Media library access** (`EnableAllFolders`/`EnabledFolders`): the library
  reserve and the "binge-ready" series only propose items from libraries
  accessible to the user. No-op when unrestricted; fail-open when resolution
  fails (a transient failure never empties the recos). The "recordings" bucket
  (household-level decision) and the taste profile (already-watched history)
  are not filtered.
- **Recommendations page**: `/Plugins/LLMAI/Recos` and `/Plugins/LLMAI/Tonight`
  carry the user's permissions (`CanRecord`, `CanLiveTv`) — without Live TV
  access, the "Watch live" button is hidden; without the recording permission,
  the tonight cards' "Schedule" button is hidden too (Emby's native refusal
  remains the safety net).
- Media deletion permission has no impact: the plugin never deletes media.

#### Parental control in "Watch Tonight" (v1.13.15.0)

The "Watch Tonight" candidates now respect the requesting user's
**Parental Control** section (v1.13.12.0 pattern: tell the LLM up front,
enforce mechanically downstream):

- **Parental rating limit** (`MaxParentalRating`): the library reserve,
  "binge-ready" series and `recording`/`library` recos are filtered on the
  item's native inherited rating; EPG recos are checked against the program's
  textual rating, normalized first by the Classification Mapper plugin (when
  installed) then by the server's parental ratings table — the same list as
  the dashboard's rating-limit menu.
- **Unrated content** (`BlockUnratedItems`): an item without a rating (or
  marked NR) is only dropped when its type is listed in the policy — as Emby
  does natively. Ratings not recognized by the server table (no native score)
  are **never** blocked (no forced decision): they are kept and counted
  separately in the log — the `ratings_check` audit reports that disorder.
- **Tags** ("Exclude tag" / "Exclude all but tag"): both Parental Control page
  modes are honored — blocklist (`BlockedTags`, a carried tag → dropped) and
  allowlist (`IsTagBlockingModeInclusive`, only a listed tag is visible), the
  latter in both `AllowTagOrRating` sub-modes (an allowed tag bypasses — or
  not — the rating limit). For an episode, the carrying series' tags are
  consulted too. Degenerate case, by design: a strict allowlist can leave
  nothing recommendable — the run then produces fewer recos **with an
  explanation shown to the user** (Tonight response `Warning`) instead of a
  silently short list.
- Parental filtering is a **no-op** for a user without any rule, fail-open per
  unreadable item, and the native surfaces (tag/collection/playlist/favorites)
  only inherit already-validated recos — they never contain an item the policy
  hides.

#### Rights-compliant "AI Tonight" playlists (v1.13.16.0)

Emby parental control is **listing-only** (validated empirically on 4.10: the
limit and tags filter listings, but playback of a visible item — including from
a playlist — is NOT blocked). The single public playlist was therefore a
**bypass**: an item above a restricted account's limit, filled by the run of an
unrestricted user, remained playable by that account. Two surfaces replace the
old single playlist:

- **Private per-user playlist** ("AI Tonight · {user}", `IsPublic=false`):
  every run refreshes that run's playlist with ITS OWN recos (already filtered
  by its policy) — no more fill race between accounts.
- **Public household playlist** ("AI Tonight", `IsPublic=true`): filled only by
  the runs of the configured "Tonight" user, with **parental intersection** —
  an item is dropped if a single active user carries a rule that forbids it
  (same verdict as the recos gate). The household surface can no longer expose
  what an account can't already watch.
- **Audit aligned (security part of `system_audit`)**: the surfaces check covers
  public + private playlists, with the gate's FULL parental verdict (limit,
  tag block/allow lists, unrated, series tags — the old check only saw the
  limit) and honest wording: "they can PLAY it from the playlist".
- Emby's playlist visibility model is documented in
  [Native recommendation surfaces](#ai-tonight-playlists-private-per-user--public-household-watch-bucket).

### Native surfaces (.strm library, genre, collection)

Three **opt-in** levers (default `false`) that expose recos directly in Emby
beyond the web page. All are generated by the **scheduled task** and detailed in
[Native recommendation surfaces](#native-recommendation-surfaces).

- `StrmLibraryEnabled` (bool, default `false`) — writes a
  `.strm`+`.nfo`+poster card per **record bucket** reco into the Emby library
  named `StrmLibraryName`. Manual alternative to `AutoProgram` (both coexist, dedup
  prevents duplicate timers).
- `StrmLibraryName` (string, default `""`) — **exact name** of the dedicated Emby
  library (case-insensitive). The user must first create in Emby a **Movies**
  (or Mixed content) library pointing at an empty folder.
- `StrmSecret` (string, auto-generated) — capability token verified by the
  `/Plugins/LLMAI/Activate` endpoint. Auto-generated on first run, never entered.
- `TonightGenreTagEnabled` (bool, default `false`) — adds the **tag** `AI Tonight`
  to the **watch bucket** Emby items (mutates real metadata; ex-genre, migrated
  in v1.13.3). Isolated scope from the `.strm` library's `AI Suggestion` genre.
- `TonightCollectionEnabled` (bool, default `false`) — maintains an `AI Tonight`
  collection (BoxSet) of the watch bucket items. **Non-destructive** (items
  referenced, never copied). Independent of the tag (both coexist).

> 📌 `StrmLibraryName` must match the **exact name** shown in the Emby dashboard
> (the UserView is slugified with hyphens; a name with `_` may not match). If you
> get "library not found", copy the name from the dashboard.

### Misc

`TmdbLanguage`, `TmdbLangPriority` (priority of the **synopsis** languages of TMDB
fiches during recording identification — comma-separated codes, e.g.
`fr-CA, fr-FR, en-US`; empty = default behavior, see
[Fiche language](#fiche-language-v115)), `SearXngUrl` (self-hosted web search — [SearXNG](https://docs.searxng.org/)),
`SearXngEngines` (engines forced onto the SearXNG instance, exact names comma-separated —
empty = the instance's general surface; applies to the `web_search` tool and to the
orphans' S3 stage; exact names visible on the instance's `/config`, testable via the
"Test SearXNG" probe), `WebFetchDirect`,
`NewReleaseSources` (sources of the `new_releases` tool, one per line — migrated from
the legacy `ShowbizzUrl` / `ShowbizzPattern` pair — live as soon as saved, and
testable via the "Test sources" button on the configuration page), `RagDirectives` (extra directives injected into the
prompt — installed by default with the localized baseline directive, one-click resettable,
see [Config page helpers](#config-page-helpers)), `ResponseLanguage` (LLM output language — see below),
`ScheduleTask` / `ScheduleTaskMovies` (scheduled-task cron), `LogLevel` (`normal` / `debug` / `trace`, see below) with the overrides `LogLevelLlm`, `LogLevelOrphan` and `LogLevelEpg` (empty = inherit the global level); `DebugVerbose` is the legacy checkbox, read as `trace` while `LogLevel` is empty.

### Log level

The plugin filters the verbosity of its `[LLM_AI]` lines itself: whatever passes the filter is written to Emby's log as `Info`, with a `[DEBUG]` or `[TRACE]` tag in the text. Emby's own Debug level does not need to be enabled. Warnings and errors are always written, whatever the level.

| Level | Content |
|---|---|
| `normal` (default) | Summaries, selected backend, warnings, errors. |
| `debug` | Adds decision details: TV-guide filters (whitelists, rejections with samples), truncated tool results. |
| `trace` | Adds raw text: system and user prompts, full replies, tool results (up to 1,500 characters), the audit digest, and, for each item processed by the identification task, its status, search language and synopsis order. Large log and sensitive content: use temporarily. |

`LogLevel` sets the global level; `LogLevelLlm` (LLM agent), `LogLevelOrphan` (recordings identification and audit) and `LogLevelEpg` (TV guide) override it for their domain (empty = inherit). An unknown value is ignored (the global level applies). While `LogLevel` is empty, the legacy `DebugVerbose` box set to `true` is equivalent to `trace` everywhere.

### LLM response language

`ResponseLanguage` sets the language of the LLM's **prose** — recommendation reasons
(card `reason` field), `.strm` card enrichment, chat, audit report (single and dosed
modes) and the memory card. **`Auto` (empty) = the Emby interface language**
(`UICulture`, English fallback); any explicit value (`Français`, `English`, `Español`,
`Deutsch`, `Italiano`, `Português`…) is honored as-is. **EPG information is never
translated**: the directive asks to copy titles and synopses **exactly as they appear
in the `get_emby_info` results** (a modified title breaks the EPG program match) —
the prose language only dresses the text added around them. Technical JSON field names
stay unchanged. Config-page select:
`Auto`, `Français`, `English`, `Español`, `Deutsch`, `Italiano`, `Português`.
**S1/S2/S3 identification metadata follows a separate rule** (Emby library language,
else the program's — see [Fiche language](#fiche-language-v115)).

The plugin's **interface strings** (pages, admin-chat cards — labels, details,
toasts — and endpoint error messages) **always** follow the Emby display
language, independently of this setting (v1.15.0.2).

### Health audit

**On-demand** (admin-only) endpoint `GET /Plugins/LLMAI/Audit` that produces a server
health report. Independent from recommendations (dedicated agent run, `system_audit`
tool). See [Server health audit](#server-health-audit).

- `AuditEnabled` (bool, default `true`) — enables the endpoint and the "Run health audit"
  button. `false` = the endpoint returns a disabled response (no LLM run). The endpoint
  stays admin-only.
- `AuditRemediationEnabled` (bool, **default `false` — explicit opt-in**) — when checked,
  the LLM can **execute** the three remediation actions (`stop_session`, `trigger_task`,
  `send_message`) during the audit. While unchecked, these actions return an error and
  the LLM only **recommends** them in the report. Double control: the audit prompt also
  instructs the LLM never to act without an explicit request — this flag only opens the
  *capability*, not autonomy. Since v1.13.30, these three actions also have a **chat**
  two-phase path (Approve/Refuse card), available without this flag — the primitives
  are shared (`ServerRemediation`); the config only governs the audit's direct path.
- **Household surfaces (v1.13.13.0, full verdicts v1.13.16.0)** — the security part
  of the audit also checks access coherence across the plugin's surfaces: the
  **"AI Tonight"** playlists (public household AND private per-user — items outside
  the libraries shared with a user, or failing their full parental verdict → ⚠️,
  honest wording: a restricted user can PLAY such an item from the playlist; the
  private playlist's fix is re-running "Watch Tonight" under that account) and the
  **.strm** library (access without the record right → ⚠️, right without access →
  ℹ️). The admin then decides "who gets access to what" in the dashboard; the
  plugin never modifies accounts.
- **Parental control: collection and tag rules (v1.13.17.0)** — following the
  empirical validation of the BoxSet model (its member listing is filtered
  **natively** by Emby for a restricted account; the container itself stays
  visible even when its aggregate rating exceeds the limit — the collection is
  **not** a bypass, unlike the playlist): "AI Tonight" collection members above a
  restricted account's limit → ℹ️ info (hidden from their listing, "reachable by
  direct id access — native Emby behavior"); `BlockedTags`/`IncludeTags` values
  matching **no** library item (a typo = a blind rule: block list without
  protection, or an over-blocking allow list) → ⚠️; the "Tonight" user itself
  being restricted → ℹ️ (the public playlist's intersection then equals their own
  policy). ✅ summary when the rules are operative.
- **Rating hygiene (v1.13.14.0)** — the audit's `ratings_check` action compares
  movie/series and EPG ratings (`OfficialRating`) against the server's built-in
  parental rating table: unrecognized ratings make the parental limit **blind**
  on those items → ⚠️ with the offending values and a normalization tip (e.g.
  the Classification Mapper plugin). "Not rated" markers (NR…) are counted
  separately; EPG is ℹ️ info (raw guide ratings, never normalized).
- `AuditMode` (`single` | `deterministic`, default `single`) — execution strategy:
  - `single` — a single agent loop: the LLM calls `system_audit` itself, adaptively (can
    drill into a log after a finding). Suited to a capable / cloud model. **The only
    mode where remediation can be executed** (if the flag is on).
  - `deterministic` — the C# gathers all read-only probes itself (zero LLM calls for
    the gathering), then the report is drafted in **seven section doses + one final
    assembly** (one Markdown block per dose, short bounded prompt): a local/smaller
    model (e.g. gemma4) keeps the fidelity rules in a narrow context, where drafting a
    long report in a single pass used to lose them. **Dosed fidelity**: every finding
    is cited at its original severity (critical → 🔴, warning → ⚠️, info → ℹ️,
    ok → ✅ — benign findings included, omitting is forbidden), and values (account
    names, numbers, ages, states) are copied **verbatim** from the JSON — never
    recounted, rounded or interpreted. Remediation is
    report-only (the LLM has no tool to execute it).
- `AuditPrompt` — prompt template sent to the LLM (user message). The optional `Focus`
  parameter of the endpoint is appended at runtime to orient the audit.

The **last successful report** is persisted (`audit_report.json`, see
[Server health audit](#server-health-audit)) and displayed by default when the page
loads — `GET /Plugins/LLMAI/Audit?Last=true` returns it without running an audit
(zero LLM).

### Link-sheet validation (validate_links)

**Strictly read-only**: checks the consistency of the link-sheet ids (TMDB/IMDb/TVDB)
carried by the library's movies and series. For each item, the TMDB sheet targeted by
its id is re-read (a single `append_to_response=external_ids,translations,alternative_titles`
call — TVDB
is never queried directly: the tvdb axis crosses via `external_ids.tvdb_id`) then
compared on the independent identity axes: imdb, tvdb, exact normalized title key
(including the sheet's fr translations **and Canadian alternative titles**) and year (season-vs-series doctrine for
series). The verdict is rendered **server-side in deterministic C#** — the LLM only
reports it (the comparison bench showed models cannot hold "the id that found the
sheet is never proof" on their own).

- **Verdicts**: `corroborated` (title + year or ids in agreement); `variant`
  (corroborated ids, title related through translation/regionalism — fr-CA/fr-FR
  absorbed via the sheet's fr translations and Canadian alternative titles;
  ampersand « & » ≡ « et », roman numerals « II » ≡ « 2 », token similarity
  Jaccard ≥ 0.6 with ≥ 2 shared tokens); `internal-EPG` (zap2it/gracenote/trakt
  ids only — counted, never validated); `not verifiable` (sheet missing or blank, or
  no TMDB key — fail-closed, zero calls); `to review` (weak or contradictory signals:
  title containment without independent id, year namesake, divergent sequel number,
  movie↔series cross-kind sheet, corroborated ids with an unrelated title);
  `divergent` (present contradictory id value, or title + year double refutation —
  the only actionable class).
- **Admin chat tool `validate_links`**: free selection — `items` (item ids, obtained
  through `get_emby_info action="find"`), `library` (library name or path), `since`
  (added-since date `yyyy-mm-dd`) or `full` (full re-scan by added date, cap 1000). No
  selector → error. Never touches the audit cursor.
- **Action `system_audit action="links_check"`**: **cursor-based incremental** audit —
  each pass processes at most `ValidateLinksMaxItems` items (default 300, hard cap
  1000) **added since the last pass** (cursor `validate_links_state.json`;
  `full=true` restarts the baseline from the oldest; a first pass without a mark = a
  baseline drained over several passes). Fixed 300 ms/TMDB-call throttle (~33 requests
  per 10 s, under the service's rate limit).
- **Zero writes**: no id, tag, lock or metadata is modified — removing a faulty id in
  the Emby editor remains a manual gesture. An admin bell fires **only** when
  divergent items are detected (Emby deep link in both the URL and the description).

### Assisted "Identify" search (Emby's Identify dialog)

The plugin serves as a **search provider** inside Emby's native **Identify**
dialog (a movie or series' ⋮ menu → "Identify"), types **movie + series** —
the same S0 as the orphan pass, reversed: the human opens the dialog, the
plugin feeds the list, the human picks.

- **Candidates served**: TMDB list search **without a year filter** (v2.4.4
  cascade doctrine — a surface year, theme or season, must never hide the fiche;
  the year stays a ranking hint), along the language chain (`TmdbLangPriority`,
  then the item's language, then en-US), stopping at the first **exact title**.
  Ids **typed into the dialog** (TMDB/IMDb fields) resolve directly to the top —
  the typing act is the corroboration. In support, an **LLM backup** (S2 mirror
  of the orphan pass, 25 s budget, 2 TMDB re-reads cap) only proposes when no
  exact title emerged — every proposal is re-read on TMDB and corroborated
  (exact guide title OR the typed matching year), never applied on the LLM's
  word. When still nothing exact, an **web backup** (S3 mirror: self-hosted
  SearXNG, IMDb/TMDB ids extracted from the web results, 3 TMDB re-reads cap,
  8 s budget) takes over — without `SearXngUrl`, the phase silently skips.
  Two rules (v2.23.1): **a web anchor is proof** — a web result carrying the
  guide's title (exact key, the S3 anchor) serves its fiche even when the
  work's title differs (the "La dernière séance de Freud" case: the Quebec
  title exists in no queryable database — TMDB search = 0 in every language,
  MCC v.o.-only; only IMDb fr-ca and Quebec media pages carry the
  equivalence); **without an anchor the web fiche is served at the tail**
  (never dropped — the dialog is a list to pick from; the LLM arm stays
  strict). w500 posters served on cards; 24 h result cache (the anchor
  survives it).
- **Ranking**: typed id / exact title first, **web anchor** next, matching year
  next, raw TMDB order / unproven web fiche last.
- **The provider writes nothing**: the picked fiche is applied by Emby's
  standard gesture (ids + full refresh; Emby lifts the item's locks — native
  behavior, the user is authoritative). The downstream audit stays the net: on
  the DVR side, the watcher (§ [Orphan identification](#orphan-recording-identification))
  judges the applied id against the frozen EPG truth.
- **Visibility**: for an EXISTING item, the dialog only consults providers
  **enabled in the item's library** (server mechanics, decompiled 4.10.2.0) —
  the plugin arms itself in every library (Movie/Series types only, idempotent,
  disarmed when the toggle or the TMDB key goes away). For a "new fiche"
  (dialog without an item), no enabling is required. Dialog mechanics (bench
  field-validated v2.23.0): it lists the candidates of the FIRST provider that
  returns results; later providers only complete via a shared id. The armer
  appends "LLM_AI" to both the enabled list and the order list
  (`MetadataFetcherOrder`, nothing gets reordered) — on a library whose order
  list was empty, the provider becomes index 0 and is consulted FIRST (natives
  not in the list keep the default order): our ranked candidates display, the
  native banks merge by id behind them and take over alone when the plugin
  finds nothing; per-library reordering stays available in the library
  settings.
- **No automatic writing**: the metadata interface carried by the provider
  (required by the server enumeration) is deliberately mute — zero I/O, zero
  LLM in automatic refreshes; the search is never consulted automatically.
  Non-destructive: nothing is written without your selection.
  `IdentifyAiSearchEnabled` toggle (default: checked, opt-out).

### Orphan recording identification

Daily **04:00** scheduled task that identifies **unidentified library items**
(movies/series from **completed** DVR recordings — once recording completes, Emby
imports the item into a library where it lives as a normal `Movie`/`Series`; no
IMDb/TMDB/TVDB id = failed identification, often Quebec titles missing from the
TMDB/TVDB catalog). See [Orphan identification](#orphan-recording-identification).

- `OrphanIdentifyEnabled` (bool, **default `false` — explicit opt-in**) — enables the
  task. `false` = the task is inactive (no-op). Mutates recording metadata — hence the
  opt-in.
- `OrphanIdentifyDryRun` (bool, default `false`) — when checked, the task **writes
  nothing**: it only logs the orphans found and the proposed resolution (S1/S2/S3) + a
  summary. Use it to validate resolution quality before switching to automatic
  application. Keep checked for the first runs.
- `OrphanSearXngEnabled` (bool, default `true`) — enables the **S3** stage (SearXNG web
  search → IMDb id → TMDB validation + synopsis judge) for titles S1 and S2 can't
  resolve. No-op if neither SearXNG nor an Ollama key is configured.
- `OrphanRetryNeedsReview` (bool, default `false`) — when checked, re-processes
  `llmai-needs-review` items (instead of skipping them) to run S3 on them; on success
  the tag becomes `llmai-identified`. Already-identified items stay skipped.
- `OrphanEmbyFirstPass` (bool, default `true`) — enables the **S0** stage: a first
  pass through the **native Emby search** (the "Identify" dialog engine, using the
  server's TMDB/TVDB keys) before the S1 multi-language TMDB search. Every candidate
  passes the same acceptance gate (title + year + **synopsis judge**); a bad native
  match is rejected and the S1→S2→S3 chain continues.
- `OrphanValidateOnRecordingEnd` (bool, **default `false` — explicit opt-in**) — enables
  **validation when each recording finishes** (`RecordingWatcher`, hooked on
  `RecordingEnded`/`ItemAdded`): the plugin freezes the **EPG truth** (guide program
  title/synopsis/year) before Emby's automatic identification can overwrite the
  synopsis (the `ItemAdded` net freezes only the **path** — an imported item's
  metadata derives from the native fiche, never from the guide, and must never
  feed the judge), then audits the id Emby wrote with the synopsis judge — **match** → locks +
  identified tag; **mismatch** → ids removed, back to the EPG state, and the
  identification pipeline resumes immediately. Unidentified recordings go through
  immediately. Can be enabled without restart; honors the dry-run. The nightly 4 AM
  pass remains the safety net. Limits: recordings already falsely identified before
  enabling are only recoverable if the EPG truth is still available (guide window or
  existing snapshot).
- `OrphanAuditTaggedIds` (bool, **default `false` — explicit opt-in**) — during the 4 AM
  pass, audits `llmai-not-found`/`llmai-needs-review` items that **received an Emby id
  in the meantime**: the TMDB entry of the written id is checked against the item
  title — **match** → locks + `llmai-identified` tag; **mismatch** (diverging title:
  translation, namesake) → `llmai-needs-review` tag with **ids kept** — the lexical
  guard cannot see translated titles (e.g. a French title sharing no token with the
  original) and an S1→S2→S3 retry would fail the same way; confirming (or removing
  the id) stays a human decision, in the Emby editor. Honors the dry-run.
- `OrphanExcludedTitles` (text, one entry per line, default empty) — the
  "Excluded titles (one title per line)" field: items whose title matches are
  skipped outright by the 04:00 pass **and, since v2.20.20, by the watcher's
  end-of-recording validation** — **before** the orphan search or the audit
  even starts: no identification calls (S0/S1/S2/S3, hence no LLM or
  web-search calls), no tags. Matching: exact title equality, or a prefix
  followed by a word boundary — a single "Le téléjournal" entry covers every
  anchor edition, past and future, without ever catching "Le téléjournaliste";
  case and accents tolerated. Designed for ephemeral recordings deliberately
  left unidentified — e.g. daily news broadcasts, whose every anchor edition
  carries its own title no catalog knows, and whose item no longer exists by
  morning. On the watcher, the store entry is **frozen** with its deferred EPG
  truth (not removed): removing the entry from the list hands the 04:00 pass a
  safety net again for the retention window (7 days). Logging: loaded entries
  echoed at pass start, each excluded item logged by name (matching entry
  cited), dedicated counter in the summary. Empty = no change.
- Chain details (v1.13.27): when Emby fails to identify a video it appends an **ISO
  date to the title** (a broadcast date, not the work's year) — the pipeline strips
  it from queries and treats the year as **indicative** (no `primary_release_year`
  filter, no ±1 year gate: lexical title + synopsis judge decide). S1 retries
  without a year filter when the filtered search fails; S3 extracts **IMDb and
  TMDB** ids from result URLs; S2 accepts a **TVDB** id (series), validated via
  `TMDB /find tvdb_id`.
- Weak-arm robustness fallbacks (v2.20.21 / v2.20.22): without a comparable synopsis
  and without a title match, a mere year coincidence is no longer enough — a shared
  SearXNG web search (anchoring by **exact title key**, never containment) confirms
  the candidate, refutes it (S3 takes over the same results) or stays silent
  (rejected to `llmai-needs-review`, never a silent freeze); and when no source
  carries a year, the item path's `(xxxx)` year (Emby naming convention) feeds the
  guard. Details in the flow below.

> 💡 **Option (v2.20.17) — native metadata fetchers unchecked on the DVR library: a
> choice depending on your needs.** Unchecked (with TMDB, SearXNG and TVDB in place), the
> plugin identifies more reliably but only fills empty fields (description, genres,
> poster, year): studio, cast and crew come from Emby. Emby only retrieves them if its fetchers are checked on
> the library: check them, then refresh the missing metadata, either in Emby's menu or
> with the "refresh missing metadata" button on the admin chat card after an identification
> (`POST /Plugins/LLMAI/ChatAction/RefreshMetadata`, at the administrator's discretion,
> images untouched). To uncheck them: in the settings of the library that receives your recordings, uncheck
> the native fetchers (TheTVDB, TheMovieDb, OMDb) — **`LLM_AI` then performs the
> identification alone**, from the EPG truth frozen when the recording ends,
> instead of having to **correct Emby after the fact** (removing the ids of a wrong
> fiche planted at import by an approximate title match — lived case: a
> documentary matched to a namesake series). Field-verified: no wrong fiche ever
> lands at import, and the recording-end audit stays as the safety net over the
> ids `EmbyTV` writes when the timer starts (the folder-name choice). The
> identification is **excellent when the plugin has access to all its sources**:
> a **TMDB** key (multi-language search, id validation, fiches), a **SearXNG**
> instance (web search for paraphrased titles no catalog knows), a **TVDB** key
> (series search — also the chat's `tvdb_search` tool) and at least one **LLM
> server** (id proposals + synopsis judge) — see [API keys](#api-keys) and
> [LLM backends](#llm-backends). Keep the
> native fetchers **checked on your permanent libraries**: when you move the
> folder, the `.nfo` carries the validated ids and Emby enriches by **exact id**
> (cast, seasons, episodes) without ever guessing by title. See
> [Orphan identification](#orphan-recording-identification).

### Cross-kind regularization queue (admin)

**Admin** panel on the config page (v1.13.31, extended in v1.14.0) that
industrializes the field-verified recipe: a DVR recording typed the wrong way
(movie fiche on a **series** item, or the reverse — tagged `llmai-cross-kind` by
the orphan pass) cannot be re-typed in place by Emby; instead, **copying** its
video file into a library of the wanted type with a "Title (Year)" name makes
Emby natively re-import it under the correct type (direct identification, no
series/episode shell).

The queue lists two populations:
- items tagged `llmai-cross-kind` ("confirmed" — cross TMDB fiche re-read at every
  opening — title/year —, source video files, suggested target, "copy done"
  status);
- **suspects**: items tagged `llmai-not-found` whose folder lives under a DVR
  recordings root (work absent from TMDB — a documentary imported as a series by
  the DVR shell; a TMDB probe of the opposite kind, accepted only on **exact
  title equality** without a year filter, can catch a fiche the nightly pass
  never tested).

For each entry, the dialog offers two routes:
- **Copy** into a library of the targeted kind (movie/TV or mixed-content ones;
  the plugin's `.strm` card library is never offered, a library containing any
  DVR root is offered when it supports the targeted kind — retention to weigh),
  folder pre-filled "Title (Year)", editable file name ("SxxExx" episode naming
  for the series-fiche case). The copy is **size-verified, idempotent** (already
  copied = skipped; multiple recordings = "(2)…" suffix) and **never
  destructive**: the original stays in place (repo invariant) — the
  `llmai-regularized` tag marks success and the library scan is triggered
  client-side automatically. **Then**: delete the original file(s) from the
  recording folder yourself — Emby removes the old item at the next scan (the
  instruction is only shown on full success).
- **Convert in place** (series items in the DVR recordings path whose folder
  carries `tvshow.nfo`): rename the folder to "Title (Year)" (name/year editable —
  default: fiche, else air year), the video and the `.nfo` alike ("(2)…" suffix
  for multiple recordings), `poster.jpg` to "Title (Year)-poster.jpg",
  **rewrite the `.nfo` with a `<movie>` root** (an `<episodedetails>` root would
  make the work re-import as an Episode — the rewrite also preserves the EPG
  metadata, often the only source for a work absent from TMDB) and **opt-in**
  deletion of `tvshow.nfo` (the series anchor — the only deletion in the flow,
  never the media). "Recording in progress" guard (exclusive open) and a
  **rollback journal**: any failure restores the initial state; the
  `llmai-regularized` tag is set and the library scan triggered. In both flows
  (copy and conversion), the item's primary image (a DVR recording's EPG
  poster) is also written as a canonical `poster.jpg` in the target folder —
  the re-imported work keeps its poster (best-effort, idempotent; a remote
  URL is requested from Emby's own image endpoint, never the guide's host).

The **Ignore** button sets the `llmai-cross-kind-ignored` tag (the entry leaves
the queue; a "Show ignored entries" checkbox lists them again, "Stop ignoring"
restores them) — handy for a genuine series not yet in TVDB/TMDB (e.g. "Le
téléjournal", a new edition a few weeks old). No config flag: the endpoints are
admin-only.

Field notes: the copy runs as the `emby` user — the target library must be
**writable by it** (`chgrp emby <folder> && chmod g+w <folder>` or
`setfacl -m u:emby:rwx` + default ACL for inheritance of new subfolders); a
non-blocking warning flags a destination inside the DVR recordings folder (subject
to Emby's retention) or outside any library; in-place conversion stays under DVR
retention (a warning is displayed). See [Components](#components)
(`CrossKindApiService.cs`).

### AI genre translation (GenreCleaner)

**Admin** section of the config page (**Analyze** button → proposals → **Apply**).
No dedicated flag: analysis and writing are admin-only (they spend LLM tokens and
modify another plugin's config). Full details:
[AI genre translation (GenreCleaner)](#ai-genre-translation-genrecleaner).

### LLM chat (admin)

- (v2.9.0: no more `ChatEnabled` — the chat lives in the **💬 Live** tab of the
  config page, which is admin-only like the page itself.)
- `ChatMemoryEnabled` (bool, default `false` — opt-in) — chat conversation memory:
  persisted sessions, lazy summarization, "Resume" button. See
  [Conversation memory](#conversation-memory).
- `ChatActionBudget` (int, default `10`) — chat action budget **per turn**
  (all surfaces combined: cards, timers, tags, collection, playlist, run,
  remediation). `0` = read-only chat. `ChatActionConversationCap` (int,
  default `30`) — cumulative cap per conversation. Since v1.13.30,
  `run_tonight_run` and the remediation tools (`stop_session`, `trigger_task`,
  `send_message`) are **always proposable**: the chat's approval card replaces
  the config opt-in (v1.13.30 removed `ChatTonightRunEnabled`). See
  [Chat action layer](#chat-action-layer).
- `ChatPromptsEnabled` (bool, default `false` — opt-in) — enables the chat tool
  `plugin_prompts` (read + write-proposal for the five configuration prompts).
  Writing is **two-phase**: serialized proposal, then applied when the admin clicks
  "Approve" on the diff card. The editing contexts (dropdown modes) stay read-only
  without this flag. See [Prompt editing from the chat](#prompt-editing-from-the-chat).
- **Library-identification tools (v2.21.0, admin only)** — audit/fix the server's
  Emby identification from the chat: `identify_list` (read-only — items awaiting
  identification: `llmai-needs-review`, `llmai-not-found`, id-less orphans; items
  awaiting validation: natively identified never audited, DVR roots first),
  `identify_resolve` (read-only, dry-run of the full cascade in observation mode —
  winning candidate with its proof, rejected candidates with reasons, EPG truth
  provenance; also runs on non-orphan items to audit or fix an already-applied
  fiche; capped at 10 per conversation), `identify_propose` / `identify_undo`
  (two-phase — Approve/Refuse card with **side-by-side posters**, server-computed
  proof, exact before/after diff, anti-TOCTOU re-validation of fiche ids at
  execution) and — after a successful approval, except on cross-kind items — the
  **"Refresh missing metadata (exclude images)"** button (v2.21.1: `QueueRefresh`
  `FullRefresh` without image replacement, zero LLM, outside the action budget).
  See [Chat-driven library identification](#chat-driven-library-identification-v2210).
- `ExternalChatEnabled` (bool, default `false` — opt-in) — **external chat for a
  companion app** (standalone Python script shipped in
  [`chat-external/`](../chat-external/), on the same host, behind its own login): `POST
  /Plugins/LLMAI/ChatExternal` (one chat turn for a resolved Emby user) and `POST
  /Plugins/LLMAI/Show` (projects an item's detail page on that user's active Emby
  client — `DisplayContent` command, toast fallback). Gates: **loopback-only requests
  without X-Forwarded-For** (the companion app calls Emby directly), dedicated secret
  `ExternalChatSecret` (constant-time compare, generated/copied from the config page),
  user allowlist `ExternalChatUsers` (Emby usernames — administrators are always
  refused). Read-only over the media library (no action tools over it, no
  audit); all content is filtered by the
  resolved user's **parental policy** and navigation only targets THEIR session.
  Conversation memory reuses `chat_memory.json` (key = resolved user). The app also
  ships the **`client_command`** tool (non-destructive commands on the user's active
  client: projection, play/pause/stop, volume, playback status `playback_status` —
  position, remaining time, active tracks, `series_id`/`season`/`episode` of what
  plays, time skips `seek` — approximate (the
  server-known position lags a few seconds) and confirmed by RE-READING
  the reported position (~12 s max, early exit as soon as confirmed):
  an unconfirmed skip becomes an explicit error rather than a phantom
  success — some clients ignore the skip command even when it is
  correctly sent (v2.6.1), pause/resume/stop `pause`/`unpause`/`stop` —
  confirmed by re-reading the reported state (`IsPaused`, end of playback):
  unconfirmed → explicit error, never a phantom success; an `unpause` with
  no pause in progress is honestly refused ("nothing to resume") instead of
  falsely confirmed (v2.6.2, v2.6.4),
  identified controller — every playback command carries `ControllingUserId`
  = the server's first administrator (aligned with Emby.ComSkipper,
  silent fallback to the chat user if no admin exists); validated in
  production on a native TV app over HLS remux delivery: consecutive
  jumps confirmed by the client within ~5-10 s, the player downloading
  the segment matching the exact target (v2.6.3), confirmed fallbacks —
  an unconfirmed direct skip is retried by replaying the SAME item
  straight at the target position (`PlayNow` + `StartPositionTicks`,
  jumps ≥ 30 s), re-verified by read-back; an unconfirmed stop is retried
  through `GoHome` navigation, which closes the web player — the client
  reports the stop itself; these fallbacks never touch `pause` or
  `unpause` and trigger ONLY on direct-command failure: clients honoring
  the direct commands never see them (v2.6.4), launching
  `play_item` — movie or
  episode; a series/season starts at its next unwatched episode (the client does
  not expand a series id), next episode `play_next` — "skip to the next one"
  during playback, confirmed by RE-READING what the client actually plays:
  if the library holds duplicate occurrences — two DIFFERENT episodes under the
  same (season, episode), e.g. one series spread over two folders — the client
  plays the primary twin of the requested number (verified on Android TV client
  3.5.55); the plugin therefore announces the client's truth rather than its
  prediction, and a switch unconfirmed within ~6 s becomes an explicit error
  instead of a phantom success (v1.13.25–26), subtitle on/off
  `set_subtitle_track`
  and audio track change `set_audio_track` — off, language, or track index; short
  toast only after a successful track switch) and the **`record_program`** tool
  (voice DVR recordings — reservation with no effect, timer created on PIN
  confirmation with the 4-digit code generated server-side and delivered
  out-of-band, 15-min lockout after 3 wrong codes, per-day quota counted at
  effect only; opt-in `ExternalChatRecordingsEnabled` + dedicated list
  `ExternalChatRecordingUsers` + quota `ExternalChatRecordingMaxPerDay`,
  default 3; the "⏳ To confirm" bucket line is displayed with the code in
  the user's language, v1.13.23–24). Its page offers **voice dictation 🎤** (Chrome/Edge —
  HTTPS required outside localhost). See
  [`chat-external/README-EN.md`](../chat-external/README-EN.md)
  (French: [`chat-external/README.md`](../chat-external/README.md)).

### Reflective memory (experimental)

Three opt-in flags (see [Reflective memory](#reflective-memory)):

- `DecisionLogEnabled` (bool, default `false`) — journals every emitted reco with its
  LLM **reason** and the run's **candidate menu** (`decisions.json` + `run_pool.json`),
  and freezes ephemeral EPG metadata (`epg_snapshot.json`). Double-writes the classic
  feedback-loop RecoLog journal (which still reads it).
- `PlaybackTelemetryEnabled` (bool, default `false`) — journals every finished
  playback (`playback.json`): watched percentage when the client reports it
  (instant rejection < 5 %, abandon 5–50 %, validated content > 80 %) and
  **title + series name frozen at playback time** — the key to the analysis'
  cascade join (v2.7.2: a reco's recorded episode counts as consumption; an
  activated `.strm` card is a distinct positive signal).
  **Enriched profile v2.14.0**: normalized genres + rating, year, type,
  position in the series, playback start, method, audio/subtitle languages,
  session ids — all frozen at playback time (the DVR item often vanishes
  before the weekly analysis).
- `MemoryCardEnabled` (bool, default `false`) — weekly task (Sunday 4:40): the LLM
  rewrites its **memory card** (~250 words, `memory_card.json`, versioned, 4 previous
  versions kept); when active, the card REPLACES the classic feedback-loop directive
  in the prompts. The card steers **how** to recommend, never whether to recommend
  at all — any stop order it contains is void (v2.7.3). Admin-editable on the
  configuration page.
  **Limit: the card belongs to the household.** One text, written from every
  user's events and re-injected as-is into each user's prompt (per-user "AI
  Tonight" included): it does not tell profiles apart. With very different
  profiles (children and adults), leave it disabled — the classic loop's
  per-user directive (`RecoFeedbackEnabled`) then applies. Parental control and
  the "already watched" guard stay applied per user, card on or off.

---

## Optimizing the plugin

The plugin works with just an AI key, but its results — above all recording
identification — depend on the **sources it can reach**. Each addition below is optional
and independent. The **Test** button on the configuration page validates each one before
you rely on it.

| Addition | What it changes | Where to set it |
|---|---|---|
| **TMDB key** | Multilingual search, id validation, complete entries. Without it, entries stay thin and several identification steps depend on it. | [API keys](#api-keys) (`TmdbApiKey` or `TMDB_API_KEY` variable) |
| **SearXNG** (self-hosted web search) | Finds paraphrased titles no catalog knows (identification step S3), confirms or rejects a doubtful candidate, and feeds the chat's `web_search` tool. Without it, step S3 cannot run (falls back to Ollama cloud search if a key exists). | `SearXngUrl`, `SearXngEngines` (optional), `OrphanSearXngEnabled` — see [Orphan recording identification](#orphan-recording-identification) |
| **TVDB key** | Proposes series ids that are then validated through TMDB; enables the chat's `tvdb_search` tool. | [API keys](#api-keys) (`TvdbApiKey` or `TVDB_API_KEY`) |
| **Several AI servers** | Automatic switch if a service is down or out of quota; an online and a local model can complement each other. | [LLM backends](#llm-backends) (priorities) |
| **Native downloaders unchecked on the DVR library** | **Advanced option — by default, let Emby do it** (the plugin adds to Emby, it does not replace it). Checked: Emby provides all the metadata (studio, cast, crew…), at the risk of rare wrong entries. Unchecked, with TMDB, SearXNG and TVDB in place: the plugin identifies on its own from the TV guide, more reliably: it finds the right id and only fills empty fields (description, genres, poster, year); the rest (studio, cast, crew) is only retrieved by Emby if its downloaders are checked on the library: check them, then refresh the missing metadata (Emby's menu, or the refresh button on the admin chat's identification card). Always **checked** on permanent libraries. | Library settings in Emby; see the recommendation in [Orphan recording identification](#orphan-recording-identification) |
| **GenreCleaner and Classification Mapper** | A shared vocabulary for genres and age ratings: fairer comparisons between the guide and the library. | [AI genre translation](#ai-genre-translation-genrecleaner), [Official ratings](#official-ratings-classification-mapper) |

### Points of attention

- **SearXNG** must be installed by you. Its interface must accept the JSON format
  (otherwise the test returns an explicit 403 refusal). `SearXngEngines` forces specific
  engines; empty, the instance uses its general surface. The **Test SearXNG** button
  lists the engines that actually answered.
- **Save keys before testing**: the Test buttons reread keys from the *saved*
  configuration; save the page before testing a new key.
- **"Excellent" identification** assumes every source is plugged in (TMDB, SearXNG, TVDB)
  and at least one AI server; each missing source disables a step or weakens a judge.
- **Local model**: a graphics card with at least 8 GB of memory is the practical
  minimum; below that, prefer an online service first (see [LLM backends](#llm-backends)).

---

## Components

| File | Class | Role |
|---|---|---|
| `Plugin.cs` | `Plugin : BasePlugin<PluginConfiguration>, IHasWebPages, IHasThumbImage` | Entry point. Name `LLM_AI`, Id `e7d3…2e60`. Registers web pages (config, recommendations, i18n). Version driven by `<AssemblyVersion>` in the `.csproj`. |
| `PluginConfiguration.cs` | `PluginConfiguration` (+ `LlmBackend`, `LlmProvider`) | All persisted config + multi-source backends. |
| `LlmScheduledTask.cs` | `LlmScheduledTask : IScheduledTask, IConfigurableScheduledTask` | Global (admin) scheduled task: produces **Series / Movies** recos by scanning the EPG, applies the already-owned guard (`EnrichWithLibrary` on the merged payload), stores them in `Recommendations`, sends the detailed "N new recos" bell (per-item title/year/channel/LLM reason list, v2.20.0; opt-out `NotifyRecommendationsEnabled`, v2.5.0) and the failure notification (admins, unconditional). Delegates orchestration to `LlmRunner`. Daily default 3:10 AM; goes through the `LlmTaskGate` around its agent runs. |
| `LlmTaskGate.cs` | `LlmTaskGate` (static class) | **Concurrency gate for scheduled LLM tasks** (v2.2.1): at most `LlmMaxConcurrentTasks` simultaneous runs (default 1) — a task arriving at a full gate waits (instant wake on release, no polling) then proceeds, no nightly pass is lost; a cancelled waiter leaves the queue without consuming a slot. Outside the gate: chat, Tonight, audit (interactive — timeout → next-backend fallback chain). Capacity re-read on every pass: config changes apply without restarting. Used by `LlmScheduledTask`, `RecoAnalysisTask` and `MemoryTask`. |
| `TonightApiService.cs` | `TonightApiService : BaseApiService` | **Per-user, on-demand** HTTP endpoint `GET /Plugins/LLMAI/Tonight`. Thin HTTP layer: resolves the user then delegates to `TonightService`. |
| `TonightService.cs` | `TonightService` (internal) | **Shared generation** for "Watch tonight": taste profile, unwatched recordings, **upcoming recordings** (already-scheduled timers, self-describing "do not re-program" block, window identical to `epg_tonight`, v2.7.0), library reserve, binge-ready series (opt-in, `BingeNotified` anti-spam gate), LLM run, enrichment, watched-guard (marks already-watched reruns `watched=true` — per-user `BuildWatchedIndex`), **per-user cache** (static, shared by endpoint + login). **Single-flight** (v2.19.0): at most one production run per user — in-memory in-flight registry (`GenerateTonightAsync` wrapper + `GenerateTonightCoreAsync`), a second trigger **joins** the running result (10-min TTL; explicit `refresh=1` included), sources logged (`login`/`page`/`chat`/`scheduled`). Used by `TonightApiService`, `TonightLoginService`, `TonightPreProduceTask` and the chat tool `run_tonight_run` (ephemeral session directives + chat origin, v1.13). |
| `AutoProgrammer.cs` | `AutoProgrammer` (internal) | Auto-programming: creates the Emby timers (SeriesTimer / single Timer) for the **record bucket** — recos to record not owned / not already scheduled / outside drop list. Server-side port of the "Schedule" logic from `recommendations.js`. `ProgramOneAsync(Reco, …)` (returns `OneOutcome`) shared with the Activate endpoint. |
| `StrmLibraryGenerator.cs` | `StrmLibraryGenerator` (internal) | `.strm` library: writes a `.strm`+`.nfo`+poster card per record-bucket reco, `.llmai_reco` cleanup, TMDB poster download (retries with the "on <channel>" suffix stripped when the full title has no match). Poster fallback: **copies the EPG program's Primary image** when it is a local file (Emby disk cache); a remote URL is requested from **Emby's image endpoint** (the image's remote host is never contacted) — the embedded default poster is applied instead. Each guard's reason is logged. The `.nfo` `<plot>` starts with the **native EPG overview** (original language) then the enrichment in the user's language; adds **External IDs** `<tmdbid>`/`<imdbid>`/`<tvdbid>` when available (TMDB/IMDb/TVDB deep links) and the **`<mpaa>` classification** (EPG rating normalized through the Classification Mapper — natively parentally-filtered listings, v1.13.18.0). |
| `ActivateApiService.cs` | `ActivateApiService : BaseApiService` | `GET /Plugins/LLMAI/Activate` endpoint (`[Unauthenticated]` DTO): programs a single reco, notifies by toast + has Emby delete the card on success (v1.12), then streams `recording_activated.mp4`. Gated by `StrmSecret` + **asynchronous permission gate** (v1.13.11.0: reader identified via session without `EnableLiveTvManagement` → timers of this activation cancelled + dedicated toast). |
| `ActivateFeedback.cs` | `ActivateFeedback` (static) | .strm card feedback (v1.12): Emby toast to the session playing the card (session found by .strm path, `DisplayMessage`), card deletion THROUGH EMBY (`FindByPath` → `DeleteItem`, delayed ~60 s, success only), duplicate-suppression cache (5-min TTL) for the multiple GETs of a single playback. |
| `PermissionGate.cs` | `PermissionGate` (static) | User permission gate (v1.13.11.0): resolves the user (request token or playing session) and reads their Emby policy **live** (never cached, no plugin-owned accounts). `CanRecordLive` = `EnableLiveTvManagement`; `CanWatchLive` = `EnableLiveTvAccess` (v1.13.12.0). Library-candidate filtering by media library access (`FilterAccessible`, v1.13.12.0) and by parental control (`FilterParental`/`IsParentallyAllowed`/`IsEpgAllowed` — `MaxParentalRating` limit, `BlockUnratedItems`, tag block/allow lists, v1.13.15.0). Targeted cancellation of timers created by an activation (`CancelCreatedTimers` — only ids missing from the pre-existing capture). |
| `AiTagger.cs` | `AiTagger` (static) | `AI Tonight` / `AI Delete` tag tagging: `AddAsync` / `RemoveAllAsync` via `UpdateToRepository` (also removes the legacy genre of the same name — v1.13.3 migration). |
| `AiTonightCollectionManager.cs` | `AiTonightCollectionManager` (static) | `AI Tonight` collection: `EnsureAsync` (find-or-create BoxSet, **additive cumulation v1.13.18.0** — adds missing items with dedup, a zero-reco run is a no-op, daily reset by the 3 a.m. task) + `ClearAsync` via `ICollectionManager`. |
| `AiTonightCleanupTask.cs` | `AiTonightCleanupTask : IScheduledTask` | Daily 03:00 cleanup: removes the `AI Tonight` tag (+ legacy genre, migration) + empties the collection (always active). Also hosts the daily disk probe ("AI Delete" tag pass, opt-in). |
| `RecordingDiskManager.cs` | `RecordingDiskManager` (static) | Recordings-disk threshold: DVR root resolution (**plural only, v2.18.0 — the singular form is deleted from the code**), "below threshold" gate (**multi-volume**: every volume measured and deduplicated, one full volume alone suspends, fail-open), "AI Delete" tagging pass (clear-first, watched only, **all roots**, oldest first, ×1.2 target) + notification to administrators (v2.4.7 — admin action, link also rides the description). |
| `RecoAnalysisTask.cs` | `RecoAnalysisTask : IScheduledTask` | Weekly analysis (Sunday 04:10, opt-in `RecoFeedbackEnabled`) of the feedback loop: correlates the reco/rejection log with actual watch history (C# + `IUserDataManager`), has the LLM (`RunSynthesisAsync`, tool-less) produce a per-user directive persisted in `PromptDirectives`. Goes through the `LlmTaskGate`. See [Feedback loop](#recommendation-feedback-loop). |
| `RecoFeedback.cs` | `RecoFeedback` / `RecoLogEntry` / `RecoDirective` (internal) | Feedback-loop helpers: rolling `RecoLog` journal (parse/persist/prune), `PromptDirectives` (parse/persist/truncation), re-injected prompt blocks (per-user for Tonight, merged for the record task). |
| `DecisionStore.cs` | `DecisionStore` / `DecisionEntry` / `RunPool` / `PlaybackEntry` (internal static) | Reflective-memory stores: `decisions.json` (one entry per emitted reco, with its LLM reason and the card version in effect `mv`), `run_pool.json` (the candidate "menu" submitted to each run — tells a bad reco from a ranking error), `playback.json` (`PlaybackWatcher` telemetry). Static run context (`BeginRun`/`EndRun`/`ActiveRunId`) linking the global `get_emby_info` tool to the current run; readers `ParseAllDecisions/Pools/Playback`. 30-day retention, capped, fail-open. |
| `PlaybackWatcher.cs` | `PlaybackWatcher : IServerEntryPoint` | Telemetry observer: hooks `ISessionManager.PlaybackStopped`, writes one `playback.json` entry per finished session (item, user, actual duration, watched fraction, source library/.strm/direct, channel, client, device, **title + series name frozen at playback time** — v2.7.2, the key to the analysis' cascade join; **enriched profile v2.14.0**: GenreCleanerMap-normalized genres + ClassificationMap-normalized rating + year + type + position in the series (id/season/episode) + playback start time (captured on `PlaybackStart` — the start slot replaces the stop slot in the analysis) + play method (DirectPlay/DirectStream/Transcode) + audio/subtitle languages (VF/VO signal) + session ids, all FROZEN — the DVR item often vanishes before the weekly analysis). Opt-in `PlaybackTelemetryEnabled` checked on every event; the live percentage is derived at analysis time via `EpgSnapshotStore`. Best-effort, never affects playback. |
| `EpgSnapshotStore.cs` | `EpgSnapshotStore` / `EpgSnapshotEntry` (internal static) | EPG snapshot (`epg_snapshot.json`, 90-day retention): freezes ephemeral metadata as soon as the program is submitted to the LLM (title, synopsis ≤ 300, channel, **air duration** = live-percentage denominator, GenreCleanerMap-normalized genres, year, series/movie flags) and at timer creation (`AutoProgrammer` → `MarkTimer`). An aired program vanishes from Emby: without the snapshot, everything we knew is lost. |
| `MemoryCard.cs` | `MemoryCard` / `MemoryCardData` (internal static) | Reflective memory card (`memory_card.json`): current version + **immutable history of the 4 previous versions** (anti-drift counterweight), 3000-char cap (v2.7.2 — high enough never to truncate the Strategies section), fail-open (LLM failure → previous card kept). `BuildInjectionBlock`: the "ASSISTANT MEMORY" block re-injected into prompts when `MemoryCardEnabled` — **replaces** the classic feedback-loop directive (transparent fallback otherwise); frames the card's authority (v2.7.3): it steers the way to recommend, **any stop or withdrawal order it contains is void**. |
| `MemoryTask.cs` | `MemoryTask : IScheduledTask` | Weekly revision (Sunday 4:40, opt-in `MemoryCardEnabled`): **100% C# join** of the week's events (decisions × telemetry through the **item id / live window / title-series cascade** — v2.7.2, a reco's recorded episode or its activated `.strm` card counts as consumption × **card-version calibration** `mv` × pool-discarded candidates × watched-without-reco × playback slots × **genres actually watched** — v2.14.0, behavioural mirror of the taste profile, normalized genres frozen in the telemetry + backfill of older entries when the item survives), then **one tool-less LLM call** rewrites the card (carrying the current one forward, imposed sections, weak/strong signal nuance, MISSION rule v2.7.3 — no stop orders, pivots only, ≤ 250 words). Goes through the `LlmTaskGate`. See [Reflective memory](#reflective-memory). |
| `ChatMemoryStore.cs` | `ChatMemoryStore` / `ChatMemorySession` (internal static) | Chat conversation memory (`chat_memory.json`, per user, 5 sessions / 30 days): verbatim turns (compacted to the last 6 after summarization), session summary (≤ 1500 chars). `BuildInjectionBlock`: previous session summary + last exchanges, appended to the chat workflow (throwaway — the next summary replaces it). Opt-in `ChatMemoryEnabled`. See [Conversation memory](#conversation-memory). |
| `ChatActions.cs` | `ChatActions` (internal static) | **Chat action layer** (v1.13): 11 two-phase tools (`record_program`, `create_card`, `tag_ai_tonight`, `collection_add`/`_remove`, `playlist_add`/`_remove`, `stop_session`, `trigger_task`, `send_message`, `run_tonight_run`) reusing the plugin's primitives — a proposal is deposited (frozen tool+arguments pending in `ChatActionStore`) then executed on approval via the `ChatAction/Approve` endpoint (v1.13.29; remediation + run always proposable since v1.13.30 — the card replaces the config opt-in); per-turn + per-conversation budget (consumed at execution, all-or-nothing batches), "one chat run at a time" gate, added-items trace (the only removable ones), workflow block (budget + two-phase protocol), visual trace of successful actions (Emby toast + `TurnActions` label sent to the page — v1.13.1/v1.13.4). **v2.21.0**: the four identification tools (`identify_*`, see `ChatIdentifyTools.cs`) share this layer (budget, two-phase). See [Chat action layer](#chat-action-layer). |
| `ServerRemediation.cs` | `ServerRemediation` (internal static) | **Server remediation primitives** (v1.13.30): stopping an active session's playback (PlaystateCommand Stop), triggering a scheduled task (`QueueScheduledTask`, hidden tasks excluded for the chat path), sending an Emby message to a user (persistent inbox notification or OSD toast). Single business code for two callers: the chat action tools (two-phase, card) and `system_audit` (direct path gated by `AuditRemediationEnabled`, historical JSON shapes preserved). |
| `ChatActionStore.cs` | `ChatActionStore` / `ChatPendingEmbyAction` (internal static) | **Pending action-proposal store** (v1.13.29, two-phase): frozen tool+arguments pending deposited by the chat tools, collected into `ChatResponse.PendingActions` (the page's "Approve / Refuse" card), consumed single-use by the `ChatAction/Approve` endpoint (user+session binding, 10-min TTL, 10 proposals/session cap, in-memory only — a restart clears pendings, nothing destructive). **v2.21.0**: the pending can carry a **visual diff** (`ChatActionDiffInfo` — side-by-side posters, recomputed proof, before/after) rendered on the identification card. See [Chat action layer](#chat-action-layer). |
| `ChatIdentifyTools.cs` | `IdentifyListTool` / `IdentifyResolveTool` / `IdentifyProposeTool` / `IdentifyUndoTool` (`ILlmTool`) | **Admin-chat identification tools** (v2.21.0): list of items awaiting identification/validation (tags + orphans + natively identified never audited), observed dry-run of the `OrphanResolver` cascade (10/conversation cap, proof snapshots frozen in a server cache keyed `itemId` + `tmdbId`) and two-phase cards — **server-built visual diff** (`ChatActionDiffInfo` carried by the pending: side-by-side posters, recomputed proof, before/after, non-blocking hints, frozen `expected_tmdb`/`imdb`/`tvdb` ids re-checked anti-TOCTOU at execution) and the removal card (ids/tags/locks + possible EPG restoration). Admin-only (`ParentalUser == null`), the first two read-only. See [Chat-driven library identification](#chat-driven-library-identification-v2210). |
| `ChatContexts.cs` | `ChatContexts` / `ChatContextDef` (internal static) | **Chat editing contexts** (v1.13.8): five dropdown modes (one per editable prompt). `BuildBlock` injects at EVERY turn: the mode's editing guide (prompt role, invariants, drafting conventions), the prompt's CURRENT text re-read from config (read-modify-write source of truth) and the server-resolved target language. Also carries the `CommonRules` (```text delivery channel, read-modify-write, drafting conventions, languages, saving, exclusive mode) appended at the end of the block. The page list and `context_id` validation both derive from the `All` registry (one entry = one mode). See [Prompt editing from the chat](#prompt-editing-from-the-chat). |
| `ChatPromptStore.cs` | `ChatPromptStore` / `ChatPendingAction` (internal static) | Pending-modification store (`chat_pending.json`, 10-min expiry, one per conversation, per user). `TakePagePending` (collects the diff card for the turn), `PeekPagePending` (peeks without consuming — nudge net), `Consume` (approval: removes the action if it exists, has not expired, belongs to this user AND session). |
| `BackendOrder.cs` | `BackendOrder.MoveToFront` (internal static, pure) | **Admin chat LLM choice** (v2.24.0): moves the backend whose `Model` matches (case-insensitive) to the front; the others keep their relative order, so the fallback stays the configured one. No backend is added, and a name absent from the enabled backends leaves the list unchanged (Warn). Applied in `LlmRunner.RunChatAsync` (`preferredModel` parameter, fed by `ChatRequest.Backend`) right after `ResolveBackends`; only `POST /Plugins/LLMAI/Chat` sets it — the external chat, Tonight, the audit and scheduled tasks follow the config. The menu list comes from `GET /Plugins/LLMAI/ChatBackends` (admin, model names only, no URL or key); the page sends the choice every turn and does not remember it. |
| `ChatPromptsTool.cs` | `ChatPromptsTool : ILlmTool` | Chat tool `plugin_prompts` (v1.13.8, opt-in `ChatPromptsEnabled`): `list`/`get` (read the five fields) and `set` — **two-phase**: validates (field whitelist, 8000-char cap, non-empty text, field = active mode) then serializes the proposal into `ChatPromptStore`; the write happens only on the "Approve" click (endpoint `POST /Plugins/LLMAI/ChatPrompt/Approve`, deterministic C#) — the LLM has NO direct write path. Divergence warning (lexical overlap < 25 %) carried by the diff card. See [Prompt editing from the chat](#prompt-editing-from-the-chat). |
| `OrphanIdentifyTask.cs` | `OrphanIdentifyTask : IScheduledTask` | Daily 04:00 identification of orphan library items (no IMDb/TMDB/TVDB id — completed DVR recordings imported into a library): discovered via `ILibraryManager.GetItemList` (Movie/Series), resolution delegated to `OrphanResolver` (SB→S0→S1→S2→S3), tags `llmai-identified`/`llmai-needs-review`/`llmai-not-found`, retry needs-review (not-found frozen), dry-run. **Title exclusion at the top of the pass** (`OrphanExcludedTitles` — an excluded item costs no call and no tag); **deferred EPG truth from the store** feeding the movie fallback of series (v2.16.3). See [Orphan identification](#orphan-recording-identification). |
| `OrphanResolver.cs` | `OrphanResolver` (internal class) | **Shared resolver** (04:00 task + `RecordingWatcher`): audit of an id written by Emby (synopsis judge — match → locks+tag, mismatch → ids removed + back to EPG state + pipeline resume; **mute fiche without corroboration** (empty overview + non-equal title + incompatible year) → same path as a mismatch, v2.18.0 — a fiche with an equal title or a compatible year stays deferred, an LLM backend failure always stays deferred), audit of tagged items that received an id in the meantime (`OrphanAuditTaggedIds` — match → identified tag, mismatch → needs-review flag with **ids kept**, translated titles invisible to the lexical guard), **SB** library anchoring (same-named sibling folder ± year carrying a card — candidate #0, the user's curation, dedicated series year rule), **S0** native Emby search (`IProviderManager.GetRemoteSearchResults`, option `OrphanEmbyFirstPass`) → S1 (multi-language TMDB, Emby date marker = soft year + year cascade) → S2 (LLM, IMDb/TMDB/series-TVDB ids) → S3 (SearXNG, IMDb and TMDB ids from URLs), common acceptance gate (year + lexical guard + `JudgeSynopsisMatchAsync`, mandatory corroboration on id-based paths without a comparable synopsis) **followed by the "card already carried" gate** (same-title carrier → pass + duplicate log; divergent title → EPG-vs-carrier judge arbitration, reject out of caution otherwise; already-carried id conflict → reject), non-destructive apply + add-only locks, poster via `SaveImage`. **v2.20.21**: **weak-arm web judge** — year-only corroboration without a title match or comparable synopsis: a SearXNG search shared across the stages (`WebEvidenceContext`, anchored by exact title key after stripping site suffixes, never containment) confirms the candidate, refutes it (S3 resumes over the same results) or leads to `llmai-needs-review` (never a silent freeze). **v2.20.22**: **path-year fallback** (`ExtractEmbyPathYear` — the path's `(xxxx)` year per Emby naming conventions when neither the EPG truth nor `ProductionYear` carries a year, never overwriting). **v2.21.0**: chat paths `ResolveForChatAsync` (cascade + collected trace, no writes) / `UndoForChatAsync` (ids/tags/lock removal + possible EPG restoration) and `ApplyAsync(replaceIds, forceIdentifiedTag)` parameterized (chat = cleaning replace; nightly pass bit-identical). |
| `RecordingWatcher.cs` | `RecordingWatcher : IServerEntryPoint` | Validation when each DVR recording finishes (`ILiveTvManager.RecordingEnded` + `ILibraryManager.ItemAdded`, opt-in `OrphanValidateOnRecordingEnd`, toggle without restart): freezes the **EPG truth** into `recording_validate.json` (`RecordingValidateStore`, EpgSnapshotStore pattern) **before** Emby's identification can overwrite the synopsis, background loop (~3 min after import) → `OrphanResolver` with the truth; **title-exclusion guard before any audit** (same list and contract as the 04:00 pass, v2.20.20 — no call, no tag, store entry frozen with its deferred truth); DVR membership tested against **all** recording roots (distinct movie AND series roots, v2.18.0); an episode whose series was never processed by the plugin **relays its frozen truth to its series audit** (Emby ids are not proof of an audit), the entry stays frozen as deferred truth for the 04:00 pass; dry-run honored, best-effort. |
| `DefaultImageApplier.cs` | `DefaultImageApplier` (static) | Sets a standardized default image (embedded resource): `default_poster.jpg` (400×600 portrait) on the `AI Tonight` collection (BoxSet) and on the "AI Tonight" playlists (public + per-user private), `default_library.jpg` (640×360 16:9) on the `.strm` library root (CollectionFolder). Idempotent (only if no `Primary` image yet). |
| `AiBadgeEnhancer.cs` | `AiBadgeEnhancer : IImageEnhancer` | **Serve-time** badges on EPG images (overlay — stored artwork is never modified): **green chip + sparkle** for AI suggestions from the record bucket, **yellow chip without icon** for **already-owned** content — movies by name, series episodes **at episode level** (season/episode number, then episode title; owning a series does not badge all its airings, conservative series-level fallback when the EPG carries no numbering). Reuses the `Norm` matching; library names + episode keys cached 10 min. Drawn with SkiaSharp (bundled with Emby), **cache key per state AND per item** (a series' episodes share the same guide artwork — one episode's badge must not leak onto the others), copy-of-original fallback, never throws. Auto-discovered by Emby's assembly scan. |
| `AiBadgeRegistry.cs` | `AiBadgeRegistry` (static) | Registry of programs suggested by the nightly task: replaced on each run (`ApplyRecos`, record-bucket filters), persisted as `AiBadgeProgramIds`, lazy reload on first `Supports` (the plugin ctor never touches `Configuration` — `AssemblyFilePath` is only set after construction). |
| `AiIdentifySearchProvider.cs` | `AiIdentifyMovieSearchProvider` / `AiIdentifySeriesSearchProvider` (+ `AiIdentifySearchCore`, `AiIdentifyLibraryArmer : IServerEntryPoint`) | **Assisted "Identify" search** (v2.23.0): two providers wired to Emby's native **Identify** dialog (movie + series, `POST /Items/RemoteSearch/Movie|Series`) — phase A0 typed ids resolved by TMDB to the top, phase A TMDB list search **without a year filter** (v2.4.4 doctrine; stops at the exact title) with the MCC bridge via `LookupMetaMultiLangAsync`, phase B S2-mirrored `LlmRunner.ResolveIdsAsync` backup (25 s budget, ≤ 2 re-reads — exact guide title OR corroborated typed year; the LLM's year alone is worthless), phase C S3-mirrored web backup (SearXNG → ids extracted from web results → capped TMDB re-reads (3), 8 s budget; **web anchoring = proof (v2.23.1)** — a result carrying the guide's title (exact S3 key) serves its fiche even when the work's title differs — the "La dernière séance de Freud" case: no queryable database carries the Quebec title; unanchored web fiches are served unproven AT THE TAIL instead of dropped; the LLM arm stays strict; without `SearXngUrl`: silent skip), evidence ranking (exact > web anchor > year > TMDB order/unproven web), 24 h cache (anchor preserved). Provider deliberately **inert for automatic metadata** (empty `GetMetadata` — required by the server enumeration, never consulted). Armer `AiIdentifyLibraryArmer`: the dialog of an existing item only consults providers enabled in its library — "LLM_AI" is idempotently armed in every library (Movie/Series TypeOptions, native `CollectionFolder.UpdateLibraryOptions`) at startup (+2 min) and on `ItemAdded` (10-min bound), disarmed when the toggle/key disappears. Writes nothing: Emby's native Apply writes ids + refresh (lifting the locks — native behavior, the user is authoritative). See [Assisted "Identify" search](#assisted-identify-search-emby-identify-dialog). |
| `I18n.cs` | `I18n` (static) | Server-side i18n (C#): inline FR/EN dictionaries + language resolution (`ResolveMetaLangKey` metadata / `ResolveDisplayLangKey` UI) + `ToTmdbLang`/`ToLangName`. Localizes scheduled tasks and, since v1.15.0.2, the strings shown in the admin chat and the configuration page (cards, details, endpoint errors). |
| `I18nOverlay.cs` | `I18nOverlay` / `I18nOverlay.Snapshot` (internal static) | **Community overlay** loader (v1.16.0, file `LLM_AI_i18n.json` — mtime-throttled re-read, no restart): `server`/`ext` families validated **per key** (placeholder `{n}` + HTML tag multiset vs EN natives; `ext` = plain text, `{n}` rules only) + the `web` slice served raw (validated client-side at merge); immutable snapshot swapped by reference, authoritative fr/en patches, unknown/invalid keys skipped + logged, load summary. |
| `I18nApiService.cs` | `I18nApiService : BaseApiService` | i18n endpoints for translators (v1.16.0): `GET /Plugins/LLMAI/I18n` (overlay slices, fail-open), `?base=1` (hot EN native base — web extracted from the embedded i18n.js without eval, server + ext direct), `?missing=1&lang=xx` (diff of keys still to translate, paste-ready RAW output). |
| `I18nDoses.cs` | `I18nDoses` / `I18nDoses.Split` / `Validate` (internal static) | Splits targets into **family-atomic doses** ≤ 50 keys (coherence over cap — faithful to the v1.16 dose kit) + loader-mirroring **per-key** validation (placeholder `{n}` multiset, HTML tags, `ext` = strict plain text, empty, unknown key) + dose-majority identical-to-EN guard (`TriviallyIdenticalEn`: icons, short strings, brands). (v1.17.0) |
| `I18nGenerator.cs` | `I18nGenerator` (+ `I18nSentinel` / `I18nDirective` / `BoundedDump`, internal static) | **Language-workshop engine** (v1.17.0): 8 steps — natives + FR context, targets per mode (full/missing/skipped), official Emby glossary, dynamic-count directive, per-dose loop (2-message completion, LLM output under **sentinel tokens** `[NL]`/`[QU]` decoded in C# *after* the parse, per-key validation, targeted repair ≤ 3, **parse-dead escalation** to the following backends), non-destructive merge + atomic write (writes only if ≥ 1 key accepted), persisted report + SecurityMonitor. `BoundedDump` = bounded RAW dump of any dead dose (␊/␍/␉ visible). |
| `I18nGenerateApiService.cs` | `I18nGenerateApiService : BaseApiService` + `I18nGenState` | Admin endpoint **`GET /Plugins/LLMAI/I18nGenerate`** (v1.17.0): `?Lang&Mode` starts a campaign as a **detached run** (single-flight `I18nGenState`, survives tab close, 25-min CTS), backends resolved by the caller (disposable LlmRunner); `?Status=true` = snapshot + last persisted report (engine-written `i18n_gen_report.json`) in the same response. v2.0.0: doses ship the preventive inventories (data tags, literal HTML entities) and the full validation battery — targeted repair, per-key refusal reason. |
| `I18nChatTools.cs` | `I18nChatTools : ILlmTool` ×3 | **Admin chat** tools (v1.17.0): `i18n_search` (text search — substring across EN/FR natives and overlays; natives always scanned even with a language filter: the on-screen text may be a native fallback), `i18n_get` (full key read-out: EN+FR natives per family, overlay values per language with structural verdict + identical-EN flag, a **`contract` block** as of v1.17.1.0 when the native carries immutable elements — exact inventory of HTML tags / `{n}` / line breaks + recopy directive for the deposit, omitted for a bare key, unknown key → suggestions) and `i18n_set_key` — **two-phase** since v1.17.0.2 (deposit validated through the structural gates then a Before/After "Approve/Refuse" card, `POST /Plugins/LLMAI/I18nKey/Approve&#124;Refuse` endpoints in deterministic C#; deposits allowed ONLY in the "Edit — Language workshop" dropdown mode — v1.17.0.2, label aligned with the "Edit — …" mode pattern as of v1.17.1.2). Responses are serialized with **relaxed** JSON (v1.17.1.1: literal tags — the default escaping sent `<b>` as `\u003C` and the model never saw a real tag). Registered whenever the tool-calling protocol is already active (action budget, prompts editing) or in i18n mode; with budget and prompts editing both off, the mode IS what starts the protocol (non-thinking-model quirk). |
| `ExternalChatApiService.cs` | `ExternalChatApiService : BaseApiService` | **External** chat (companion app, v1.13.21+): `POST /Plugins/LLMAI/ChatExternal` / `Show`, gates (loopback, secret, allowlists), per-language localized errors (v1.16.0) and `GET /Plugins/LLMAI/I18nExt` — the resolved language's `ext` slice served to the app (no Emby token on the app side); family served overlay-only + per-key native EN completion for a language ≠ fr (v1.17.1.4). See [Community interface languages](#community-interface-languages). |
| `TonightLoginService.cs` | `TonightLoginService : IServerEntryPoint` | Login trigger: hooks `ISessionManager.SessionStarted`, runs `TonightService` (cache-aware; **ignored accounts** filtered out, v2.2.0), auto-programs (if `AutoProgram`), sends a **toast** (ephemeral on-screen message, `SendMessageCommand`, gated `DisplayMessage`) + **persistent notification** (deep-link). `Emby.ComSkipper` pattern. In-flight guard shared with early production (v2.7.0). |
| `TonightPreProduceTask.cs` | `TonightPreProduceTask : IScheduledTask` | **Early production** of "Watch tonight" (v2.7.0): daily default 5 PM (adjustable in the Emby scheduler), produces for every non-ignored user → same-day cache; the login toast becomes instant. Auto-programming (lead time: 5:45 PM+ broadcasts become recordable) + persistent notification at pre-run time — strict symmetry with the login path (the "fresh cache at login" path skips both by design); no-op when `TonightEnabled` is unchecked; a same-day cache is never re-produced; TTL hint when `TonightCacheHours` doesn't cover the prime-time window. |
| `AuditApiService.cs` | `AuditApiService : BaseApiService` | **On-demand admin** HTTP endpoint `GET /Plugins/LLMAI/Audit`: resolves the calling admin, builds the audit prompt (template `AuditPrompt` + optional `Focus`) then delegates the agent run to `LlmRunner.RunAuditAsync`. Returns the raw Markdown report; persists every successful report (`AuditReportStore`) and serves `?Last=true` (read-only access to the last report, zero LLM). |
| `SecurityMonitor.cs` | `SecurityMonitor` (internal static) | **Security monitor** (detection, v1.14.0.6): in-process counters (web_fetch/web_search calls, blocked SSRF, malformed/unknown tool calls, LLM backend failures, refused chat turns, deposited/approved/refused actions) + bounded security event journal (200 events). Zero configuration, in-memory (reset on restart); every event is durably logged as `LLM_AI[SEC]` in the Emby log. Never throws. |
| `SecurityMetricsApiService.cs` | `SecurityMetricsApiService : BaseApiService` | **Admin** HTTP endpoint `GET /Plugins/LLMAI/SecurityMetrics`: snapshot of the counters + window of the latest plugin security events (`SecurityMonitor`). Read-only, zero LLM. |
| `AuditReportStore.cs` | `AuditReportStore` / `LastAuditReport` (internal static) | Persistence of the **last audit report** (`audit_report.json`, plugin configuration folder, `ChatMemoryStore` convention): date, mode, focus, Markdown report. Best-effort fail-open; a single record overwritten at each successful run. |
| `ChatApiService.cs` | `ChatApiService : BaseApiService` | **Interactive admin chat** HTTP endpoint `POST /Plugins/LLMAI/Chat`: body `{Message, History:[{role,content}], Session}` (the page keeps the history; `Session` = conversation-memory id), filters user/assistant roles, delegates the turn to `LlmRunner.RunChatAsync` (all existing tools, user-configured LLM priorities, memory block appended). The system prompt (tool docs + directives) is built server-side, once per conversation. Also carries the **conversation memory**: session resolution, turn journaling (`ChatMemoryStore`), lazy condensation of past sessions (one LLM call as a background task, continuity note + `SIGNALS:` line → decisions `kind="chat"`), and the `GET /Plugins/LLMAI/ChatMemory` / `POST /Plugins/LLMAI/ChatMemory/Forget` endpoints. **v2.21.0**: identification pendings carry a **visual diff** (`ChatActionDiffInfo` served to the approval cards, `ChatAction/Approve`/`Refuse` endpoints) and the read-only identification tools are injectable even at budget `0`; **v2.21.1**: admin endpoint `POST /Plugins/LLMAI/ChatAction/RefreshMetadata` (queues a "missing metadata, no images" refresh (`FullRefresh` + `ReplaceAllMetadata=false`, `ImageRefreshMode=ValidationOnly`, `ReplaceAllImages`/`ReplaceThumbnailImages=false`, recursive) behind the identification card's post-approval button — refused on cross-kind items, zero LLM, outside the budget). |
| `CrossKindApiService.cs` | `CrossKindApiService : BaseApiService` | **Admin** endpoints of the cross-kind regularization queue (v1.13.31, extended in v1.14.0): `GET /Plugins/LLMAI/CrossKindQueue` (items tagged `llmai-cross-kind` "confirmed" + `llmai-not-found` items under any DVR root "suspects" — opposite-kind probe on exact title equality; cross TMDB fiche re-read read-only via the tmdb→imdb cascade, item/fiche kind, source video files — `.strm` cards excluded —, suggested "Title (Year)" target, copy-done/ignored statuses; `IncludeIgnored=true` re-shows entries tagged `llmai-cross-kind-ignored`), `GET /Plugins/LLMAI/CrossKindLibraries` (target libraries: movie/TV/mixed-content — the plugin's `.strm` library is never offered; the library containing any DVR root is offered when it supports the targeted kind, `IsDvr` flag), `POST /Plugins/LLMAI/CrossKindRegularize` (**size-verified** copy, idempotent, "(2)…" suffix, add-only `llmai-regularized` tag on full success, DVR/out-of-library destination warnings, dedicated message on access denied, **never deletes** — the original stays in place), `POST /Plugins/LLMAI/CrossKindConvert` (in-place conversion of a mistyped DVR recording: folder/video/.nfo/poster rename to "Title (Year)", .nfo rewrite with a `<movie>` root, opt-in tvshow.nfo deletion, "recording in progress" guard, **rollback journal** — the .ts is never deleted) and `POST /Plugins/LLMAI/CrossKindIgnore` (sets/removes the ignore tag). See [Cross-kind regularization queue](#cross-kind-regularization-queue-admin). |
| `ConfigApiService.cs` | `ConfigApiService : BaseApiService` | **Admin** utility endpoints for the config page: `POST /Plugins/LLMAI/TestLlm` (test a backend **as edited** — provider/url/model posted, API keys re-read server-side from saved config, reply carries OK/failure + latency + excerpt, 30 s timeout) and `GET /Plugins/LLMAI/DefaultPrompts` (the five default prompts in the resolved language: `?Lang=` → `ResponseLanguage` → Emby display language — deliberately NOT the metadata/TmdbLanguage cascade) and `GET`/`POST /Plugins/LLMAI/MemoryCard` (admin view/edit of the memory card — version and history unchanged). See [Config page helpers](#config-page-helpers). |
| `DefaultPrompts.cs` | `DefaultPrompts` (internal static) | **Single source** of the five default prompts/directives (FR + EN): the `RagDirectives` baseline (verify via tools before asserting, never recommend an owned/scheduled title, slight preference for recent productions without penalizing a missing year), `ScheduleTask`, `ScheduleTaskMovies`, `TonightPrompt`, `AuditPrompt`. Feeds both the `PluginConfiguration` initializers (fresh installs) and the **Reset** button content. |
| `GenreApiService.cs` | `GenreApiService : BaseApiService` | **AI genre translation** endpoints (admin): `GET /Plugins/LLMAI/GenreProposals` (collects EPG genres of **upcoming** programs not covered by GenreCleaner, per movie/series section, capped at 60/section, then a one-shot LLM call via `ChatWithFallbackAsync` proposes for each a curated-vocabulary target, a new genre, or nothing) and `POST /Plugins/LLMAI/GenreApply` (re-validates then writes into `GenreCleaner.xml` via `GenreCleanerMap`, records into `GenreAliasApplied`, triggers `NotifyPendingRestart`). Suggestion language = `ResolveMetaLangKey` cascade (`ResponseLanguage`). See [AI genre translation](#ai-genre-translation-genrecleaner). |
| `GenreCleanerMap.cs` | `GenreCleanerMap` (internal static) | **GenreCleaner.xml bridge**: reading (`Allowed`/`IsMapped`/`IsCovered` — a genre is covered when mapped OR present as-is in AllowedGenres), idempotent writing (`AddMappings` — dedup by normalized key, AllowedGenres add for `new` entries, identity mappings like `Action→Action` rejected except new genres) and **self-healing** (`HealApplied`: re-writes into the XML the mappings recorded in `GenreAliasApplied` that went missing — `new:true` also restores the AllowedGenres entry). |
| `ClassificationMap.cs` | `ClassificationMap` (internal static) | **Classification Mapper bridge** (read-only): lazy reader of `classification_mapper_config.json` (the **server's** configuration directory, not the plugins' — mtime re-stat throttled at 30 s, so mappings edited in the Classification Mapper UI are followed without a restart); normalizes heterogeneous official ratings ("PG-13", "TV-14", "13+"…) to the canonical values maintained in its UI ("CA-G", "CA-14A"…). Neutral when the plugin is absent (case-normalized passthrough). Used by the `find` action of `get_emby_info`. See [Official ratings](#official-ratings-classification-mapper). |
| `RecosApiService.cs` | `RecosApiService : BaseApiService` | **User** endpoints for the Recommendations page: `GET /Plugins/LLMAI/Recos` (latest scheduled-task recommendations + date, any authenticated user — the page no longer reads plugin config through the admin-only host endpoint `/Configuration`, which returned 403 for non-admins) and `POST /Plugins/LLMAI/Forget {Title}` (**Forget** button: adds to `DroppedTitles` server-side via `SaveConfiguration`). Also answers `CanRecord`/`CanLiveTv` (v1.13.12.0: caller's permissions, policy read live). Serves **only** those fields — never the full config (API keys, prompts). |
| `UpdateApiService.cs` | `UpdateApiService : BaseApiService` | `GET /Plugins/LLMAI/Update` endpoint: compares the latest GitHub release tag (`releases/latest`, `release.yml` workflow) with the installed assembly version → update banner on the config page. Read-only (no download), 1 h lock-guarded cache (GitHub API limit), `Force=1` bypass, never throws (`Error` → no banner). |
| `SystemAuditTool.cs` | `SystemAuditTool : ILlmTool` | The `system_audit` tool (see [LLM tools](#llm-tools)) — 20 inspection actions (telemetry, config, sessions, tasks, logs, transcoding, host/OS, disks, library, security, rating and tag hygiene, Emby native duplicates, plugin security monitoring) + 3 remediation actions gated by `AuditRemediationEnabled` — primitives shared with the chat action tools via `ServerRemediation` (v1.13.30). Log FS confinement (name-only + extension whitelist + canonical containment). |
| `LlmRunner.cs` | `LlmRunner` (internal class) | **Shared orchestration**: `ResolveBackends`, `RunAsync` (agent loop + tool-calling), `EnrichRecommendations` (title match → id/channel/poster/rating), `EnrichWithLibrary` (library matching: exact/fuzzy title, **IMDb-id fallback** via `AnyProviderIdEquals` — owned reco → `library_id`, excluded from the record bucket), `FindLibraryItem`, `MergeJsonArrays`, `ExtractJsonPayload`, `NormTitle` (shared accent folding `FoldAscii`: "leçons" ≡ "lecons"), env-based key resolution. Dedicated audit path: `BuildAuditTools`, `RunAuditAsync` (agent loop or deterministic mode), `ChatWithFallbackAsync` (tool-free synthesis). `SanitizeReport` formatting filter (LaTeX arrows → "→", HTML tags unwrapped) applied to audit and chat outputs. Chat path: `RunChatAsync` (multi-turn, all existing tools, user-configured LLM priorities). One-shot calls: `TranslateTextAsync` (TMDB cascade tier-3), `ResolveIdsAsync` (id proposal for the orphan task — always validated by TMDB). Used by `LlmScheduledTask`, `TonightApiService`, `AuditApiService`, `ChatApiService`, **and** `OrphanIdentifyTask`. |
| `ItemIdResolver.cs` | `ItemIdResolver` (internal static) | Bilingual Emby id resolution: longs (InternalId — the plugin's canonical form, the only one Emby's REST/UI layer accepts) **and** legacy Guids (input only, never emitted). Fixes the id-currency mismatch that failed every Tonight validation. |
| `LlmAgentService.cs` | `LlmAgentService` | Agent loop: sends the prompt to the LLM, executes tool-calls, loops until the final answer. Two optional params (`roleIntro`, `formatSection`) override the role intro and the output-format block for the audit and chat paths (recommendation call sites unchanged). `RunChatAsync`: multi-turn entry that replays history (user/assistant, capped) between the system prompt and the new message — same shared loop (`RunLoopAsync`). Reliability crutches for small models: malformed-call repair, anti-narration guard (a reply that mentions a tool without emitting the call is re-injected with a demand to emit it, v2.6.5), and, in chat, a compact protocol reminder riding each current user turn (any action = a tool call, never a narrative announcement). **v2.26.1**: non-web tool results are re-emitted with non-ASCII characters in clear (`UnescapeNonAsciiJson` — the default encoder writes "é" as `\u00E9`, which a small model copied verbatim into its replies); the raw copy stays in `toolResults` for enrichment. On output, `SanitizeReport` (chat and audit) decodes leftover `\uXXXX` (control characters excluded). |
| `LlmClient.cs` | `LlmClient` (static) | Raw HTTP calls to Ollama / Gemini / OpenAI-compatible servers (`POST {url}/v1/chat/completions`, no 429 gate) (no keys logged in the clear). **Loaded-instance-first num_ctx** (v1.14.0.9): before every local Ollama call, `GET /api/ps` checks the loaded model — loaded ctx ≥ threshold 32768 → reused as-is (zero instance reload); too short or absent → call with the required threshold; `/api/ps` unavailable → legacy per-model dict/default fallback. The threshold comes from real measurements (replayed `/api/chat`, gemma4:latest 2026-09-30: Tonight 3.2k tok, heavy loop 13.9k, worst 18 msgs ≈ 25k, KV slope 9,216 B/token); every call logs actual usage (`[LLM_AI] Ollama usage: prompt=N tok…`). **Adaptive per-call local budget** (v2.7.0): flat 2-min timeout for cloud (ollama_cloud, Gemini) and lightweight calls; a **local** Ollama backend gets 3 min + 1 s per 100 characters of payload, capped at 9 min — a local backend's wall is the prompt prefill, proportional to prompt size, so the budget follows the load **with no new configuration option**, and the applied budget is logged on the call line (`budget=N s`). **Free-tier 429 gate** (v2.19.0, via `LlmRateLimitGate`): TPM/RPM/RPD motif classified from the HTTP body, pre-check before every call, capped wait (90 s tasks / 20 s interactive) then same-backend resume — an individual call above the window cannot be remedied and switches to the next backend; in-memory state, fail-open. See the "Gemini free tier" note in the configuration section. |
| `GetEmbyInfoTool.cs` | `GetEmbyInfoTool` | The `get_emby_info` tool (see [LLM tools](#llm-tools)). Also exposes the shared accent folding `FoldAscii` (FormD + combining marks + manual map œ/æ/ø/đ/ł/ß/ð/þ — "leçons" ≡ "lecons"), used by `Norm` (library exclusion of `epg_series`/`epg_movies`, drop list) and `LlmRunner.NormTitle`. |
| `TmdbLookupTool.cs` / `TvdbSearchTool.cs` / `WebSearchTool.cs` / `WebFetchTool.cs` / `NewReleasesTool.cs` | … | Specialized LLM tools (see [LLM tools](#llm-tools)). `TmdbLookupTool` additionally exposes `LookupMetaAsync`/`LookupMetaMultiLangAsync` (search, S1), `FindByExternalIdAsync` (`/find`, validates a proposed id), `LookupMetaByIdAsync` (detail by id), `CleanEpgTitle` — reused by `StrmLibraryGenerator` and `OrphanIdentifyTask`. |
| `config.html` / `config.js` | — | Configuration page (entry of the fields above). |
| `recommendations.html` / `recommendations.js` | — | Recommendations page (renders the 3 sections, cards, buttons). |
| `chat.js` | — | Interactive chat module (v2.9.0: no more standalone `chat.html` page — the **💬 Live chat** tab of the config page embeds the conversation, lazy-loaded by `config.js`): multi-turn logic, per-visit history, shared Markdown rendering, "Resume" banner (conversation memory, opt-in `ChatMemoryEnabled`). Editing contexts (v1.13.8): modes dropdown, automatic `[Admin]` announcement on mode change, fenced-block rendering as a container with Copy / Save buttons (self-contained message), per-turn fallback button when the reply arrives as prose. Deep links (v1.13.9.12): rendering of `[text](url)` Markdown links to Emby item pages, same-origin only, new tab — see [Deep links to Emby item pages](#deep-links-to-emby-item-pages-v113912). |
| `i18n.js` | — | Localized FR/EN strings + `web/ConfigurationPage?name=LLMAII18n` endpoint. |
| `deploy.sh` | — | Build + deploy + restart (see [Installation](#installation)). |

### Data flow

**Scheduled task (Series/Movies):**
1. Cron `ScheduleTask`/`ScheduleTaskMovies` → `LlmScheduledTask.Execute`.
2. `LlmRunner.ResolveBackends` picks the primary backend.
3. Prompt + tools → `LlmAgentService` agent loop (the LLM calls `get_emby_info`
   `epg_series`/`epg_movies`, `tmdb_lookup`, `web_search`/`web_fetch`, `new_releases…`).
4. `EnrichRecommendations` → posters/ratings/id/channel. **Strict EPG pool (v2.6.10)**:
   only entries carrying `channel_id` (real guide programs, from the `epg_*` actions)
   feed the matching — titled results from other tools (`new_releases`/Showbizz,
   `web_search`, `tmdb_lookup`) are ignored. A recommendation untraceable to the
   guide (seen in production: 3 off-guide "series" whose channels the model had
   invented) is dropped with a greppable Warn — a non-recordable recommendation is
   never published.
5. `EnrichWithLibrary` → deterministic already-owned guard (title, then IMDb id
   when the LLM established one): owned reco → `library_id` (excluded from the
   record bucket, "Watch (library)" button). Stored in `Recommendations`.
5. Emby notifications (if enabled). The page reads `Recommendations` on `viewshow`.

**Watch tonight:** see the dedicated section below.

---

## LLM tools

The LLM chooses which tools to call on its own. Each tool implements `ILlmTool`
(`Name`, `RunAsync(args)`).

| `Name` | Action(s) / Description |
|---|---|
| `get_emby_info` | **Emby queries** — actions: `summary` (library summary), `library` (items), `global_search`, `item_details`, `item_persons`, `person`, `epg_series` (upcoming series EPG), `epg_movies` (upcoming movies EPG), `epg_tonight` (EPG within the "tonight" window, `HasAired=false`, marks `is_scheduled`, "best airing" per-title dedup — the premiere wins over the rerun), `scheduled` / `planning` (programmed timers), `recordings` (**completed** DVR recordings visible to the requesting user — native right required, plus the external-chat dedicated list when the call comes from there; v1.13.23), `find` (unified library + EPG search — free-text term, types, person, genres, **classification** normalized, per-user watched/favorites, `source` `library|epg|both` with title dedup — library wins). Applies whitelists, flags, drop list. **v2.21.0**: `item_details` (admin-only) also exposes `provider_ids` (tmdb/imdb/tvdb), `tags` (`llmai-*`) and `locked_fields`. **v2.26.1**: `find` without `source` queries `both` (only an explicit `sort_by` of `recent`/`date_played` forces `library`) and returns `searched` (legs queried); `type`/`query` are accepted as aliases of `types`/`search` (`library`) and a note lists ignored arguments (`find`/`library` only). `sort_by=date_played`: full pool sorted in C# on `last_played` (series: its last watched episode, 2000-series cap) and only watched items are kept — the SQL `DatePlayed` order came back ascending with a search term. External chat: watched, favorites and dates are the signed-in user's, any other `user` is refused (like `genre_stats`). |
| `tmdb_lookup` | TMDB search / details (rating, poster, overview, cast) via `TmdbApiKey`. |
| `tvdb_search` | TVDB search (series) via `TvdbApiKey`. |
| `web_search` | Web search ([SearXNG](https://docs.searxng.org/) `SearXngUrl` or built-in provider). |
| `web_fetch` | Fetch/read a web page (public http(s) URL ≤ 2048 characters): **self-hosted local** structured extraction (`WebFetchDirect`, no key — title, og:/twitter + canonical metadata, schema.org JSON-LD, Readability-lite main content with boilerplate stripped, h1–h6 headings and tables as markdown, final URL after redirects) with Ollama Cloud fallback for anti-bot pages. |
| `new_releases` | TV new releases from the `NewReleaseSources` web sources (one per line): bare URL = auto-detected RSS/Atom feed; `URL :: @showbizz` = built-in Showbizz.net extractor ("Saison 1" blocks); `URL :: .NET regex` = custom extraction (required `title` group, optional `url`/`date`). 24h cache invalidated by any source change (no restart). The configuration page sports a **"Test sources"** button (scrapes the edited lines without saving: detected mode, per-source count and title samples, HTTP/timeout/regex errors); every run logs the per-source count (`[LLM_AI] new_releases source … -> N item(s)`) and raises an explicit Warn on a line extracting 0 items. |
| `system_audit` | **Health audit** (see [Server health audit](#server-health-audit)) — 23 actions on `action`: **inspection** `server_info`, `system_config` (server configuration via `IServerConfigurationManager`), `active_sessions`, `scheduled_tasks`, `list_logs`, `inspect_log` (grep + context, confined to the log folder), `transcode`, `gpu_transcode`, `host_metrics`, `disk_storage`, `processes` (ffmpeg orphans + top RAM/CPU), `library_stats`, `missing_metadata`, `security_check` (passwords, HTTPS, external access, public IPs), `upnp_check` (UPnP/NAT mapping), `metadata_health` (state of the plugin's `llmai-*` tags), `duplicates_check` (Emby's native « Duplicates » finding — same-`PresentationUniqueKey` groups, manual management), `ratings_check` (rating hygiene), `links_check` (link-sheet validation — cursor-based incremental, read-only; see [Link-sheet validation](#link-sheet-validation-validate_links)), `security_metrics` (plugin activity counters + security events — detection); **remediation** (gate `AuditRemediationEnabled`) `stop_session`, `trigger_task`, `send_message`. Never throws (error → JSON). |
| `validate_links` | **Link-sheet validation (admin, read-only)** — re-reads the TMDB sheet of each selected item and renders a **server-side** verdict (corroborated / variant / to review / divergent / not verifiable). Selection: `items` (ids), `library` (name/path), `since` (date) or `full` (cap 1000). Never modifies ids, tags or locks. See [Link-sheet validation](#link-sheet-validation-validate_links). |

---

## Watch tonight

A **per-user** section computed on page open (on-demand) by the `TonightApiService`
endpoint. The LLM receives **three sources**:

1. **Taste profile** — `BuildTasteProfile`: the user's recently played items
   (`DatePlayed` desc), favorite titles/series/genres.
2. **Tonight's EPG** — via the `get_emby_info action=epg_tonight` tool-call
   (`TonightWindowStart`→`TonightWindowEnd`, `HasAired=false`).
3. **Recent unwatched recordings** — `BuildUnwatchedRecordings`: items recorded within the
   last `TonightRecordingsDays` days but not watched (`IsPlayed=false`). Enables the rule:
   *if the user watches series X and a new unwatched recording of X is available →
   recommend it.* The `kind=series` lines carry the **user's real position** (v2.2.2):
   `start=SxxEyy` (the folder's first unwatched episode — the actual entry point),
   `unwatched=N` (available unwatched stock) and `user_started=no|yes` (series already
   watched or not): a **never-started** series whose stockpile begins mid-series (the
   earlier episodes were never recorded — the DVR often records only the current
   episodes) is only recommended when its episodes stand alone (talk show,
   documentary, entertainment). Without these facts, the LLM recommended "the latest
   episode" of a never-started series (lived 2026-10-08 in production).
   Since v2.20.1, the lines may also carry (when the data exists):
   `recent_play=N (last: yyyy-mm-dd, complete|partial)` — the recent play count of the
   title **for the run's user**, read on the fly from the plugin's telemetry journal
   (`playback.json`, 30 days, fields frozen at write — no new store). The data covers
   what Emby's "played" state ignores: partial plays, excerpts, "watched then
   deleted/transferred" — `user_started=no` + `recent_play=2` reads to the model as
   "a show followed weekly without being started". And `genres=[…]`: the library
   edition's genres, filled in when the recording line carries none of its own (lived:
   "L'épicerie", where the model transplanted "comedic drama" from the taste profile
   for lack of an anchor — 2026-11-12 incident; the justification now anchors on the
   real genres and the journal: "magazine documentary, part of your viewing habits").

**Library reserve (fallback)** — `BuildLibraryFallbackPool`: pre-fetched unwatched items,
injected as a **reserve**, used **only if** the LLM produces **fewer than
`TonightMinRecommendations`** recommendations. Guarantees at least N recos even when the
EPG is empty. Since v2.2.2, a series is represented there by its **oldest** unwatched
episode in the pool (season/episode order), not the most recently added — the same
class of flaw as the recordings menu.

**Binge-ready series (opt-in)** — `TonightBingeEnabled`: the user who records a series and
waits for several episodes before starting gets an opportunistic nudge once the stockpile
is big enough. **Deterministic C# detection** (`BuildBingeReadySeries`, no LLM tool):
unwatched episodes aggregated per series; a series qualifies when (1) its stockpile
reaches `TonightBingeThreshold` (default 4) **and** (2) at least one episode arrived
recently (`TonightBingeActiveDays`, default 14) — the "actively recording" signal that
tells an ongoing stockpile from a **dormant**, never-started series (a series kept "for a
rainy day" is **never** surfaced). A series crossing the threshold is injected into the
prompt (AT MOST ONE recommendation per run, `source="recording"` if it also appears in the
unwatched recordings, else `source="library"`; id of the **first episode to watch**,
season/episode order) with the waiting-episode count mentioned in the reason. Each line
also carries `user_started=no|yes` (v2.2.2, same vocabulary as the recordings menu): a
stockpile beginning mid-series (`start=` ≠ the series' beginning — the earlier episodes
were never recorded) is flagged as such in the reason.

> 📌 **Anti-spam**: the persistent `BingeNotified` gate (per user and per series) surfaces
> each series **only once per accumulation cycle**. The suggestion re-arms when the
> unwatched count drops back below the threshold — i.e. when the user starts watching;
> the next accumulation cycle will trigger the suggestion again. The `.strm` library is
> excluded (anti-circular guard) and detection is fail-open (an error never breaks the
> run).

**Watched-guard (reruns)** — An EPG rerun of an episode/movie the user **already watched**
is no longer recommended as fresh content. Two deterministic C# guards:

- **"Best airing" dedup** in `epg_tonight`: per title, the freshest-content airing wins
  (highest season/episode number, fallback to latest start time) — a 7 pm rerun no longer
  crowds out the 9 pm premiere, the only one the LLM could see.
- **`watched=true` marking** (`BuildWatchedIndex` + `ValidateAndFilter`): a per-user
  index of played episodes ("s{S}e{E}" keys, episode-name fallback) and played movies;
  any matching live reco is **marked, not dropped** (the minimum reco count still
  holds): "Already watched" badge, Schedule / Watch-live actions hidden, **no timer
  created**, excluded from the popups and the persistent notification. Fail-open (index
  unavailable → recos unmarked, never emptied); `.strm` library excluded from the
  index (anti-circular).

**`source` field** per recommendation (drives card buttons):

| `source` | Meaning | Buttons |
|---|---|---|
| `live` | Tonight's EPG program | Schedule · Watch live (if started) · Watch (library) if owned · Forget — actions hidden if already aired (`aired`) or already watched (`watched`) |
| `recording` | Recent unwatched recording | Watch · Forget |
| `library` | Library reserve (fallback) | Watch · Forget |

**Compact mode (local)** — If the primary backend is `OllamaLocal`, `TonightApiService`
switches to **compact mode**: injected item caps (profile, recordings, reserve) and EPG
overview truncation are reduced, to avoid overwhelming a local model (often slower /
limited context). Cloud backends receive the full context.

**Per-user cache** — `Dictionary<userId, CacheEntry>` + lock, TTL `TonightCacheHours`.

**Single-flight (v2.19.0)** — at most **one production run per user**: the in-memory
registry keeps the running flight (source logged) and any simultaneous trigger
**joins its result** instead of doubling the LLM call (two runs ≈ 31k input tokens:
above the free tier's TPM window of 16k/min → mutual 429s). 10-min safety TTL (a stuck
run is presumed dead → a new one takes over); an explicit `refresh=1` joins too — the
"fresh data" intent is served by the run that started seconds earlier. The run survives
the triggering request's disconnect.
`Refresh=1` forces a fresh run (**Refresh** button).

**Playback** — The **Watch** button plays via Emby's AMD `playbackManager` module
(`require(["playbackManager"], pm => pm.play({ids:[id], serverId: ApiClient.serverId()}))`),
not via `ApiClient.play` (which doesn't exist).

**Ignored accounts (v2.2.0)** — `TonightIgnoredUsers` (config, one Emby user
name per line, case and accents tolerated — "elodie" = "Élodie") excludes
accounts from the **household** mechanisms, at **exactly three places**:

1. **Household resolution** of the public "AI Tonight" playlist: an ignored
   account's viewing position doesn't count toward the "most advanced
   next-up" (the carrier itself can be listed);
2. **Carrier fallback** (empty user field): the "first admin" skips ignored
   accounts — it can no longer land on a history-less technical account;
3. **Login trigger**: an ignored account's login no longer fires an
   "AI Tonight" run (ends profile-less runs and parasite favorites).

**Never applied** to the public playlist's parental intersection (every
active restricted account still counts) nor to **per-user** surfaces — an
ignored account keeps its recos and ITS private playlist on manual refresh.
Names matching no account: logged (warn) without blocking the save. Empty
list = no behavior change.

---

## Recommendation feedback loop

**Opt-in** (`RecoFeedbackEnabled`, off by default) — the plugin learns from its
past recommendations: once a week it analyzes the gap between *what it
recommended* and *what the user actually watched*, derives a directive from
it, and injects that directive into subsequent run prompts.

**1. Logging** — every reco ("Watch tonight": per user; scheduled record task:
household-global) and every explicit rejection (**Forget** button, the
strongest negative signal) is appended to the `RecoLog` journal (30-day
rolling window, 500-entry cap).

**2. Weekly analysis** (`RecoAnalysisTask`, Sunday 4:10 AM) — for each user with
signal, a correlation table is built **in deterministic C#** (zero LLM for
gathering): recos **WATCHED** (the item/series was played after the reco —
exact date via `IUserDataManager`) vs **IGNORED**, explicit rejections, and
**watched WITHOUT a recommendation** (missed opportunities, with genres). Then
a **single tool-less LLM call** (`LlmRunner.RunSynthesisAsync`, multi-backend
fallback) produces a **concise directive** (≤ 1200 chars, actionable bullets,
starts from the previous directive, explicit constraint to **preserve
diversity**).

**3. Re-injection** — the persisted directive (`PromptDirectives`) is injected
into the prompt: **per user** for "Watch tonight", **merged (labeled per
user)** for the scheduled record task.

**Guardrails**: directives are **visible and editable** (JSON) on the config
page — clearing them removes them from prompts; fully fail-open (no directive
→ prompts unchanged; analysis failure → previous directive kept; user without
signal skipped); `.strm` library excluded from the analyzed history.

---

## Auto-programming & login popup

LLM_AI recommendations show by default only on the **web** page
`recommendations.html`. Native clients (Android / Android TV) don't render
plugin HTML pages — the reco isn't "discoverable" there. Two levers, both
**configurable** (see [Configuration](#auto-programming--login-popup)):

### Record bucket → native EPG badge (auto-programming)

If `AutoProgram` is checked, after each run the **to-record** recommendations
(upcoming EPG programs, not already owned, not already scheduled, outside the
drop list) are scheduled as recordings:

- **Series** → `SeriesTimerInfo` (`RecordNewOnly=false` — all episodes, the
  guide's "new" flag being unreliable, v2.6.6; `SkipEpisodesInLibrary=true` —
  except episodes already in the library) via `ILiveTvManager.CreateSeriesTimer`.
- **Movie / one-off** → `TimerInfoDto` via `ILiveTvManager.CreateTimer`.

Default values (Start/End/Channel/paddings) are derived from the program via
`GetNewTimerDefaults(programId)` — a minimal timer is never posted (missing
required fields: the server then creates nothing). Dedup via
`GetTimers`/`GetSeriesTimers` (ProgramId + normalized name, with article
removal — consistent with the EPG exclusion in `get_emby_info`).

Result: the recos carry the **record badge** in the **native** EPG guide —
the only reliable highlight across all TV clients. The user rarely watches
live (records + skips ads): scheduling is the right action; they can cancel
a timer if needed.

### Watch bucket → login popup

On user login, `TonightLoginService` (`IServerEntryPoint`,
`Emby.ComSkipper` pattern) hooks `SessionManager.SessionStarted`:

1. **Fresh cache** → immediate toast (no LLM run).
2. **Cold cache** → run `TonightService` (~30–60 s), then toast + persistent notification.
3. **In-flight** guard: a single run per user even across several devices
   logged in at once (shared endpoint + login cache).
4. **Ignored accounts** (v2.2.0): the login of an account on the
   "ignored accounts" list triggers **nothing** (no run, no toast) — a
   technical account's login no longer fires a profile-less LLM run with
   parasite favorites on the designated Tonight account.

The **toast** (`SendMessageCommand`, gated `DisplayMessage` in
`SupportedCommands`) is a **popup sequence** — one per "watch tonight"
suggestion (unwatched recordings, library **and** live EPG programs, capped
at 5), formatted "🤖 À regarder ce soir (i/n) — Title (channel · time ·
type)". Observed client behavior (tested 2026-09-02):

- The `MessageCommand` `Header` field is **not rendered** by the web /
  Android clients — everything (🤖, label, i/n counter) lives in the `Text`.
- The **web** client ignores `TimeoutMs`: its toast fades on a fixed CSS
  animation (~3 s). The sequence therefore sends the next popup after **4 s**
  on web (no dead air), and after `LoginPopupSeconds` (default 8 s) elsewhere.
- The **Android TV** app honors `TimeoutMs`: each popup lives the configured
  duration there.

An **Emby notification** (`INotificationManager`) always accompanies the
sequence, with a **multi-line** description (one suggestion per line + its 🤖
reason; line breaks are preserved in the email). ⚠️ Stock Emby clients have
**no built-in inbox**: the notification is only visible if **activated in the
notifications plugin**.

**Receiving notifications (e.g. SMTP email)**:

1. Install a notifier (e.g. the `MediaBrowser.Plugins.SmtpNotifications` SMTP
   plugin).
2. In the user's settings → **Notifications**, configure the service (SMTP
   server, recipient…).
3. **Enable the "External notification via emby API" type** for that user —
   it is the type under which notifications sent by LLM_AI (login popup,
   scheduled-task recommendations, task failures) are delivered.

`LoginPopup` is **independent** of `AutoProgram`: watch
suggestions show at login even without auto-programming.

> **Gating `AutoProgram` (absolute rule)**: no timer is created while
> `cfg.AutoProgram == false`. The flag is checked in both paths
> (`LlmScheduledTask`, `TonightLoginService`) before any call to
> `AutoProgrammer.Program`. The popup (`LoginPopup`) is **not** gated by
> `AutoProgram`.

---

## Native recommendation surfaces

Beyond the `recommendations.html` web page and auto-programming, three **opt-in**
levers expose recos directly in Emby (all generated by the scheduled task). See
[Configuration](#native-surfaces-strm-library-genre-collection).

### `.strm` library (record bucket)

`StrmLibraryGenerator` writes, after each run, a **`.strm`+`.nfo`+poster** card
per recommendation **to record** (upcoming EPG programs not owned) into a dedicated
Emby library (option `StrmLibraryEnabled`, name `StrmLibraryName`). A `.llmai_reco`
marker file per folder drives stale-card cleanup on the next run (`CleanPrevious`).

Each card's `.nfo` contains:

- a `<plot>` that starts with the **native EPG overview** (the program's original
  language, read from the underlying EPG `BaseItem`), followed by the enrichment
  (TMDB overview + LLM reason + meta + upcoming airings + EPG page link) in the
  **user's language** (`ResponseLanguage`). The user reads the enrichment in their
  language while keeping the original EPG overview — no need to deduce the program's
  language;
- the **External IDs** `<tmdbid>` / `<imdbid>` / `<tvdbid>` when available (fetched via
  TMDB's `append_to_response=external_ids`) → Emby generates the TMDB / IMDb / TVDB
  **deep links** on the card's detail page;
- the **classification `<mpaa>` (v1.13.18.0)**: the EPG program's rating,
  normalized through the Classification Mapper ("14+" → "CA-14A", same pipeline
  as the EPG gate). Without it, a card is "unrated" and the parental limit has
  no grip (cards visible to restricted accounts unless `BlockUnratedItems`
  lists the type — observed 2026-09-12); with it, the .strm library listing is
  **natively parentally filtered** like every other library. Best-effort:
  no program rating → no element (the card stays NR); existing cards get
  their rating on the next run that rewrites them.

Playing a card triggers **`GET /Plugins/LLMAI/Activate?programId=&kind=&card=&t=`**:
1. `AutoProgrammer.ProgramOneAsync` creates the recording timer (a single reco),
   with dedup by ProgramId;
2. the endpoint notifies the user with an **Emby toast** (success / already
   scheduled / failure / disk full) and, on success, has Emby delete the card
   after ~60 s (see [.strm card feedback (v1.12)](#strm-card-feedback-v112));
3. the endpoint streams the embedded `recording_activated.mp4` clip (8 s, 1280×720, no text or audio — universal).

The endpoint is **`[Unauthenticated]`** (media players / `ffprobe` carry no Emby
token); the **`StrmSecret` token** (`t=`) is the sole gate. Emby only probes the
`.strm` at **play time** (not at scan), so scheduling fires on the user's click.
The played clip marks the Emby card **watched** (green flag) — enable "hide watched"
on the library to auto-hide activated cards.

> ⚠️ **Required Emby setup**: first create a **Movies** (or Mixed content) library
> pointing at an empty folder, then enter its **exact name** in `StrmLibraryName`.
> A `localhost` base URL works for the web client (server-side transcode);
> `EmbyPublicUrl` is only needed for direct-play clients (TV, phones). Emby auth
> 401s requests without a token — hence the `[Unauthenticated]` + `StrmSecret`.

### `AI Tonight` tag (watch bucket)

`AiTagger` tags, on **fresh** Tonight runs (not the cache), the real Emby items
of the **watch bucket** (unwatched recordings + owned items) with the
**`AI Tonight`** tag (option `TonightGenreTagEnabled`). The user finds the recos
by **filtering on that tag** in any Emby client. A tag is preferred over a genre
(v1.13.3): "AI Tonight" is an admin marker, not a content genre — it does not
clutter genre navigation or the genre cleaner's vocabulary.

- Mutate: `item.Tags = …; item.UpdateToRepository(ItemUpdateType.MetadataEdit)`.
- **Mutates real metadata** (`Tags` array) — a refresh may drop it, re-added on
  the next fresh run.
- **v1.13.3 migration**: the 3 AM cleanup also removes the legacy *genre* of the
  same name from items still carrying it.
- **Isolated** scope from the `AI Suggestion` genre used by the `.strm` library
  (separate cleanup).

### `AI Tonight` collection (watch bucket)

`AiTonightCollectionManager` maintains an **`AI Tonight`** collection (BoxSet)
grouping the watch-bucket items (option `TonightCollectionEnabled`). The user
browses it like any collection in any client.

- **Non-destructive**: items are **referenced** (grouped), never copied or moved;
  playing a member plays the real item.
- **Aggregates cross-library items** (recordings + owned movies/series), which a
  tag filter can't do as directly.
- **Cumulative (v1.13.18.0)**: every run **adds** its recommendations (dedup) —
  it no longer replaces the previous run's content (no more fill race between
  accounts, mirroring the playlist fix in v1.13.16.0). The household wall
  accumulates over the day; the **3 a.m. cleanup** resets it (shell kept).
  Safe: Emby natively filters the BoxSet's member listing by each account's
  parental control (validated 2026-09-12). Independent of the tag (both can
  coexist). Verified: `CreateCollection(ParentId=0)` shows up in the
  Collections list.

### "AI Tonight" playlists: private per-user + public household (watch bucket)

`AiTonightPlaylistManager` maintains **two families of playable playlists**
(option `TonightPlaylistEnabled`), destroyed then **recreated on every fresh**
"Tonight" run — exactly the day's recommendations, no accumulation — for
direct sequential playback from any Emby client (mirror of the collection,
same 3 a.m. cleanup):

- **Private per-user** (v1.13.16.0): "**AI Tonight · {user}**", `IsPublic=false`
  (invisible to other accounts — the default of an Emby playlist created
  without MakePublic). Each run refreshes **that run's** playlist with ITS
  recos (already filtered by its parental policy — v1.13.15.0): a user can no
  longer empty or rebuild another user's playlist (the single-playlist fill
  race is gone).
- **Public household**: "**AI Tonight**" (`IsPublic=true`, visible to
  everyone — living-room TV, guests), rebuilt **only by the runs of the
  configured "Tonight" user**, with the **parental intersection**: a watch
  bucket item is dropped if a **single** active user carries a parental rule
  that forbids it (same verdict as the recos gate,
  `PermissionGate.IsParentallyAllowed`). Why: Emby parental control is
  **listing-only** (validated 2026-09-12 — an item visible in a playlist is
  **playable** by a restricted account, playback is not blocked); the
  intersection makes the household surface unable to expose what an account
  can't already watch. The chat (`playlist_add`/`playlist_remove`,
  v1.13.18.0) targets the **admin account's private playlist** — a
  chat-added item never went through the "Tonight" run's intersection;
  placing it in the admin's private playlist closes that bypass, and the
  public household playlist stays filled exclusively by the "Tonight" run.
- **Household "most advanced" resolution (v2.2.0)**: in the **public**
  playlist, a series/season reco becomes **the household's most advanced
  episode** (the max of the (season, episode) positions resolved for every
  non-ignored active account, Tonight carrier included —
  `NextUpResolver.ResolveHouseholdEpisode`) instead of the carrier's next-up
  alone. Motive (lived 2026-10-08, production): the carrier is often a
  technical account with no viewing history (empty Tonight user field →
  first admin) — its "first unwatched episode" resolution meant **episode 1
  for every series**, whatever the household's real progress. The max makes
  a history-less account **neutral**: its episode 1 only wins when nobody
  started the series ("new series for the household"); on equal positions
  the carrier wins (determinism). Everything watched for everyone = series
  skipped. The **"ignored accounts" list** (v2.2.0) removes accounts from
  this set — their position doesn't count, carrier included. The
  **private** playlists stay resolved per user.

- **One playable leaf per reco**: a **series/season** reco is never added as-is
  (Emby expands it into ALL its episodes — verified: one series id → 52
  entries); it is resolved to a **single unwatched "next up" episode** — for
  the run's user (private playlists, chat `playlist_add`) or for the
  household "most advanced" (public, v2.2.0); movies/episodes pass through
  as-is.
- **Next-up fallback (v1.13.10.1)**: on this Emby build, `GetNextUp` returns
  EMPTY for a **never-started series** — the fallback picks the **first
  unwatched episode** in season/episode order (so S1E1 for a new series), and
  also when the returned next-up episode is already watched. The series is
  skipped only when **everything is watched**. Also applies to the chat's
  `playlist_add`.
- **Hygiene (v1.13.2)**: on this Emby build, `RemoveFromPlaylist` is a no-op —
  the reset goes through destroy + recreate; the chat's `playlist_remove`
  honestly reports the no-op (traced items remain removable from the Emby UI).
- **Emby visibility model (validated 2026-09-12)**: a playlist created by a
  user = **private** (owner only), `POST /Items/{id}/MakePublic` = visible to
  all, admin = sees everything; the `?UserId=` + admin-key view is
  **inconsistent for playlists** — any verification goes through real tokens.
  The name ("AI Tonight" vs "AI Tonight · {user}") is the in-process
  discriminator (the `Playlist` entity exposes no owner field).
- **Default poster (v1.14.0.7)**: every (re)created shell receives the embedded
  **400×600** poster (same resource as the collection, via
  `DefaultImageApplier`, idempotent) — a fresh shell is always imageless, so
  the poster is (re)applied on every recreation, on the private ones, the
  public one and chat creations alike. Stable: Emby's dynamic collage
  (`PlaylistDynamicImageProvider`) only replaces a missing image or one named
  `auto_poster_*`, never a standard `poster.jpg`.

### Cleanup (`AiTonightCleanupTask`)

**Daily 03:00** scheduled task, **always active** (not gated):

1. removes the `AI Tonight` tag from all items (plus the legacy genre of the same
   name, v1.13.3 migration) via `AiTagger.RemoveAllAsync`;
2. **empties** the `AI Tonight` collection (shell kept, refilled on the next fresh
   run) — best-effort;
3. **destroys** the `AI Tonight` playlists (public household and private
   per-user, v1.13.16.0) — best-effort.

Subsequent tonight runs re-add the tag / refill the collection / recreate the
playlists on still-relevant recos.

---

## Server health audit

The health audit is **independent from recommendations**: a dedicated agent run queries
the `system_audit` tool (system telemetry, logs, transcoding, hardware/OS, disk, library)
then produces a **Markdown report** (severity-tagged findings 🔴/⚠️/✅ + a "Recommended
actions" section). It is triggered **on demand** from the config page ("Run health audit"
button) or the `GET /Plugins/LLMAI/Audit` endpoint.

### Two execution modes (`AuditMode`)

- **`single` (agent loop, default)** — the LLM calls `system_audit` itself, adaptively
  (it can drill into a log after a finding, chain actions in the order it finds useful).
  Suited to a capable / cloud model. **The only mode where remediation can be executed**
  (if `AuditRemediationEnabled` is on).
- **`deterministic` (C# gathering + synthesis)** — the C# gathers **all** read-only
  probes itself (`GatherAuditDigestAsync`, zero LLM calls for gathering) into a Markdown
  digest, then a **single tool-free LLM pass** synthesizes the report from the digest.
  Designed for a local/smaller model (e.g. gemma4): multi-tool orchestration (its weak
  point) is removed, leaving only synthesis of provided text (its strength).
  Remediation is **report-only** (the LLM has no tool to execute it).

### `system_audit` tool actions

| Family | Actions (read-only, always available) |
|---|---|
| Telemetry & config | `server_info` (version, ports, paths, pending restart, update, maintenance), `system_config` (full server configuration via `IServerConfigurationManager.Configuration`), `active_sessions`, `scheduled_tasks` |
| Logs & streams | `list_logs` (`LogPath` folder, `*.txt`), `inspect_log` (tail or **grep + context**, confined to the log folder), `log_scan` (v1.15 — anomaly pattern scan: exceptions grouped by class, ingress/egress HTTP 4xx/5xx, ffmpeg failures, metadata-provider failures + "Too Many Requests", Live TV/DVR, library scans, `[LLM_AI]` signal grouped by signature, authentication denials + lockouts — `{error, fatal, warn}` profile **with raw witness lines**), `transcode`, `gpu_transcode` |
| Hardware & OS | `host_metrics` (BCL: process, GC, runtime, uptime, scan running, aggregate transcode CPU — GPU only per transcode), `disk_storage` (`DriveInfo` + Emby path mapping), `processes` (ffmpeg-**orphan** detection by correlation + top RAM/CPU + Emby counters) |
| Library | `library_stats` (per-type counts + configured libraries + scan state, via `ILibraryManager` — DB layer, no raw FS), `missing_metadata` (sampling of items missing overview/image/genres), `duplicates_check` (**native** « Duplicates » finding: groups of movies/series sharing the same `PresentationUniqueKey` — the same work filed under several folders; `.strm` cards and episodes excluded) |
| Security & hygiene | `security_check` (missing passwords — **probe suspended near Emby's lockout threshold** and never counted in its failures, multiple administrator accounts, Emby API keys with age/last use, HTTPS, external access, public IPs — security section below), `upnp_check` (UPnP/NAT mapping), `metadata_health` (state of the plugin's `llmai-*` tags: counts per tag, DVR coverage), `ratings_check` (rating hygiene, see below), `security_metrics` (plugin activity counters + window of the plugin's **security events**: blocked SSRF, malformed/unknown tool calls, backend failures, refused chat turns, deposited/approved/refused actions — detection, see below) |

| Family | **Remediation** actions (gate `AuditRemediationEnabled`) |
|---|---|
| Control | `stop_session` (admin-controller Stop command, **confirmed by read-back** — `GoHome` fallback if the client ignores the direct stop, unconfirmed honestly reported, v2.6.4), `trigger_task` (`QueueScheduledTask`), `send_message` (inbox notification **or** OSD toast) |

When `AuditRemediationEnabled` is off, remediation actions return a JSON error — the LLM
must then **recommend** the action in its report instead of executing it.

**Library duplicates (`duplicates_check`, v2.1)**: the finding relays the **exact**
criterion of Emby's native « Duplicates » dashboard filter — two items share the
same `PresentationUniqueKey` (TVDB id + metadata language + library; verified
item-for-item against `IsDuplicate=true`). The plugin detects **nothing** by
itself: it groups what Emby already sees and reports the groups with their
folders (detail capped at 25 groups), documenting the inherited blind spots (the
same id carried in two libraries or under two languages does not show up — the
native filter has the same). This is the *report* counterpart of the
[source-side prevention](#library-anchoring-sb-and-the-card-already-carried-gate-v21):
prevention blocks future cases at write time, the finding warns the user that
**manual management** is required on the duplicates already present. A shared
key does not prove the same work: two neighbouring works (a series and its
spin-off) can carry each other's card by an identification error, and automatic
series grouping then merges them in the interface. The finding therefore asks
to compare the folder titles before any action: same work, the user keeps the
best copy; different works, they re-identify the faulty folder instead of
deleting or merging it — the plugin never merges or deletes. `.strm` cards and
episodes are excluded (cards deliberately share
their source's card; episodes derive from their series). The `deterministic`
mode includes it in the « Library and metadata » dose, the `single` mode calls
it through the default audit prompt.

### Security

- **Admin-only**: the endpoint resolves the calling user and checks
  `Policy.IsAdministrator`. A non-admin receives `{Enabled:true, Error:"Réservé aux administrateurs."}`.
- **Filesystem confinement**: there is **no generic file-read tool**. `inspect_log` is
  pinned to the log folder with three guards: `Path.GetFileName` (rejects any slash/`..`),
  an **extension whitelist** (`.txt`/`.log` only), and **canonical containment**
  (`Path.GetFullPath` under the log folder). The LLM cannot wander into `/`.
- **Emby path resolution**: `server_info`/`list_logs`/`inspect_log`/`disk_storage` obtain
  the Emby paths (program data, cache, transcode temp, metadata, **logs**) by resolving
  `IServerConfigurationManager` through the host then reading `.ApplicationPaths` by name
  reflection. `system_config` exposes `IServerConfigurationManager.Configuration` (the full
  `ServerConfiguration` — cross-OS, read in-process, no XML parsing). Fallback: if the
  `GetSystemInfo` call fails (on some Emby versions it throws a `NullReferenceException`),
  paths still come from `ApplicationPaths` and the log path is derived by convention
  (`<ProgramDataPath>/logs`) — coverage stays complete, only the network interfaces are
  missing (honestly noted in the report).
- **Library via DB**: `library_stats` / `missing_metadata` go through `ILibraryManager`
  (DB layer) — no raw FS access to library folders.
- **Gated remediation**: `stop_session` / `trigger_task` / `send_message` check
  `Plugin.Instance.Configuration.AuditRemediationEnabled` before acting (default off). The
  audit prompt also instructs the LLM to **never** execute remediation without an explicit
  request (defense in depth). Since v1.13.30, these actions also have a two-phase **chat**
  path (card, no flag) — primitives shared via `ServerRemediation`, one business code for
  both callers. Since v1.13.30.1, the remediation actions appear in the `system_audit`
  description and schema **only when the flag is on** (without the flag, the LLM can no
  longer see or mis-route them); cross routing notes: in the chat, the DEDICATED tools
  are the normal path, and the gate error redirects to them.
- **Processes: pure BCL** — `Process.GetProcesses()` exposes only names/CPU time/age,
  **never** arguments or content: no secret leakage.

### Security monitoring (detection)

Next to prevention (connect-level SSRF guard, two-phase confirmation), the plugin
**watches itself** (`SecurityMonitor`, zero configuration):

- **Counters**: `web_fetch` calls/errors, cache hits, blocked SSRF (pre-check and
  connect-level guard), malformed or unknown tool calls, LLM backend failures,
  refused chat turns (rate limiter), deposited / approved / refused actions /
  refused consumptions.
- **Bounded journal**: the last 200 security events (in-memory, reset on restart).
  Every event is **durably logged** in the Emby log as `LLM_AI[SEC] <kind>:
  <detail>` — an external grep (`grep '\[LLM_AI\]\[SEC\]'`) keeps the full history,
  log rotation included.
- **Reading**: `system_audit action="security_metrics"` probe (integrated into the
  audit report, workflow step 6c) and admin endpoint `GET /Plugins/LLMAI/SecurityMetrics`.
- **Alert signals**: repeated `SSRF_BLOQUE` (injection/SSRF attempt), bursts of
  `TOOL_ERREUR`/`CHAT_REFUSE`, `ACTION_CONSOMMATION_REFUSEE` (an account tries to
  approve someone else's action), repeated `APPEL_TOOL_MALFORME`.

### `Focus` parameter

The endpoint accepts a free-form `Focus` (config-page field) appended to the `AuditPrompt`
template to orient the audit (e.g. `disk`, `transcoding`) or to make an explicit
remediation request (e.g. "stop session XYZ" — which only succeeds if remediation is
enabled **and** the mode is `single`).

### Last report persistence (v1.13.10)

The report used to live only in the page DOM: leaving the page lost it, and re-reading
required re-running an audit (needless LLM cost). Since v1.13.10, the **last successful
report** is persisted in `audit_report.json` (plugin configuration folder, best-effort
writes — `AuditReportStore.cs`), with its date, mode and focus. A single record,
overwritten at each run: reading it costs **no LLM**.

- **Written on every successful run**: the failure messages returned by
  `RunAuditAsync` ("No LLM backend configured…", "Audit failed…") can **never**
  overwrite the last genuine report.
- **`GET /Plugins/LLMAI/Audit?Last=true`**: read-only access to the persisted report,
  **without running an audit** (zero LLM), admin-only. The response carries
  `LastReport` / `LastGeneratedAt` / `LastMode`.
- **Config page**: on load, the report area shows the persisted report by default
  ("Last persisted report — [date] (mode …)"); the "Run health audit" button regenerates
  and overwrites. Every admin response also carries the `Last*` fields (never populated
  for a non-admin — the report exposes server state).
- **Detached run + single-flight (v1.15)**: the click **answers immediately** and the
  run keeps going **in the background** — closing the page does not interrupt it, the
  report is persisted on arrival (free re-read via `?Last=true`). A burst of clicks
  starts only **one** run (single-flight); the page shows progress ("Dose n/7" in
  deterministic mode).

### Report quality (v1.13.9.13)

Two guard rails on report (and chat reply) rendering:

- **`LlmRunner.SanitizeReport` filter**: small models sometimes emit LaTeX math
  notation (`$\rightarrow$`) and raw HTML (`<code>`) that Markdown rendering makes
  unreadable. The filter replaces LaTeX arrows with their text glyph ("→"), strips
  residual math-mode dollars and unwraps decoration tags — best-effort, applied to
  audit outputs (both modes) **and** chat.
- **"Pure Markdown" rule** injected into the audit prompts (v1.15: across the agent
  loop, the deterministic doses **and** the final assembly, FR + EN): no LaTeX, no
  HTML tags.
- **`upnp_check` with structured findings (v1.15)**: all three probe outcomes carry a
  `findings` array with an explicit severity — silent router = **ok** finding
  ("HEALTHY STATE, never critical" — `upnp_available=false` is **not** an outage),
  gateway without a control URL = info finding, mappings present = verdict per
  mapping. Severity comes from the C# structure, never from the model's judgment: a
  mute UPnP router can no longer fabricate a 🔴.
- **`log_scan`: never a bare count (v1.15)**: the `{error, fatal, warn}` profile comes
  with its raw witness lines (5 warn / 3 error / 3 fatal, truncated to 200 chars) —
  the report says **what those lines were** (category + gist), even benign ones; a
  witness already covered by a pattern points back to its group, and every non-empty
  pattern is cited group by group with its suggested severity.

---

## Orphan recording identification

When Emby finishes a DVR recording, it **imports it into a library** (Movies/Series)
and tries to identify it, then writes metadata to a `.nfo`. For **Quebec titles**, the
TMDB/TVDB lookup often fails (the catalog uses France or original titles): the item ends
up **without an IMDb/TMDB id** — an **orphan**. The user then fixes it by hand (web
search → IMDb id) and **locks** the fields. The **`OrphanIdentifyTask`** scheduled task
(daily **4 AM**, right after the 03:00 cleanup) automates this.

> ℹ️ **Discovery**: the task **scans library `Movie`/`Series` items**
> (`ILibraryManager.GetItemList`, `Recursive=true`) and keeps those without an
> IMDb/TMDB/TVDB id. It does **not** use `ILiveTvManager.GetRecordings`, which returns
> only **active/upcoming** recordings — **completed** recordings live in the library as
> normal items. `.strm` cards are excluded (`.strm` extension).

> 💡 **Exclusion list (v2.17.0, extended to the watcher in v2.20.20)**: before
> any resolution, the 04:00 pass **and the end-of-recording watcher** apply the
> "Excluded titles" field (`OrphanExcludedTitles`) — an item whose title
> matches (exact equality, or a prefix followed by a word boundary; case and
> accents tolerated) is skipped with no identification calls (S0/S1/S2/S3) and
> no tags, and every exclusion is logged by name. See
> [Configuration](#orphan-recording-identification).

> 💡 **Native fetchers unchecked on the DVR library (an option depending on your needs: more reliable identification; studio/cast/crew through Emby — v2.20.17)**: the
> source of Emby's wrong fiches is **eliminated at the origin** — with no fetchers
> checked on the recordings library, `MetadataService` runs no post-import title
> search; the plugin alone identifies via the EPG truth (recording-end audit + 4 AM
> pass) and writes the fiche (TMDB/TVDB/IMDb ids, overview, genres, poster), the
> locks and the tags. Field-verified nuance: `EmbyTV` still queries TVDB/TMDB
> **when the recording starts** to name the folder ("Title (Year)") and write the
> initial ids into the `tvshow.nfo` — the plugin's audit net covers those ids;
> **no wrong fiche ever lands at import** anymore (the scenario that motivated the
> after-the-fact correction no longer occurs). On permanent libraries, keep the
> native fetchers checked: the `.nfo` carries the plugin-validated ids and
> enrichment happens by exact id. Full performance assumes all sources are wired
> in: a **TMDB** key (multi-language S1 search, S2/S3 validation, fiches), a
> **SearXNG** instance (S3), a **TVDB** key (series ids proposed in S2 and
> validated via `TMDB /find tvdb_id`; the chat's `tvdb_search` tool to investigate
> stubborn cases) and **LLM** servers (S2 proposals + synopsis judge) — see
> [API keys](#api-keys) and [LLM backends](#llm-backends).

### Flow (three stages)

1. **S1 — cleanup + multi-language search.** The EPG title is stripped of noise by
   `CleanEpgTitle` (`HD`/`VOSTFR`/`VF`/`VO` markers, "Rediff."/"Inédit", `S##E##` /
   `Saison \d` / `Épisode \d`, parentheses, **ISO dates**) then searched on TMDB in
   several languages: **the content's language first** (see
   [Fiche language](#fiche-language-v115) below), the other standard language, then
   the user's language. A candidate is accepted if the **normalized title** matches (guard
   against an ambiguous wrong match), with a year check. **S1 also runs with no
   `ProductionYear` (v1.13.28)**: without a reliable year the corroboration
   doctrine applies — only the **exact equality** of the guide's title with the
   fiche counts as proof (a homonym whose title differs — contained, translated… —
   does not pass); real case: "La foudre, un éclair de génie", movie fiche 2026
   with an identical title, reachable by the search alone while the LLM
   hallucinated on every attempt. **Special case (v1.13.27) — Emby's date marker**: when
   the title ends with an ISO date glued by Emby (failed identification: the date is
   the broadcast date, not the work's year), the year is **soft**: S1 searches
   without a year filter, the ±1 gate is disabled, acceptance rests on the lexical
   title + the synopsis judge. A year-filtered search that fails is additionally
   **replayed without the filter** (year cascade, any orphan). **Path-year
   fallback (v2.20.22)**: when neither the frozen EPG truth nor `ProductionYear`
   carries a year, the resolver derives the year from the `(xxxx)` part of the
   item's **path**, per official Emby naming — the series folder's own name only
   for a series; the file name then at most the immediate parent folder for a
   movie (stepping past a disc `VIDEO_TS`/`BDMV` folder, never higher). Supported
   variants: multi-version (`300 (2006) - 1080p.mkv`), split stacking
   (`Avatar (2009)-cd1.mkv`), ISO (`Alien (1979).dvd.iso`), id tags
   (`Casino Royale (2006) [tmdbid=36557]`), dotted titles (`Mr. Robot (2015)`),
   numeric titles (`1945 (2017)`, `Film (1984) (2020)` → last match within
   `[1900 .. current year + 2]`). The derived year feeds the guard only — never
   overwrites a known year; logged when used.
2. **S2 — LLM proposal validated by TMDB** (if S1 fails). `LlmRunner.ResolveIdsAsync`
   asks the LLM for an IMDb/TMDB id — **or a TVDB id for a series** (v1.13.27,
   validated via `TMDB /find` by `tvdb_id`) — from the EPG title + overview + channel
   (one-shot call, multi-backend with fallback). The proposal is **never applied
   as-is**: it is validated via `FindByExternalIdAsync` (TMDB `/find` by
   `imdb_id`/`tvdb_id`) or `LookupMetaByIdAsync` (detail by `tmdb_id`) — **TMDB is
   the source of truth**, a hallucinated id returns null. Failing that, the proposed
   original title is fed to S1.
   Each candidate must then pass a **semantic acceptance gate**:
   - **year guard** (`YearCompatible`, ±1 year; any unknown or bogus year
     `< 1900` — the LLM's "0 if unknown", gracenote `Year=1` — lifts the
     guard). **Theme year** (v2.4.4, real case "1945: l'année qui a changé
     l'histoire" — a 2020 documentary whose guide carries
     `ProductionYear=1945`, the year it is ABOUT, ≥ 1900 so the bogus-year
     guard never sees it): a DVR recording cannot precede its work — a
     fiche more than one year POSTERIOR to the item year flags a theme
     year, and the item year is treated as **unreliable** for that
     candidate (guard lifted, proof by exact guide-title equality or
     synopsis judge — a same-name work from another era stays rejected by
     the title);
   - **LLM synopsis judge** (`LlmRunner.JudgeSynopsisMatchAsync`) compares the EPG
     synopsis to the TMDB synopsis and confirms they describe the *same work* — an id
     that exists but points to a same-titled film from a different era (e.g. "Le
     guérisseur" 1953 vs 2017) is **rejected**, and the search continues. Mirrors the
     user's manual method (compare synopsis + date). Skipped when the EPG has no
     comparable synopsis — but on **id-based** paths, the no-synopsis branch then
     requires a **corroboration**: lexical title (cleaned EPG vs TMDB title, containment
     accepted) **or** years present on both sides; otherwise an explicit rejection
     ("insufficient evidence"). Without this guard, a hallucinated id landing on a real
     but unrelated fiche (empty fiche: no synopsis, no year) was accepted on the id
     alone. The verdict + reasoning are logged.
   - **weak-arm web judge (v2.20.21)**: on **id-based** paths without a comparable
     synopsis, year-only corroboration is no longer enough — when the years agree
     on both sides but no title match exists, the resolver consults a SearXNG web
     search **shared across the stages** (`WebEvidenceContext`) and anchors each
     result by **exact title key** (site suffixes and year/type qualifiers
     stripped — never containment): **Confirmed** (an anchored result resolves to
     the same TMDB id) → normal acceptance; **Refuted** (anchored results point to
     another compatible id) → candidate rejected, S3 takes over the same in-memory
     results; **Silence** (SearXNG off, unavailable, or no anchored result) →
     rejected to `llmai-needs-review` — visible and recoverable, never a silent
     freeze. The generating case: a fiche whose title was totally unrelated to the
     local title used to pass the gate on the mere year coincidence. The strong
     paths (synopsis judge, exact lexical equality, library anchoring) stay
     strictly unchanged.
3. **S3 — web search (SearXNG) → IMDb/TMDB ids** (if S1 and S2 fail, and
   `OrphanSearXngEnabled`). The task queries the self-hosted **[SearXNG](https://docs.searxng.org/)** instance
   (`SearXngUrl` field, engines optionally forced via `SearXngEngines`,
   already used by the LLM's `web_search` tool; Ollama cloud
   fallback), extracts **IMDb and TMDB ids** from result URLs (regexes
   `imdb.com/.../title/tt…` and `themoviedb.org/(movie|tv)/<id>`, appearance order =
   SearXNG relevance — entries with no IMDb presence become reachable, v1.13.27),
   then validates each id via `FindByExternalIdAsync`/`LookupMetaByIdAsync` + the
   **same acceptance gate** (year + synopsis judge).
   Mirrors **exactly** the user's manual method (web-search the title → IMDb id → Emby
   pulls TMDB → compare synopsis+date) and resolves **paraphrased Quebec titles** no
   catalog knows (e.g. "L'histoire de Jean Seberg" → film "Seberg" 2019 → tt1780967). A
   candidate accepted **with no synopsis to compare** is logged "to confirm visually"
   (trust SearXNG ranking, as the user would before validating by hand).

### Library anchoring (SB) and the "card already carried" gate (v2.1)

Emby types DVR imports after the **EPG program title**: every title variant (a
"(year)" suffix, a translation, a guide renaming) spawns a **new folder** —
Emby never merges by fiche, its identity is the folder. A recording is
therefore often the **duplicate of an already-identified work** in the library,
possibly in another library. Yet the S0→S1→S2→S3 chain re-identifies the work
**from the catalogs** and can *diverge* from the existing folder's card — two
folders of the same work end up with two different cards (or worse: a wrong
card written on one of them). Two mechanisms (v2.1) close this gap **at the
source**, without scanning the library and without duplicating Emby's native
"Duplicates" filter:

1. **SB — library anchoring (sibling folder)**: before any external catalog,
   the user's own library is consulted — a same-named item (± "(year)",
   parentheses and EPG noise stripped) already carrying a card offers it as
   **candidate #0 to the common acceptance gate** (title/year/judge). The
   user's curation outranks the catalogs; when the anchor lands, S0/S1/S2/S3
   don't even run. Dedicated year rule for series: a recording cannot
   **precede** its series' first airing (item year ≥ card year − 1 — seasons
   of a long-running series air years after the first: a 2020 recording can
   be the series carded 2011), but a same-named sibling folder from
   **another era** with no synopsis to arbitrate is rejected
   (reboot/homonym). On rejection the S0→S1→S2→S3 chain runs as usual. A
   sibling card unreadable under the pass kind (cross-kind card): no
   anchoring — the kind replay handles it.
   **Runtime gate (movies only, v2.23.2)**: after each stage (SB, S0, S1, S2,
   S3), a movie fiche whose file-runtime / TMDB-runtime ratio falls outside the
   **0.70–1.60** band is rejected at the stage that found it (logged with both
   durations) and the chain continues — a 43-min library homonym no longer
   "proves" a 124-min file. Deliberately wide band: a recording's runtime varies
   (ads included, TV-cut version, DVR padding). Series excluded; runtime unknown
   on either side → no rejection. Applies to the nightly pass AND the chat.
2. **"Card already carried" gate**: at the acceptance gate, for **every
   candidate from every path** (SB/S0/S1/S2/S3), before writing — who else in
   the library already carries this tmdb/tvdb/imdb (indexed provider-id
   query, the plumbing of the recommendations' IMDb fallback)?
   - **no other carrier** → pass (card new to the library);
   - **carrier under the same title** (± "(year)") → pass + "same work in two
     folders" log line — duplicate reporting falls out **for free, in
     passing**; manual merging stays with the user (the plugin never touches
     files);
   - **carrier under a divergent title** → the LLM synopsis judge arbitrates
     the EPG synopsis against the carrier's overview (fully in-process, zero
     web calls): a renamed/translated same work → pass; **different works**,
     judge unavailable or no synopsis to arbitrate → **reject out of
     caution** (the item ends up `llmai-needs-review` if the whole chain
     fails — a human decides: folder duplicate, or a wrong card on the
     carrier?);
   - preliminary deterministic guard: a candidate **contradicting an id the
     item already carries** is rejected (defensive — the Emby-audit id
     removal is best-effort, a failed removal leaves the old card in place
     during the S1/S2/S3 retry).

**Systemic effect**: cards **converge** — two folders of the same work carry
the same card, and Emby's native "Duplicates" filter (same TVDB id) becomes
reliable. The plugin does not duplicate that filter: it feeds it correct
data, reports duplicates in passing whenever the pipeline meets them
naturally, and the [health audit](#server-health-audit) relays its complete
finding (`duplicates_check` action) to warn the user that manual management
is still required on the already-doubled folders.

### Fiche language (v1.15)

The TMDB fiche searched/re-read by S1/S2/S3 follows the **content's** language — same
rule as Emby itself (a French channel gets French metadata, an English channel English
metadata):

1. **Emby library language** of the item (`PreferredMetadataLanguage`, set per library
   in Emby — Emby's configurations take priority, nothing is hard-coded in the plugin);
2. failing that, **the program's language**: the EPG synopsis first (the guide entry's
   language — a French channel speaks French there even when the work's title stays
   English, e.g. "The Walking Dead" on a French channel), then the title as fallback
   (deterministic detection: accents + function words, zero LLM; a tie → undetermined);
3. failing that, the user's language (historical behavior, cascade order unchanged).

The retained language goes **first in the S1 search cascade** — the fiche title becomes
lexically comparable to the guide title for the acceptance gate (a French work no
longer comes back with an English synopsis because the cascade started in `en-US`).
The `.strm` cards do **not** follow this rule: their enrichment (LLM prose and fiche)
stays in the user's language (see [LLM response language](#llm-response-language)).

#### Synopsis language priority (v2.20.18)

The **"TMDB language priority"** option (`TmdbLangPriority`, configuration page —
comma-separated codes, in preference order, e.g. `fr-CA, fr-FR, en-US`) drives the
language of the **synopsis** of the fiches applied to recordings. **Empty (default):
the behavior described above, bit-for-bit unchanged.** When non-empty:

1. **content first**: the content's detected language (EPG synopsis first, title as
   fallback) moves its **family** to the head of the list — `fr-CA` and `fr-FR` before
   `en-US` for French content, mirrored for English content; undetermined detection →
   the item's library language;
2. the fiche is fetched **once** with `append_to_response=translations` and the
   synopsis is taken from the **first available language in the list**: a mute rung
   (empty on TMDB) moves to the next, the **last rung is the fallback**;
3. the **title** stays in the content's language (lexical-gate doctrine, unchanged).

The structural point the option unlocks: TMDB does **no cross-fallback** between
regional variants of the same language — a fiche whose French synopsis only exists
under `fr-CA` comes back **empty** for a `language=fr-FR` fetch, and the pipeline then
fell back to English (an en-US synopsis applied to a French recording). Without the
option, `fr-CA` cannot be expressed in the request either: the plugin's canonical
expansion only knows `fr-FR` for the French family. Two-letter codes accepted
(expanded: `fr` → `fr-FR`, `en` → `en-US`), unknown families kept as-is (`bg`,
`nl`…), invalid entries ignored and logged. Live setting: no restart needed.

### Non-destructive apply + locking

When a candidate is validated (and not in dry-run), `OrphanIdentifyTask`:

- fills **missing provider ids** (`SetProviderId` `tmdb`/`imdb`/`tvdb`);
- fills an **empty** `Overview`, **empty** `Genres`, a **missing** `Primary` poster
  (downloaded from TMDB, `IProviderManager.SaveImage`), a **missing** `ProductionYear`
  (v2.20.19: the **work** year carried by the validated fiche — a film's release, a
  series' first airing — never the EPG broadcast year; an already-present year is
  never overwritten) — never overwrites an existing value;
- **locks `MetadataFields.Name`** (the EPG title is **never changed** — preserved to
  scan the EPG later for new programs) as well as the filled fields
  (`Overview`/`Genres`) — **add-only**: no existing lock is removed, mirroring the
  user's manual practice. `ProductionYear` is not lockable per-field (the Emby 4.10
  SDK's `MetadataFields` enum has no such member): the set year is protected by the
  `llmai-identified` tag — an identified item is never re-processed;
- adds the **`llmai-identified`** tag and persists (`UpdateToRepository`).

Pipeline failures are distinguished by their nature (v1.13.20.0):

- **candidates seen but rejected** (a bank lists the title, the gate refuses it) →
  tag **`llmai-needs-review`** (to recheck by hand — a human action remains possible);
- **no candidate seen in any bank** (SB/S0/S1/S2/S3 with no result at all) → tag
  **`llmai-not-found`** — **terminal** state: nothing to review, the EPG card is the
  best available metadata. Frozen for the nightly pass (no more calls); re-activable
  by removing the tag (Emby metadata editor) if a bank adds the title later.

In both cases no id is written; a re-processed `needs-review` item switches
automatically to the right tag.

### Idempotency & dry-run

Items already tagged `llmai-identified` are **skipped** on the next pass (tag-based
idempotency). With **`OrphanRetryNeedsReview`**, `llmai-needs-review` items are
**re-processed** (instead of skipped) — to run S3 on them once SearXNG is configured; on
success the `needs-review` tag is **replaced** with `identified`. Items tagged
`llmai-not-found` are **always skipped** (terminal state). With
**`OrphanIdentifyDryRun`**, the task writes nothing: it logs each orphan + the proposed
resolution (S1/S2/S3) and a summary (resolved / needs-review / skipped / errors) — to
validate resolution quality before switching to application. Best-effort: a failing item
never aborts the pass (per-item try/catch). Scope: **library `Movie`/`Series` items**
(completed DVR recordings imported into a library), not `.strm` cards.

> ⚠️ **Reference year**: the year used by S1 (`primary_release_year` filter) and by the
> S2/S3 year guard is `ProductionYear` **only**. For a DVR recording,
> `PremiereDate`/`DateCreated` are **broadcast** or recording dates (e.g. 2024), not the
> film's release year — using them filtered TMDB wrongly and missed existing films.
> Orphans with no `ProductionYear` skip the S1 **year guard**: the search runs, but
> with no reliable year only the **exact equality** of the guide's title with the
> fiche counts as proof (corroboration doctrine, v1.13.28) — a homonym with a
> different title does not pass.

> 📌 **Recommended verification**: enable `OrphanIdentifyEnabled` **with**
> `OrphanIdentifyDryRun` checked, trigger the task manually (Dashboard ▶ Scheduled
> Tasks) and inspect the `[LLM_AI] OrphanIdentify` log lines before unchecking dry-run
> for a real apply.

### Cross-kind movie/series fiches — kind cascade (series→movie replay)

Every TMDB read (S1 search, S2/S3 validations, audit) queries the **item's Emby
kind** (`Movie` → `/movie`, `Series` → `/tv`). Emby types the DVR import from
the guide: a film/documentary aired with episode metadata (episode title,
season, program IsSeries flag) lands as `Series`/`Episode` although the work is
a movie — TMDB's "tv" bucket will never know it, and the `/find` of a movie
IMDb id only looks at `movie_results` (real case, 2026-09-20: "La foudre, un
éclair de génie", movie `tmdb=1674784`, imported as a series then tagged
`llmai-needs-review` after a resolution attempted only in the series kind).

**Implemented cascade (series→movie kind replay)** — when the item is a series
and the chain fails in the series kind, the full pipeline (SB → native Emby S0 → S1
→ S2 → S3) is **replayed in the movie kind** on the same item, with the same
acceptance gate (year ±1 + lexical guard — contiguous containment **or
ordered token subsequence**, e.g. "ADN business : la face cachée des tests
grand public" vs "ADN, la face cachée des tests grand public" — + synopsis
judge):

- the nightly pass can relay a **deferred EPG truth** (v2.16.3): when the
  watcher froze an episode's entry as "covered by its series audit at the
  4 AM pass", that pass reads back from the store (`recording_validate.json`)
  the most recent entry whose path lives under the series folder and injects
  it into this **movie fallback only** — the guide year is the work's year
  there, so the fallback starts with the EPG year and synopsis. **The series
  pass deliberately stays without truth** (an episode's EPG year is its
  SEASON's year — injecting it would break the ±1 guard of long orphan
  series); the deferred entry's title is deliberately ignored (episode title
  ≠ series title — falls back to the item name).
- an accepted cross-kind fiche is **applied** (non-destructive + locks — the
  item type, fixed by Emby at import, is never changed) but tagged
  **`llmai-needs-review`** with an explicit log line ("movie fiche applied to
  a series item — to confirm") rather than `llmai-identified`: Emby itself can
  never re-read a cross-kind fiche on refresh (providers query by the item's
  kind);
- on the next pass, the `OrphanAuditTaggedIds` audit — and the Emby-id audit
  with EPG truth — re-read the fiche **under the opposite kind** when it is
  unreadable under the item's kind: a lexical title match → confirmation
  (`llmai-identified` tag, locks already set). An item tagged `needs-review`
  carrying a correct cross-kind fiche therefore **converges by itself** on the
  next pass; a human confirmation stays possible (Emby editor: remove the id
  if the fiche is wrong, otherwise let it converge).
- **Tag + notification**: the applied cross-kind fiche sets an add-only
  `llmai-cross-kind` tag (survives the confirmation — filterable in Emby) and
  a short, nominative notification is sent to administrators (v2.4.6: the
  configuration page is an admin-only route, only users with "Allow this
  user to manage the server" — limited to new ones: the
  work is named with the crossing direction). The notification link is a deep link —
  the work's Emby page for a single item, the configuration page's
  "cross-kind" queue (section expanded) for several. The link rides Emby's
  `Url` field **and the end of the description** (v2.4.5: reading channels —
  webhooks, email — ignore the `Url` field but render the description); the
  send is logged with the built link ("— lien : …", or "(aucun)" on
  fail-open). To move the work to its kind's library: move the file (Emby
  re-imports it under the right kind and the plugin re-identifies it) — the
  plugin never moves media.

The replay is **one-directional** (series→movie only): the reverse (a serial
work imported as a Movie) is not observed, and a genuine movie that is a
namesake of a series would risk a false match. Still outside the cascade: S1
via `/search/multi` (the replay re-runs the per-kind search, not a multi
search) and S3 reading the kind from the TMDB URL itself.

**Field-validated in production (2026-09-20, first pass).** 4730 items
scanned, 0 errors: 7 cross-kind fiches applied and notified to all users,
including "ADN, la face cachée des tests grand public" resolved at **S0**
(native Emby search + token guard: TMDB indexes it as "ADN business : la
face cachée des tests grand public"); an item stuck in `needs-review`
("Les voleurs d'identité") converged by itself via the audit cross-read; an
underscore-timestamp title ("Alerte en orbite 2023_10_23_20_00_00")
validated by the audit against the official subtitle.

> **TMDB pitfall — the traps of the "LLM-proposed title" path.**
> The S2 search passes `primary_release_year=<guessed year>`: (1) for a
> recent work the model does not know, its guessed year can be wrong and the
> filter makes the true fiche invisible ("La foudre, un éclair de génie" —
> movie fiche 2026, guessed year ≠ 2026 → 0 results on every pass, while the
> same query **without a year filter** found it) — fixed with a **year-cascade
> fallback**; (2) sneakier: the LLM answers `"year":0` (its "0 if unknown"
> convention), which was parsed into `expectedYear=0` — and TMDB **ignores**
> `primary_release_year=0` (so the fiche IS found) while the year guard
> rejected `YearCompatible(0, 2026)`… silently. Fixed: "0 if unknown" stays
> null, any year `< 1900` is treated as unknown everywhere, and with no
> reliable item year an **exact title** outranks the guessed year (a loose
> match keeps the year guard, and is rejected with no reliable year and no
> comparable synopsis — a non-exact LLM proposal must never suffice). (3)
> Finally, even the by-id paths' corroboration could validate itself: the
> year and the id both come from the LLM, and a hallucinated one
> (`tt1054588`, "Un Éclair de génie" 2008) passed through a fiche title that
> is a **suffix** of the EPG title plus a coherent-wrong guessed year. From
> now on, with no comparable synopsis: with no reliable year, only the
> **exact guide-title equality** with the fiche counts as proof on the
> LLM/web paths; with a reliable year, the lexical guard (guide's title) or
> the corroborating year suffices. The gate's rejections and the ids extracted
> by S3 are now logged — dead ends that were totally invisible (a correct
> fiche rejected without a trace; the real IMDb id `tt40791857` extracted
> from the web then refused by `/find`, newer than TMDB's mapping).
> Reminder: the 24h TMDB cache only stores valid results, never errors — an
> "aucun film" therefore replays in full on the next pass. To diagnose:
> re-curl the search with and without `primary_release_year`, then read the
> "rejected — incompatible year / title guard / LLM path without synopsis"
> log lines before blaming the pipeline.

---

## AI genre translation (GenreCleaner)

**GenreCleaner** (an official Emby catalog plugin) normalizes genres: on every
scan/refresh it remaps raw item genres to a **curated vocabulary** (`AllowedGenres` —
e.g. your French list "Comédie", "Documentaire", "Sport"…) through a `GenreMappings`
table (`raw → curated`), and drops anything not covered. The two plugins form a
**closed loop**:

- **GenreCleaner acts** — it writes the library and EPG genres;
- **LLM_AI curates** — it detects the genres GenreCleaner doesn't know yet and has the
  LLM propose the missing mappings, which the admin validates before they are written
  straight into `GenreCleaner.xml`.

Without this bridge, maintaining the `GenreMappings` table by hand is endless work:
the EPG emits hundreds of raw variants (`Bus./financial`, `Track/field`,
`Political News Satire & Talk`…), and a single themed channel can introduce ten
unknown genres in one EPG update.

### Curated genres inside the EPG tools

The bridge goes beyond writing mappings: the LLM's EPG tools (`epg_series`,
`epg_movies`, `epg_tonight`) **emit curated genres themselves** —
`GenreCleanerMap.MapGenres` applies the section's table (movies/series) to the raw
genres before injecting them into results. The LLM therefore sees the **same
vocabulary** as the user's taste profile (the library, already curated by GenreCleaner):
"Comédie", "Drame", "Sport"… instead of `Sitcom`, `Dark comedy`, `Track/field`.

Genre **whitelists and exclusions** (`GenreWhitelist`, the `documentary`/`news`
exclusions in premieres_only mode) match the **raw AND mapped** keys
(`GenreCleanerMap.GenreKeys`): a whitelist typed in the raw EPG vocabulary keeps
matching after the mapping is enabled — and vice versa. Default exclusions are
bilingual (`documentary`/`news` + `documentaire`/`nouvelles`).

### Analysis ("Analyze" button)

`GET /Plugins/LLMAI/GenreProposals` (admin):

1. **Collection** — `CollectUnmapped` queries the **upcoming** EPG programs
   (`IncludeItemTypes=Program`, `HasAired=false` — those are the ones recommendations
   emit), separately for the movie class (`IsMovie=true`) and series class
   (`IsSeries=true`), and keeps every genre **not covered**: neither mapped in its
   section's table nor present as-is in its `AllowedGenres`. Library-level query
   modeled on `BuildGenreMap` (this build's `GetPrograms` DTOs carry no `Genres`).
   Cap: 60 unmapped genres per section.
2. **LLM prompt** — a one-shot call (`ChatWithFallbackAsync`, same backends/priorities
   as the rest of the plugin, multi-backend fallback) receives both lists **and** both
   curated vocabularies. Proposal language follows the plugin's language cascade
   (`ResponseLanguage` → Emby display language → `TmdbLanguage`).
3. **Three-tier response:**

| Tier | Display (config page) | "Apply" action |
|---|---|---|
| **Proposal** — the LLM found an equivalent in the existing vocabulary | `Genre → Target` checkbox (`Movies · Series` per sections where the genre appears) | adds the `Genre → Target` mapping to `GenreMappings` |
| **New-genre suggestion** — no equivalent; the LLM proposes a short, general name (e.g. a cluster of technical genres → "Technologie"), tagged *new genre* | `Genre → NewName` checkbox + *new genre* badge | adds `NewName` to `AllowedGenres` **and** the `Genre → NewName` mapping — one click |
| **Orphan** — the LLM deems the genre too specific/untranslatable | information line "no possible equivalent (no action)" | nothing (information only) |

The admin **checks/unchecks** every line before applying — nothing is written without
explicit validation.

### Apply, restart, self-healing

`POST /Plugins/LLMAI/GenreApply` re-validates server-side (target in vocabulary except
new genres, identity mappings like `Action → Action` rejected), writes into
`GenreCleaner.xml` **idempotently** (dedup by normalized key — applying twice creates
nothing), records every applied mapping in `PluginConfiguration.GenreAliasApplied`,
and triggers `NotifyPendingRestart()` — Emby's "restart required" banner.

> ⚠️ **Adoption order**: LLM_AI recommendations read `GenreCleaner.xml` **live** and use
> freshly written mappings right away; but GenreCleaner loaded its config **at startup**
> — the restart signaled by the banner is required for GenreCleaner itself to adopt the
> rewritten file.

**Self-healing** — if the XML reverts to an older version (a restore, or a save from
GenreCleaner's own config page, which serializes its in-memory copy), `GenreCleanerMap.HealApplied`
(on the analysis GET and on every scheduled-task run) re-writes the `GenreAliasApplied`
mappings that went missing; `new:true` entries also restore the matching `AllowedGenres`
entry. Nothing is lost.

### Why curated genres improve recommendations

The benefit goes beyond item-page aesthetics — **the whole recommendation pipeline
works on clean genres**:

1. **Unfragmented taste profile.** `BuildTasteProfile` aggregates the genres of the
   user's played items to describe their tastes to the LLM. With raw genres, "Comedy"
   splinters into `Sitcom`, `Talk`, `Variety`, `Dark comedy`, `Musical comedy`…: the
   profile counts fifteen one-item micro-genres and the LLM sees no dominant taste.
   With the curated vocabulary they all converge to "Comédie" — the profile reveals
   **what the user actually watches**.
2. **Filters that actually filter.** LLM_AI's `GenreWhitelist` (and any genre filter
   on the Emby side) only matches when the raw genre already equals yours; normalized
   upstream, a single whitelist term covers all its EPG variants.
3. **Cleaner LLM prompts.** The EPG lists injected into prompts show coherent, few
   genres — less token noise, less confusion (especially on a local model), better
   justifications.
4. **Coherent Emby surfaces.** `.strm` cards (`.nfo` genres), badges, genre filters in
   any client: the user browses "Documentaire" and finds `Nature` as well as `How-to`
   and `Consumer` — instead of thirty redundant labels scattered across the UI.
5. **The loop closes.** Better recommendations → better watched → an even sharper
   profile. And when a new channel introduces unknown genres, the analysis catches
   them on the next pass — vocabulary maintenance becomes one click instead of a
   manual XML editing session.

---

## Official ratings (Classification Mapper)

**Classification Mapper** (a companion plugin) rewrites the official ratings
(`OfficialRating`) of the **library** to a canonical vocabulary maintained in its UI
("CA-G", "CA-PG", "CA-14A", "CA-18A", "CA-R", "CA-A", "NR"…). But the **EPG
emits heterogeneous raw ratings** ("PG-13", "TV-14", "13+", "14A"…): without a bridge,
the ratings seen by the LLM come from **two different vocabularies**, and a "13+" filter
would miss both "PG-13" (EPG) and "CA-14A" (rewritten library). `ClassificationMap.cs`
closes that gap, **mirroring the [GenreCleaner](#ai-genre-translation-genrecleaner)
bridge** (which does the same for genres):

- **Normalization on both sides** — `ClassificationMap.Normalize` converts each official
  rating to its Classification Mapper canonical value ("13+" → "CA-14A",
  "PG-13" → "CA-14A"). Applied to the results **and the filter** of the `find` action of
  `get_emby_info`: a rating requested in any raw form matches the library **and** the
  EPG, and the `classification` field emitted to the LLM is always canonical.
- **Lazy reading of `classification_mapper_config.json`** — the file Classification
  Mapper drops into the **server's** configuration directory
  (`ConfigurationDirectoryPath`, e.g. `/var/lib/emby/config` — not the plugins'
  configurations directory). Reloaded whenever the file changes (mtime, re-stat
  throttled at 30 s): mappings edited in the Classification Mapper UI are followed
  **without restarting Emby**.
- **Raw → canonical reverse index**: the canonical value itself is indexed too (items
  already rewritten by Classification Mapper pass through unchanged). Key folding is
  trim + lowercase + internal-space removal ("PG 13" ≡ "PG-13"); the canonical display
  case from the JSON is preserved in the output ("CA-14A", not "ca-14a") — ratings
  emitted to the LLM stay readable.
- **Neutral when Classification Mapper is not installed**: missing file or unreadable
  JSON → empty table, each rating simply comes back case-normalized (uppercase) — the
  behavior of a server without the plugin. The reader never throws (fail-open).

Unlike the AI genre translation (which **writes** into `GenreCleaner.xml`), this bridge
has **no config flag and no endpoint**: read-only access to the other plugin's config,
never a write.

---

## LLM chat (admin)

The **"💬 Live"** tab (live chat) of the configuration page (v2.9.0 — the standalone
"LLM_AI Chat" page in the Server menu was removed; the chat is now embedded in the
config page, outside the form): a **full-frame** multi-turn conversation with the LLM
agent — the same tools as the scheduled task (`get_emby_info`, `tmdb_lookup`,
`web_search`, `new_releases`…, **not** the audit remediation actions), the plugin's
backends/priorities. The JS module (`chat.js`) is lazy-loaded on the tab's first
display.

- **Endpoint:** `POST /Plugins/LLMAI/Chat`, body
  `{Message, History:[{role,content}], Session}` — the page keeps the history (scoped
  to each page visit), roles other than user/assistant are filtered, and the system
  prompt (tool docs + directives) is built server-side. `Session`: the
  conversation-memory id (returned by the first response then replayed; empty = new
  conversation).
- **Gating:** v2.9.0, no more `ChatEnabled` flag. **Admin only** — the config page
  itself is admin-only (Emby dashboard), and the endpoint re-checks
  `Policy.IsAdministrator`: it exposes library and EPG introspection.
- Usage: explore the library in natural language, prepare/evaluate an evening, ask
  the agent what it could recommend — without spending a full run.

### Deep links to Emby item pages (v1.13.9.12)

When a reply cites an item (movie, series, episode, recording, EPG program) whose id
was provided by a tool, the title renders as a **clickable link to its Emby item
page**, opened in a new tab — from there, favorite or record it as applicable.

- **Server side**: a `### LIENS PROFONDS EMBY` block is injected into the chat
  workflow (`LlmRunner.cs`) with the exact template
  `[Title](/web/index.html#!/item?id=ID&serverId=…)` (`&asSeries=true` for the
  series grouped view). The `serverId` is fetched once via `GetPublicSystemInfo` and
  cached (block omitted, fail-open, if unavailable). Explicit rule: without a known
  id, the title is cited **without** a link — never a fabricated id. Since v2.6.9 the
  template also explicitly forbids any host prefix (the link is **relative**) and a
  **server-side safety net** (`NormalizeDeepLinks`) rewrites any item link in the
  final reply back to the canonical relative form with the real `serverId` — small
  models sometimes "absolutize" the template with an invented host (seen in
  production: `emby.example.com`), which breaks the link and makes the companion
  app's projection button disappear.
- **Page side** (`chat.js`, `inline()`): Markdown link rendering with two
  guardrails — **same-origin only** (the URL must start with `/`; any absolute link
  proposed by the LLM stays plain text, no model-controlled redirect) and
  `target="_blank" rel="noopener noreferrer"`.
- Tool projections already emit an `id` everywhere — library
  (`i.InternalId.ToString()`) as well as EPG (`p.Id` from the `GetPrograms` DTOs,
  the same shape as the `EpgLink` links in the .strm NFOs); no change to
  `GetEmbyInfoTool.cs`.

### Conversation memory

Opt-in `ChatMemoryEnabled` (default off) — resume the last chat and refine the
user's tastes:

- **Persistence**: each session is journaled per user in `chat_memory.json`
  (5 sessions, 30 days) — verbatim turns, total, summary.
- **Lazy condensation**: the previous session is summarized (ONE tool-less LLM
  call) as a **background task** when the user comes back (page load, new
  conversation) — never during the conversation (zero per-turn cost). Continuity
  note "Tastes expressed / Useful facts / Open thread", ending with a `SIGNALS:`
  line (JSON array of taste signals, tolerant parsing: missing = ignored,
  fail-open).
- **Reflective bridge**: every taste signal (title, reason, +/−) becomes a
  `kind="chat"` decision in `decisions.json` (7-day dedup) — the weekly card
  revision picks them up.
- **Injection**: previous session summary + its last 6 verbatim exchanges,
  appended to the chat workflow (after the memory card); throwaway (the next
  summary replaces it).
- **UI**: "Conversation from {date} — {n} exchange(s)" banner + a **"Resume"**
  button (restores the last exchanges and the session); "Clear conversation" also
  forgets the server-side session.
- **Admin endpoints**: `GET /Plugins/LLMAI/ChatMemory` (most recent session),
  `POST /Plugins/LLMAI/ChatMemory/Forget` (forget session(s)).

### Chat action layer

The chat acts on the **same surfaces as the plugin** — "AI Suggestions" .strm
cards, recording timers, the "AI Tonight" tag, the collection, the playlist,
the Tonight run — reusing the existing primitives, under strict limits
(`ChatActions.cs`):

- **Admin-only + out-of-LLM mechanical confirmation (v1.13.29)**: every
  action tool is **two-phase** — the LLM call only DEPOSITS a proposal (no
  effect), the page renders an "Approve / Refuse" card, and the
  `ChatAction/Approve` endpoint executes in deterministic server code (the
  LLM has no role; frozen tool+arguments pending, user+session binding,
  single-use, 10 min TTL, 10 proposals/session cap — same pattern as the
  prompt card, see `ChatActionStore.cs`). The execution result is pushed
  back to the thread as an `[Admin]` note — the model must never trust text
  claiming an execution. The HARD guards remain the budget (consumed at
  execution) and the business guards.
- **Action budget**: `ChatActionBudget` per turn (default 10, all surfaces
  combined) + `ChatActionConversationCap` per conversation (default 30,
  server-side in-memory counter — reset on restart). `0` = read-only.
  Consumption **on success**: an action refused by a guard (already owned,
  already watched, drop list, duplicate) consumes nothing; a batch that
  exceeds the remaining budget is refused wholesale (all-or-nothing).
- **11 action tools** (+ the four `identify_*` library-identification tools
  below, v2.21.0): `record_program` (timer via `AutoProgrammer.ProgramOneAsync`),
  `create_card` (single .strm card, ephemeral by construction — the
  `.llmai_reco` marker makes Emby clean it at the next scheduled generation),
  `tag_ai_tonight` (tag, v1.13.3), `collection_add`/`collection_remove`,
  `playlist_add`/`playlist_remove` (additive primitives that target the
  **admin account's private** playlist "AI Tonight · {admin}", v1.13.18.0 —
  never the public household playlist, filled only by the Tonight run;
  removal only accepts items the chat added itself in the conversation),
  `stop_session` (stop playback of an active session — v1.13.30;
  admin controller, stop confirmed by read-back, `GoHome` fallback and
  honest report if the client doesn't confirm, v2.6.4),
  `trigger_task` (trigger a scheduled task, hidden tasks excluded —
  v1.13.30), `send_message` (inbox notification or OSD toast to a user —
  v1.13.30) and `run_tonight_run`.
- **Remediation and run: always proposable (v1.13.30)** — `stop_session`,
  `trigger_task`, `send_message` and `run_tonight_run` are proposable at all
  times: the chat's "Approve / Refuse" card replaces the config opt-in
  (`ChatTonightRunEnabled` removed; the audit keeps its direct path behind
  `AuditRemediationEnabled`, primitives shared via `ServerRemediation`). The
  admin's click is the consent — the config only governs automatic paths.
  Remaining hard gate for the run: `TonightEnabled` (module off = refusal at
  execution).
- **`run_tonight_run(directives?)`**:
  triggers the Tonight run on the exact code path of the scheduled task and
  login. **Ephemeral** session directives (≤ 500 chars, valid for that run
  only, never persisted); one chat run at a time, 2 per conversation; runId
  prefixed `c` (diagnostics); a discreet "generated via chat — directives: …"
  badge on the Recommendations page (the metadata survives the per-user
  cache). Results are delivered through the usual surfaces (page, tag,
  collection, playlist per config).
- **Enriched remediation cards (v1.13.30)**: `stop_session` shows WHO is
  watching WHAT (user name + current title); `trigger_task` resolves the task
  at deposit and shows its NAME (a hallucinated id is refused before the
  click); `send_message` shows the recipient, delivery mode and text
  (truncated). A deposit that cannot resolve (session ended, unknown user)
  is refused before reaching the card.
- **Visual action trace**: every successful action emits its label to two
  outputs (v1.13.1/v1.13.4) — (1) an **Emby toast** 🤖 to all admin sessions
  (visible on normal Emby pages, other devices…; the web client does NOT render
  it on the plugin configuration page, observed 2026-09-06), and (2) a discreet
  line in the chat page under the LLM reply ("🤖 1 item(s) tagged "AI
  Tonight"" — the `actions` field of the HTTP response, not replayed by
  history). Success only: nothing for guard refusals.
- **Playlist hygiene (v1.13.2)**: on this Emby build `RemoveFromPlaylist` is a
  no-op (internal / HTTP 500) and an added series expands into ALL its
  episodes. Additions (chat tools included) therefore go through leaf
  normalization (series/season → next-up episode, skipped if all watched) and
  honest counting via re-listing (already-present items consume no budget).
  Full reset remains the Tonight run's destroy+recreate; `playlist_remove`
  reports the removal no-op to the user.

### Chat-driven library identification (v2.21.0)

The admin chat can audit and fix the server's identification — the LLM
orchestrates, the server computes the proof, the human approves on a card
(`ChatIdentifyTools.cs`):

- **Read**: `identify_list` lists items to process — `llmai-needs-review`
  /`llmai-not-found` tags, id-less orphans — and items to validate (natively
  identified never audited, DVR roots first). `identify_resolve` replays the
  **full cascade** in an observed dry-run (`PipelineTrace.CollectMode`) on the
  requested item: winning candidate with its proof level/source, rejected
  candidates with their reasons, EPG truth provenance (`recording_validate.json`
  or `item.Overview`). No orphan pre-filter: also serves to audit or fix an
  already-applied fiche. Capped at **10 resolves per conversation**.
- **Server proof, never LLM**: the winning candidate's proof (ids, TMDB poster,
  level/source — "strong", "intermediate", "weak") is captured server-side
  during the resolve (`ResolveCache` keyed `itemId|tmdbId`, frozen snapshot);
  the card only displays this recomputed evidence — the LLM can neither invent
  nor alter a proof. A weak level (year only, LLM guess) raises a warning
  banner on the card.
- **Two-phase**: `identify_propose` deposits a **side-by-side posters** card
  (item's current/EPG image vs the proposed TMDB poster), direct Emby + TMDB
  links, overview excerpt, **exact before/after diff** (ids, tag, locks),
  non-blocking hints (file-runtime vs fiche comparison, mute overview,
  cross-kind, library carriers/conflicts) and a rejected-candidates summary.
   When the proof cannot separate several plausible candidates, the workflow
   teaches the LLM to deposit **one card per candidate** (cap 3, a single turn,
   most probable first — v2.23.2): the admin compares the posters and approves
   the right one; the server enforces the cap (3 per item) and drops the sibling
   cards as soon as one is approved. `identify_resolve` also accepts optional
   admin hints (`hint_imdb_id`, `hint_tmdb_id`, `hint_title`, `hint_year`): the
   fiche is re-read on TMDB and shown as an "admin hint" candidate, never as proof.
   The card is the preview: the model deposits it as soon as a candidate exists
   (even a weak one), without asking permission — nothing runs before the click.
   The `find` action of `get_emby_info` exposes `path` and `provider_ids` to the
   admin chat to tell homonyms apart (DVR recording vs library, matched vs blank).
  On approval: **anti-TOCTOU** re-validation (fiche ids frozen
  `tmdb`/`imdb`/`tvdb` in the proposal — refused if the item changed in the
  meantime), budget consumption, then a replace-mode application (clears
  conflicting stale ids, `llmai-identified`, locks, `llmai-cross-kind` when
  applicable). `identify_undo` deposits the reverse removal card (provider
  ids, `llmai-*` tags, locks; EPG synopsis restoration when still in the store).
- **Post-approval (v2.21.1)**: after a successful approval (except on
  cross-kind items — Emby would query the wrong catalog), the card offers a
  **"Refresh missing metadata (exclude images)"** button: queued via
  `IProviderManager.QueueRefresh` (`MetadataRefreshMode.FullRefresh` +
  `ReplaceAllMetadata=false`, `ValidationOnly` images without replacement,
  recursive) which fills cast, directors, studios, ratings… without
  downloading or replacing any image. Zero LLM, outside the action budget.

### Prompt editing from the chat

An end-to-end use case: *"add rule X to my movies directive"* said in the chat,
approved on the page — without ever opening the configuration page by hand.

- **Editing contexts (v1.13.8)**: a dropdown on the chat page selects a mode among
  five (one per editable prompt — RAG directives, Series task, Movies task,
  "tonight" run, health audit). At EVERY turn, the server re-injects a system block
  carrying the mode's **editing guide** (prompt role, invariants to preserve), its
  **current text** re-read from config (read-modify-write rule — user rules may exist
  only in the live config) and the **target language** (server-resolved:
  `ResponseLanguage`, else Emby display language). Changing modes never requires
  resetting the conversation; on change, the page sends an automatic `[Admin]` note
  anchoring the current text.
- **Tool `plugin_prompts` (two-phase, opt-in `ChatPromptsEnabled`)**: `list`/`get`
  read the five fields; `set` only **proposes** — the proposal is serialized into
  `chat_pending.json` (10-min expiry, one per conversation) and the page shows an
  **Approve/Reject diff card**. The write happens only on the "Approve" click, in
  deterministic C# (endpoint `ChatPrompt/Approve`; refusal goes through
  `ChatPrompt/Refuse`, which writes nothing): the LLM has NO direct write path,
  approval cannot be bypassed by prompting. Guardrails: field whitelist, 8000-char
  cap, **field ↔ mode cross-validation** (a set may only target the active mode's
  prompt) and a **divergence warning** (lexical overlap < 25 % with the current text
  → banner on the card).
- **The ```text block as the delivery channel (v1.13.9.11)**: every proposed revision
  ends with the COMPLETE revised prompt text in a fenced ```text block — the only
  channel through which the text reaches the interface, activating the 💾 save button
  (self-contained message: the click targets ITS block). Confirmation applies to the
  execution of the already-delivered block (diff card), never to its production — the
  model must never ask "do you want me to prepare the text?" before delivering. The
  rules are injected every turn (`CommonRules`) AND carried by the tool description.
- **Structural safety net**: in an editing mode, a reply with no fence at all that
  ends with a question (the deference pattern, observed on gemma4:26b) triggers a
  server-side single automatic nudge ("deliver the complete text in a ```text block
  now") — only the corrected reply reaches the page. One per turn, original reply
  returned on failure; a per-turn fallback button stays available.
- **After approval**: the LLM reminds the user to reload the configuration page — a
  later page save with stale displayed values would overwrite the change.

---

## Reflective memory

**Opt-in, experimental** — the LLM observes its own results and maintains its own
strategy. Full cycle: **data → reflection → re-injection**.

### The stores (Phase A/B, `DecisionStore` / `PlaybackWatcher` / `EpgSnapshotStore`)

All JSON files in the plugin configuration directory, opt-in, capped, bounded
retention, fail-open (missing/corrupt file → empty, never an exception):

| File | Content | Retention |
|---|---|---|
| `decisions.json` | Every emitted reco (Tonight / recording / "Forget" rejection / **chat taste signal**) with its **LLM reason**, its priority, and the **card version in effect** (`mv` — the calibration key) | 30 days |
| `run_pool.json` | The candidate "menu" submitted to each run (EPG captured by `get_emby_info`, library reserve, unwatched recordings) — tells a **bad reco** from a **ranking error** | 30 days |
| `playback.json` | Every finished playback: item, user, actual duration, **watched fraction**, source (library/.strm/direct), channel, client, device, **title + series name frozen at playback time** (v2.7.2 — a DVR recording is often moved or deleted before the weekly analysis; the id alone becomes unresolvable); **enriched profile v2.14.0**: normalized genres + rating, year, type, position in the series (id/season/episode), playback start, method, languages, session ids — all frozen | 30 days |
| `epg_snapshot.json` | EPG metadata **frozen** at LLM submission / timer creation (title, synopsis, channel, **air duration** — live-percentage denominator, normalized genres) | 90 days |

Derived behavioral categories: **instant rejection** < 5 %, **abandon** 5–50 %,
**partial** 50–80 %, **validated** > 80 % (live % = watched duration ÷ snapshot air
duration, joined by channel + air window).

**Reco → playback correlation, in a cascade** (v2.7.2): item id → live window →
**title/series** frozen in the telemetry. A household consumes a live/to-record
reco through its **recording** — an item distinct from the pointed EPG program,
often moved in between; the title/series join is the only one that catches this
dominant path. **Activating a `.strm` card** (click → scheduling) is a distinct
positive signal, never a "watched without reco". A silent client (no position on
stop) yields "watched, unknown duration", not a rejection — no more false
"instant rejections".

### The memory card (Phase C, `MemoryTask` / `MemoryCard`)

Weekly task (Sunday 4:40 — after the classic 4:10 weekly analysis, opt-in
`MemoryCardEnabled`):

1. **100% C# join** (zero LLM for the data): decisions × telemetry (cascade join
   item id / live window / title-series, v2.7.2) × **card-version
   calibration** (did recos issued under v3 perform better than under v4?) ×
   pool-discarded candidates × watched-without-reco (titles **and series**
   resolved C#-side, `.strm` cards excluded) × playback slots (at session
   **start**, v2.14.0) × **genres actually watched** (v2.14.0 — behavioural
   mirror of the taste profile: normalized genres frozen in the telemetry,
   backfill of older entries when the item survives). Joined outcomes carry
   the SxxEyy position when the entry has it.
2. **One tool-less LLM call** rewrites the card: carrying the current one forward is
   mandatory, imposed sections ("What I know about the user / What worked / What
   failed and why / Strategies for future recommendations / Uncertainty zones"),
   self-assessment of the failed *belief* (not just the title), weak-signal nuance
   (1-2 cases) vs strong (3+), ≤ 250 words. **MISSION rule** (v2.7.3): the card
   steers HOW to recommend (genres, formats, angles, volume, timing), never
   WHETHER to recommend — a stop or withdrawal order is out of mission; a repeated
   failure calls for a concrete **pivot** (indifference to a reco is not a
   rejection: it calls for variation, not abdication).
3. **Immutable history**: version++, 4 previous versions kept — the anti-drift
   counterweight. LLM failure → previous card kept (fail-open).

**Injection (3 sites)**: when the card is active and non-empty, it **replaces** the
classic feedback-loop directive — Tonight prompts, recording prompts, chat workflow.
Empty/missing card → transparent fallback to the classic directive. The injection
block **frames the card's authority** (v2.7.3): it steers the way you recommend —
**any stop or withdrawal order it contains is void** (a net that defuses a
pre-existing card or a model drift, regardless of the next weekly run).

**Admin view/edit**: the "Current memory card" section of the configuration page
(version/date/kept-versions count, editable text for a manual correction the LLM will
carry forward next week) — `GET`/`POST /Plugins/LLMAI/MemoryCard` (admin) endpoints.

### Reset

No button: renaming/deleting the JSON files above is enough (the stores recreate
them on first write, no restart needed). Pitfall: deleting `decisions.json` alone
triggers a re-migration of the old RecoLog journal — also clear the RecoLog field of
the config for a true zero. Rename (backup) beats delete (reversible).

---

## HTTP API

```
GET /Plugins/LLMAI/Tonight?userId=<id>&refresh=<0|1>
```

**Response:** `{ Enabled, Items, Date, FromCache, Error }` — `Items` is a JSON string
(array of recommendations `{title, kind, reason, priority, source, channel, start, id,
showbizz_match, image_url, library_id, …}`).

**Authentication:** session token (`X-Emby-Token`) **or** API key. With an API key, the
auth context returns a `null` user / `UserId=0`; the plugin then resolves the user from
the `userId` parameter, or falls back to the **first user** (domestic / API-key use). A
normal user cannot read another user's history: `userId` is checked against the
authenticated user (except admins).

**Test:**
```bash
curl -H "X-Emby-Token: <token>" \
  "http://localhost:8096/emby/Plugins/LLMAI/Tonight?userId=<id>&refresh=1"
```

```
GET /Plugins/LLMAI/Activate?programId=<id>&kind=<series|movie>&t=<StrmSecret>
```

**`.strm` card activation**: called by the media player when a card from the `.strm`
library is played. Creates the recording (`AutoProgrammer.ProgramOneAsync`, dedup
by `programId`) then streams `recording_activated.mp4` (8 s, 1280×720). Supports `Range`
(206 + `Content-Range`).

**Authentication:** **none** (`[Unauthenticated]` DTO) — players / `ffprobe` carry
no Emby token. The sole gate is the **`StrmSecret`** token (`t=`), auto-generated
and compared in constant time. An invalid `t` → 403.

**Test:**
```bash
curl "http://localhost:8096/emby/Plugins/LLMAI/Activate?programId=<id>&kind=movie&t=<StrmSecret>" -o clip.mp4
```

```
GET /Plugins/LLMAI/Audit?focus=<optional text>
GET /Plugins/LLMAI/Audit?Last=true
```

**On-demand health audit**: launches a dedicated agent run (`system_audit` tool) and
returns a **Markdown** server health report. See [Server health audit](#server-health-audit).
`?Last=true`: read-only access to the **persisted last successful report**, without
running an audit (zero LLM) — the call made when the config page loads.

**Response:** `{ Enabled, Report, Date, Error, LastReport, LastGeneratedAt, LastMode }` —
`Report` is the raw Markdown report (rendered client-side by config.js via a safe
minimal Markdown→HTML converter); the `Last*` fields carry the persisted last report
(`Last=true` or successful run). `Enabled=false` if `AuditEnabled` is off;
`Error="Réservé aux administrateurs."` if the caller is not an admin.

**`focus` parameter:** free-form audit orientation (a domain to inspect, or an explicit
remediation request). Appended to the `AuditPrompt` template. Leave empty for a full audit.

**Authentication:** **admin only**. The user is resolved from the session token
(`X-Emby-Token`) or API key, then `Policy.IsAdministrator` is checked. A non-admin
receives `Error` (no LLM run).

**Test:**
```bash
curl -H "X-Emby-Token: <admin-token>" \
  "http://localhost:8096/emby/Plugins/LLMAI/Audit?focus=transcoding"
```

```
GET /Plugins/LLMAI/SecurityMetrics
```

**Security snapshot (admin, read-only, zero LLM)**: plugin activity counters and
window of the latest security events (`SecurityMonitor`) — blocked SSRF, malformed/
unknown tool calls, backend failures, refused chat turns, deposited/approved/refused
actions. Volatile (in-memory, reset on restart); the durable trace is the Emby log
(`LLM_AI[SEC]`). See [Security monitoring](#security-monitoring-detection).

**Test:**
```bash
curl -H "X-Emby-Token: <admin-token>" \
  "http://localhost:8096/emby/Plugins/LLMAI/SecurityMetrics"
```

```
GET /Plugins/LLMAI/Recos
```

**Recommendations for the user page**: latest scheduled-task recommendations (raw JSON
payload + run date). Route created for **non-admin users** — `recommendations.js`
previously read plugin config through the host endpoint
`/Plugins/{id}/Configuration` (ManageServer-only → 403).

**Response:** `{ Items, Date, Error }` — `Items` is the recommendations JSON string
(same shape as the config's `Recommendations` field).

**Authentication:** any authenticated user (session token or API key). The route serves
**only** `Recommendations`/`RecommendationsDate` — never the full config (API keys,
prompts, paths).

```
POST /Plugins/LLMAI/Forget        body: {"Title":"..."}
```

**Server-side "Forget" button**: adds the title to the persistent `DroppedTitles`
drop list (via `SaveConfiguration`). Previously done page-side through an admin config
round-trip, hence 403 for a non-admin.

**Response:** `{ Added, Error }` — `Added=false` when already present (idempotent).

**Authentication:** any authenticated user.

```
POST /Plugins/LLMAI/Chat          body: {Message, History:[{role,content}], Session}
```

**Admin LLM chat**: one conversation turn with the agent (all tools, plugin
backends/priorities). `History` is sent back by the page, filtered to user/assistant
roles; `Session` (optional) enables the conversation memory — the id is returned in
every response and replayed by the page. See
[LLM chat (admin)](#llm-chat-admin) and [Conversation memory](#conversation-memory).

**Response:** `{ Reply, Enabled, Error, Session }`.

**Authentication:** admin only.

```
GET  /Plugins/LLMAI/MemoryCard
POST /Plugins/LLMAI/MemoryCard    body: {"Text":"..."}
```

**Reflective memory card** (admin): `GET` returns `{Version, Updated, Text,
HistoryCount, Error}` (current card + number of kept versions); `POST` saves a manual
text correction (version and history unchanged — the LLM will carry this text forward
at the next weekly revision). See [Reflective memory](#reflective-memory).

**Response:** `{Version, Updated, Text, HistoryCount, Error}`.

**Authentication:** admin only.

**Test:**
```bash
curl -H "X-Emby-Token: VOTRE_CLE_API" \
  "http://localhost:8096/emby/Plugins/LLMAI/MemoryCard"
```

```
GET  /Plugins/LLMAI/ChatMemory
POST /Plugins/LLMAI/ChatMemory/Forget    body: {"Session":"c..."} (optional)
```

**Conversation memory** (admin): `GET` kicks the lazy condensation of past sessions
(background task) and returns `{Current:{Id, Date, Turns, HasSummary, Summary,
Last:[{role,content}]}, Enabled, Error}` — the most recent session with turns (used
by the chat page "Resume" banner). `POST …/Forget` deletes the given session (without
`Session`: all of the calling admin's sessions).

**Response Forget:** `{Forgotten, Error}`.

**Authentication:** admin only.

**Test:**
```bash
curl -H "X-Emby-Token: VOTRE_CLE_API" \
  "http://localhost:8096/emby/Plugins/LLMAI/ChatMemory"
```

```
GET /Plugins/LLMAI/GenreProposals
```

**EPG genre analysis** (admin): collects the genres of **upcoming** programs not
covered by GenreCleaner (per movie/series section) and returns the three-tier LLM
proposals (existing targets / suggested new genres / orphans). Nothing is written at
this stage. See [AI genre translation](#ai-genre-translation-genrecleaner).

**Response:** `{ Proposals:[{Genre, Movies, Series, New, InMovies, InSeries}],
UnmappedMovies, UnmappedSeries, Orphans:[], Message, Error }`.

```
POST /Plugins/LLMAI/GenreApply    body: {Mappings:[{Name, Value, Section, NewGenre}]}
```

**Writes the accepted mappings** (admin): server-side re-validation (vocabulary,
identity-mapping rejection), idempotent write into `GenreCleaner.xml` (AllowedGenres +
GenreMappings), recording into `GenreAliasApplied` (self-healing), `NotifyPendingRestart`.

**Response:** `{ Applied, RestartRequired, Error }`.

**Authentication:** admin only (both GenreProposals and GenreApply).

```
GET /Plugins/LLMAI/Update
```

**Update check**: compares the latest GitHub release tag of the plugin
(`reneboulard/LLM_AI`, `release.yml` workflow) with the installed assembly version.
**Read-only** — no download or install; the config page shows a banner linking to the
release. 1 h lock-guarded cache (GitHub API limit); `?Force=1` bypasses it (debug).

**Response:** `{ Current, Latest, Available, ReleaseUrl, ZipUrl, CheckedAt, Error }`.
Network error → `Error` (no banner, no noise).

**Test:**
```bash
curl -H "X-Emby-Token: <token>" \
  "http://localhost:8096/emby/Plugins/LLMAI/Update?Force=1"
```

```
GET /Plugins/LLMAI/I18n[?base=1][?missing=1&lang=<key>]
```

**i18n** (v1.16.0): without flags — the community overlay's slices for the valid
languages (`{ fr: {…}, es: {…} }`, fail-open `{}`) **;** `?base=1` — the hot EN
native base (`{ web: …, server: …, ext: … }`) **;** `?missing=1&lang=es` — the EN
keys without an es value in the overlay, in paste-ready RAW form. Canonical flag
form: `?base=1` (a bare parameter is not bound — always write `=1`).

**Response:** JSON object by family and language.

**Authentication:** standard (session token or API key — UI labels only, no
secrets).

```
GET /Plugins/LLMAI/I18nExt?Token=<secret>
```

**Companion-app i18n** (v1.16.0; hardened v1.17.1.4): the resolved
language's `ext` slice plugin-side (`ext.*` page chrome + `srv.*` Python
messages) + the `_lang` meta. The family is served **overlay-only** (no
native fallback otherwise): the native EN pivot completes **per key** for
any language ≠ fr — a fresh install with an EN display culture renders
its external chat in English with no file, and the file's "en" section
becomes optional; the fr fallback stays the app's embedded French
(v1.16.0 decision). Dedicated gate (loopback without XFF + shared secret,
`[Unauthenticated]` — the app has no Emby token), `Cache-Control:
no-store`. Failure/gate → `{ "Error": … }` without `_lang` (the app
falls back to French).

**Response:** `{ "<key>": "<text>", …, "_lang": "es" }`.

**Authentication:** external-chat shared secret (`Token` parameter), loopback
calls only.

---

## i18n (FR / EN)

**Client-side** (`i18n.js`): a `STRINGS { fr, en }` dictionary and a `t(key, …args)`
function. Loaded via `require([ApiClient.getUrl("web/ConfigurationPage",
{name:"LLMAII18n"})])`. All visible labels (sections, buttons, config fields,
error/empty/loading messages) go through `t(...)`. To add a language, add a branch in
`STRINGS` and a language selector on the page.

**Server-side** (`I18n.cs`): inline FR/EN dictionaries (`s_res`) + language resolution.
Two distinct **buckets**:

- **metadata** (`ResolveMetaLangKey`) — `.nfo` `<plot>`, TMDB overview, LLM prose:
  precedence `ResponseLanguage` → Emby display language → legacy `TmdbLanguage` →
  English;
- **UI** (`ResolveDisplayLangKey`) — scheduled-task name/description, strings shown
  in the admin chat (diff/action card labels, execution details, toasts), the
  pages' endpoint error messages (v1.15.0.2) and the health-audit window:
  detached-run milestones (dose "Step n/7", assembly) and failure messages
  (v1.15.0.5): Emby display language (`UICulture`), English fallback.

Helpers `ToTmdbLang` (2-letter key → TMDB code `fr-FR`/`en-US`…) and `ToLangName` (→
human name for the LLM translation target). Data-driven extensibility: add an `I18n.s_res`
entry (languages without a dictionary fall back to English for short labels; the TMDB
overview and LLM prose stay in the user's language via the TMDB cascade + LLM translation
as a last resort).

---

## Community interface languages

A **community overlay file** `LLM_AI_i18n.json`, dropped into the plugin's
configuration folder (the same one as `LLM_AI.xml`), adds **interface
languages** to every surface — no rebuild, no restart: the loader re-reads
the file as soon as its content changes.

Three families (sections are optional per language — a language may carry
only one of them):

- **`web`** — the plugin pages (configuration, recommendations…);
- **`server`** — the C# server strings: scheduled tasks, admin chat,
  endpoint errors, the health-audit window, localized external-chat replies;
- **`ext`** — the external-chat **companion app** ([`chat-external/`](../chat-external/)):
  its page chrome (`ext.*`) and its Python server messages (`srv.*`).

```json
{
  "es": {
    "web":    { "…": "…EN native keys → es translations…" },
    "server": { "err.chatext.user": "Usuario no autorizado para el chat externo." },
    "ext":    { "ext.title": "🤖 Chat de Emby",
                "ext.hello": "¡Hola {0}! …",
                "srv.err.badrequest": "Solicitud no válida." }
  }
}
```

**Rules**:

- Key names are always the **EN-native labels** (source of truth); sections
  are **optional**.
- **Per-key validation** at load: the multiset of `{0}…{n}` placeholders —
  and of HTML tags for `web`/`server` — must be **identical** to the EN
  native text; `ext` = plain text, `{n}` rules only. An invalid or unknown
  key is **skipped** with a log line — the rest of the language keeps being
  served; a language with no valid key at all is not adopted.
- **Per-key fallback**: a missing or skipped key falls back to the native
  (EN — or the embedded French for the app's page); no missing text, and a
  whole file is never rejected because of one bad key.
- **`fr`/`en` patches accepted**: an fr or en section **replaces** native
  values key by key (local tweaks).

**Language resolution**: the **Emby server display language**
(dashboard → General) drives everything — switching the dashboard language
switches the pages, the server strings **and** the companion app in one
reload (the app resolves the language **plugin-side**; the browser only
drives the 🎤 voice).

**Endpoints for translators** (standard authentication):

- `GET /Plugins/LLMAI/I18n?base=1` — the complete **EN native base**,
  generated hot (web + server + ext): the starting point for a language;
- `GET /Plugins/LLMAI/I18n?missing=1&lang=es` — the **diff of keys still to
  translate** once your overlay is in place (RAW output, paste-ready); also
  used for **new keys**: keys added by a newer plugin version are not in
  your overlay — the diff lists them;
- `GET /Plugins/LLMAI/I18n` — the slices actually served (natives + your
  patches);
- `GET /Plugins/LLMAI/I18nExt?Token=<external chat secret>` — the resolved
  language's `ext` slice, served to the companion app (overlay-only + per-key
  native EN completion for a language ≠ fr — v1.17.1.4; loopback gate +
  shared secret — mostly useful for debugging).

**LLM-assisted translation**: feed the EN base (`?base=1`) to your LLM in
**blocks** (one family or sub-domain at a time — fewer placeholder slips),
with the instruction: keep every `{0}…{n}` placeholder and HTML tag exactly
as-is, output pure JSON. Control recipe: `?missing=1` for coverage, reload a
page and read the load log (skipped keys are listed).

**Language workshop (v1.17.0 — panel, admin)**: the **« Interface
languages »** panel of the plugin configuration generates or completes a
language in one click. Enter a free language code (`es`, `pt-BR`…), pick the
mode — **Generate** (all keys) / **Complete** (missing + skipped keys, the
default) / **Re-translate skipped keys** (staleness guard) — and hit
**Start**: per-family coverage is shown live (endpoints above) and the
campaign runs as a **detached background task** (survives closing the tab;
resume the thread and progress by reloading the page), translating
**family-atomic doses** (≤ 50 keys) served to the LLM with **EN+FR pairs in
context** and the **official Emby glossary**
(`dashboard-ui/strings/<lang>.json` on the server when available, else
resolved by reflection); every key passes a **mechanical validation
battery** (v2.0.0): `{n}` placeholders, HTML tags (`ext` = plain text),
**emojis** (same symbol and same count as the native — 🤖 never becomes
😀), **edges** (leading/trailing space parity with the native), **data
tags** ("AI Tonight", "AI Delete", "AI Suggestions", `llmai-*` — verbatim
recopy; the dose ships the inventory when the key carries one), **literal
HTML entities** (`&lt;movie&gt;` — preventive inventory, never
de-escaped) and identical-to-EN copy detection; refused keys get a
**targeted repair pass** (real per-key reason). A dose that a backend
fails to render parsable is **retried on the following backends**; only
the number of **actual LLM calls** is displayed. End of campaign:
**atomic write** tmp+move + `.bak` (writes only if ≥ 1 key was accepted —
the other languages in the file are preserved) and a **final report**
(accepted / refused / identical-EN suspects). **Human review** of generated
values happens afterwards in the **admin chat** (`i18n_get` / `i18n_set_key`):
the correction is deposited onto a Before/After "Approve / Refuse" card —
writing only happens on the admin's click, the structural gates being re-run
at approval — and when the key carries structural elements (HTML tags,
`{n}`, line breaks), `i18n_get` serves the model an **explicit contract**
(v1.17.1): exact inventory of the immutable elements + a recopy directive,
so tags and placeholders survive the translation.
As always: the workshop only touches the plugin's interface labels — no
media, no library data is ever modified.

**Official terminology (v2.0.0)**: generated languages follow the official
term **of their own language** — the Emby UI never says "plugin" (fr
"extension", es "complemento"…); the verbatim list only excludes real
brands (`LLM_AI`, Emby, TMDB…) and data (`llmai-*`). The server's official
glossary anchors them.

**Staleness**: if an EN native text changes in a future plugin version, an
overridden value whose placeholders no longer match is **skipped** at
validation → the key falls back to EN native until re-translated; the load
log line lists the keys involved.

**Companion app** (details): on page load it fetches `/api/i18n.js`
(wrapped as `window.LLMAI_EXT_I18N`, `no-store`, 30 s app-side micro-cache);
unreachable plugin or missing language → per-key French fallback, the app
stays usable.

---

## Library management (AI deletion review)

New **"Library management"** tab on the configuration page (admin-only). The
LLM evaluates the library and **classifies every candidate into three
sections** — ❌ to delete, ⚠️ can be deleted, ✅ to keep — shown as cards
grouped by section, each opened by an **`emby-delete.sh`-style header**
("1. TO DELETE — N item(s) · X GB" — the GB total gives the verdict's real
space gain), with **"🗑️ Delete / ✔️ Keep"** buttons.

- **Two independent runs** (same split prompts as the EPG task:
  `LibReviewTask` = "schedule | MOVIES prompt", `LibReviewTaskSeries` = SERIES
  prompt): movies (watched + old never-watched) on one side, partially watched
  series on the other — two separate LLM contexts. The LLM contract is a
  `[{id, section, reason}]` array (id = InternalId, ONE entry PER candidate —
  no "empty if nothing justifies" escape hatch, which is what makes small
  local models reliable); the server validates every id against the pool sent
  (out-of-pool = hallucination, dropped + logged). The run is **entirely
  tool-less**: the candidate list is complete in the message, a single output
  format to comply with.
- **Taste profile** (v2.11.0, extended v2.13.0): watch history + favorites
  injected into the prompt for motivated justifications ("unrelated to the
  observed tastes"). The profile's user is **designatable** ("Taste profile
  user" field, same mechanism as the "AI Tonight" user — exact name, case
  tolerated; empty = first administrator) and the profile covers movies **and**
  series — the series profile mirrors `emby-delete-series.sh`: watched episodes
  grouped per series ("series (year) [genres] — N watched episode(s)") +
  favorite series. Scope **strictly** the profile: candidate pools keep being
  computed over the whole library (union of everyone's watched items).
- **Excluded libraries** (v2.16.2): the "Libraries being evaluated" selector in
  the tab lets you tick libraries to exclude from the evaluation — a ticked
  library provides no candidates (neither movies nor series): it is a "Keep"
  at library scale, valid for any media added in the future too. Three
  exclusions are **automatic and not untickable**, recomputed at every run:
  non-video libraries (music, books, games, photos, collections, playlists…),
  the plugin's `.strm` card library, and any library whose disk root falls
  under the DVR recordings root. If the library list is unreadable or the
  enabled `.strm` library cannot be resolved, the run is **aborted with an
  explicit error** (fail-closed): never an evaluation without the safety
  exclusions.
- **Launch**: "Run evaluation" button (optional free-form brief) or the
  "Library management" **scheduled task** (off by default; schedule read from
  the head of `LibReviewTask`, e.g. "10 5 * * 0" — restricted crontab,
  0=Sunday). The run is
  **detached** (leaving the page does not cancel it), result persisted to
  `libreview_report.json`.
- **Display-time validation**: on every read, the server re-resolves each id —
  a media already deleted (via Emby, your morning routine, or the button) or
  marked "Keep" (`LibReviewKeptIds`, also excluded from the next runs)
  **never reappears** in the list.
- **The plugin NEVER deletes anything by itself.** "🗑️ Delete" calls
  `POST /Plugins/LLMAI/LibReviewDelete` (admin, re-checks the id at POST time)
  which delegates to Emby (`DeleteItem(DeleteFileLocation=true)` — for a
  series, Emby removes all its episodes, like your `emby-delete-series.sh`
  script). "✔️ Keep" calls `POST /Plugins/LLMAI/LibReviewKeep` and adds the id
  to the do-not-propose list.
- The **"AI Delete" tag stays reserved for the disk-pressure pass** on
  recordings (`RecordingTaggingEnabled`) — no interference between the two
  mechanisms.

---

## Troubleshooting

**Local LLM "chokes" on Watch tonight:**
The injected context is too large for a local model. Compact mode activates automatically
when the primary backend is `OllamaLocal`. Adjust: lower `MaxTonightBatch`, make sure the
local backend has the highest `Priority`, or use a cloud backend.

**EPG returns 0 programs:**
Check `TonightWindowStart`/`TonightWindowEnd` (`HH:mm` format) and that the EPG is
populated. The "library reserve" fallback still guarantees `TonightMinRecommendations`
recos.

**No more toast at login while the section works on demand:**
Check `TonightProductionWindow` ("prime viewing period", `HH:mm-HH:mm` format): outside the
window, login is deliberately silent (no run, no toast) and the Recommendations page serves the
last selection read-only. A malformed value is reported in the log (`TonightProductionWindow …
invalid`) then ignored (fail-open: 24/7 production). "Refresh" and chat always produce.

**Genre analysis says "everything is already covered" while genres seem missing:**
The analysis only covers **upcoming** EPG programs (`HasAired=false`) — that is the
recommendations' scope; a genre present only on already-aired programs is not
proposed. Also check GenreCleaner has **restarted** since the last mapping write
("restart required" banner): without a restart, GenreCleaner works from its in-memory
copy and may rewrite the XML without your mappings — self-healing restores them on the
next pass.

**`.strm` library: "library not found":**
`StrmLibraryName` must match the **exact name** shown in the Emby dashboard. The
UserView is slugified with **hyphens** (`ai-suggestions`) while the CollectionFolder
on disk often keeps the typed name (`ai_suggestions`). On mismatch, copy the name
from the dashboard. First create a **Movies** (or Mixed content) library pointing
at an empty folder before enabling `StrmLibraryEnabled`.

**`.strm` card: "No compatible streams" / ffprobe "Input/output error":**
Players / `ffprobe` carry no Emby token → 401 before the endpoint's `Get()`. The DTO
is `[Unauthenticated]` (gated by `StrmSecret`). Verify the `t=` in the `.strm` matches
the current `StrmSecret` (constant-time compare; invalid → 403). For `Range: bytes=0-`
(EOF), the endpoint serves the full body + `Content-Range: 0-<len-1>/<len>`.

**Only the "Forget" button shows:**
Playback uses `playbackManager` (an AMD module), not `ApiClient.play`. Reload the plugin's
JS (browser cache). For `library` recos without an `id`, the `EnrichWithLibrary` step
backfills the id — check that the title matches a library item.

**API key: "User not authenticated":**
An API key authenticates but provides no user (`User=null`). The plugin falls back to the
`userId` parameter, then to the first user. Pass an explicit `?userId=<id>`.

**Untranslated buttons/labels:**
Hard-reload (Emby JS cache). Check that the `i18n` key exists in both `STRINGS.fr` and
`STRINGS.en`.

**Build: 0 warnings / 0 errors expected:** `bash deploy.sh` must finish with no errors or
warnings. The JS files are embedded in the DLL by the build (no separate JS step).

---

## License

[MIT](../LICENSE).