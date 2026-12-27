# Product Requirements Document (PRD): Coach

**Coach** is a self-hosted personal habit, goal, and routine coaching application with two-way Google Calendar scheduling, anti-breaking behavioral guardrails, optional local-LLM coaching (`Ollama` or OpenAI-compatible `/v1` host), and an embedded Model Context Protocol (**MCP**) server. Build lasting habits without fragile all-or-nothing streaks, protect your time on a dedicated `"Coach"` Google Calendar, and optionally harness a LAN LLM for planning, pattern spotting, briefings, and SOS rescue—while remaining 100% fast, private, and deterministic when the LLM host is offline or disabled.

> [!NOTE]
> **Document Scope:** This PRD defines the functional requirements, domain model, behavioral invariants, scheduling and AI architecture, user workflows, and phased roadmap for **Coach**—built on `.NET 10`, `Entity Framework Core 10` (SQL Server), and `Angular 22` (Material 3) for self-hosted Docker / TrueNAS Scale deployment.

---

## 1. Executive Summary & Product Vision

**Coach** solves four everyday frustrations that cause people to abandon habit trackers and goal apps:

1. **Fragile All-or-Nothing Streaks:** One sick day, late meeting, or travel week resets a 40-day streak to zero—triggering the "what-the-hell" effect and total abandonment. Coach replaces brittle streak punishment with rolling consistency, Habit Strength, flexible cadences, planned Skip/Rest/Vacation passes, Minimum Viable fallbacks, and _"Never Miss Twice"_ recovery prompts.
2. **Disconnect Between Goals & Daily Actions:** Lofty goals sit forgotten in notes apps while habit checklists drift into mindless busywork. Coach links Goals (with optional deadlines, numeric targets, and Milestone checkpoints) directly to recurring Habits and named Routine Stacks—while also supporting standalone habits and standalone goals cleanly.
3. **Wishful Scheduling & Calendar Collisions:** Habit apps tell you _what_ to do without checking whether your calendar actually has room. Coach reads your selected Google Calendars (plus optional private `.ics` feeds), proposes realistic daily/weekly time blocks using a **Propose & Confirm** workflow, writes exclusively to a dedicated `"Coach"` secondary Google Calendar, and offers 1-click conflict rescue when meetings land on top of your plan.
4. **Zero-Context Trackers vs. Cloud-Only AI Coaches:** Generic trackers ignore _why_ you slipped, while cloud AI coaches send intimate journal entries and schedules to third-party servers. Coach runs self-hosted on your homelab with strictly private per-user accounts and optional LAN LLM integration (`Ollama` or OpenAI-compatible `/v1`) plus a native `/api/mcp` server for external assistants.

### Core Product Pillars

1. **Resilient Habit & Goal Architecture:** Unified Goals, Milestones, Life Areas, Routine Stacks, and flexible Habits (`Build`, `Quit/Avoid`, `Quantitative/Timed`) engineered around consistency, Minimum Viable fallbacks, and anti-breaking guardrails.
2. **Two-Way Google Calendar & Conflict-Resilient Scheduling:** Dedicated `"Coach"` sub-calendar for writes, multi-calendar + `.ics` read awareness, deterministic **Propose & Confirm** daily/weekly planning, and 1-click conflict rescue.
3. **Optional LAN Local LLM Coaching & Native MCP (`/api/mcp`):** Shared admin-configured LLM connections/profiles with SQL-backed offline-queue resilience, per-user AI opt-in and Coach Personas, five focused AI coaching features (zero silent mutations), and full user-scoped MCP read/write tools.
4. **Calm, High-Signal Daily Execution & Analytics:** Unified Today timeline + checklist, wake-locked Focus Timer, SignalR live multi-device sync, offline-tolerant PWA check-in queue, VAPID Web Push nudges with quiet hours, and calm Material 3 analytics without noisy XP/badge gamification.

---

## 2. Target Users, Tenancy & Operating Context

| Persona / Actor                          | Primary Surfaces                                          | Key Workflows                                                                                                                                                     |
| :--------------------------------------- | :-------------------------------------------------------- | :---------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **Individual Users**                     | **Mobile PWA (`360px+`)**, **Tablet**, & **Desktop**      | Managing private goals, habits, and routines; daily Today check-ins, morning/evening rituals, Focus Timer, Urge/SOS Rescue, Google Calendar planning, and analytics. |
| **Instance Admin (`User.IsAdmin`)**      | **Admin Settings UI** / Environment Config                | Managing shared LAN LLM connections/models/profiles (concurrency, rate limits, quotas) and instance-level Google OAuth2 client credentials (`ClientId`/`Secret`). |
| **External AI Assistants (MCP Clients)** | **Claude Desktop, Antigravity, Open WebUI, Voice Agents** | Reading Today's plan, logging habits/slips, creating/updating goals & habits, inspecting/resolving calendar conflicts, and fetching weekly briefs via `/api/mcp`.    |

### Tenancy & Operating Assumptions

- **Strictly Private Per-User Accounts:** Unlike household-shared apps (e.g., LocalRoast), every authenticated user on a Coach instance owns an **isolated, strictly private** workspace. Every personal domain entity (`LifeArea`, `Goal`, `GoalMilestone`, `RoutineStack`, `Habit`, `HabitLog`, `VacationPass`, `DailyCheckIn`, `CalendarConnection`, `IcsSubscription`, `ExternalCalendarEvent`, `ScheduledBlock`, `CoachAiJob`, `WeeklyCoachingBrief`, `CoachProposal`, `CoachConversation`, `CoachMessage`, `UserCoachPreferences`) is strictly scoped by `UserId`. Single-item access across users must return `ForbiddenException` (`403`).
- **Admin-Managed Shared Instance Infrastructure:**
  - `LlmConnection`, `LlmModelConfiguration`, and `LlmModelProfile` records are instance-level resources managed by `User.IsAdmin` (or seeded from `Llm__*` environment variables).
  - Google OAuth2 app credentials (`GoogleCalendar:ClientId`, `GoogleCalendar:ClientSecret`, `GoogleCalendar:RedirectUri`) are configured once at the instance level.
  - Each individual user independently controls their own AI opt-in toggle, Coach Persona preset, personal context note, active/quiet hours, and personal Google Calendar OAuth2 connection/tokens.
- **TrueNAS Scale / Homelab HTTPS Environment:** Coach runs as a unified container (`49758:8080`) behind a local HTTPS reverse proxy (Nginx Proxy Manager, Caddy, or Traefik) with WebSocket upgrade support enabled for SignalR (`/api/hubs/coach`). HTTPS unlocks browser `navigator.wakeLock` (Focus Timer) and VAPID PWA Web Push notifications.
- **Decoupled LAN LLM Host:** The local LLM server (`Ollama`, `LM Studio`, `llama.cpp`, or `vLLM`) may be busy, loading weights, or powered off. Coach's core web UI, habit check-ins, adherence math, scheduling engine, Focus Timer, SOS Rescue, and analytics remain **100% instant and deterministic** when the LLM host is offline or disabled, while asynchronous AI jobs queue safely in SQL Server (`WaitingForLlmHost`). Single-GPU homelab hosts default to `MaxConcurrentRequests = 1`.

> [!IMPORTANT]
> **Explicit Deferred & Excluded Scope:**
> - **Opt-In Shared Goals & Habits (Implemented in Milestone 5):** Users can explicitly invite others on the same instance by username or email to share specific Goals or Habits as `Collaborator` or `Viewer` (read-only accountability). All unshared data remains strictly private.
> - **Noisy Gamification (Excluded):** XP points, life-area leveling systems, confetti bursts, and unlockable badge walls are intentionally excluded in favor of calm, high-signal Material 3 analytics.

---

## 3. Domain Model & Core Entities

```mermaid
erDiagram
    USER ||--o| USER_COACH_PREFERENCES : "configures"
    USER ||--o{ PERSONAL_ACCESS_TOKEN : "mints for MCP"
    USER ||--o{ LIFE_AREA : "owns"
    USER ||--o{ GOAL : "owns"
    USER ||--o{ ROUTINE_STACK : "owns"
    USER ||--o{ HABIT : "owns"
    USER ||--o{ VACATION_PASS : "schedules"
    USER ||--o{ DAILY_CHECK_IN : "records"
    USER ||--o| CALENDAR_CONNECTION : "links Google"
    USER ||--o{ ICS_SUBSCRIPTION : "subscribes"
    USER ||--o{ EXTERNAL_CALENDAR_EVENT : "caches"
    USER ||--o{ SCHEDULED_BLOCK : "plans"
    USER ||--o{ COACH_AI_JOB : "queues"
    USER ||--o{ WEEKLY_COACHING_BRIEF : "receives"
    USER ||--o{ COACH_CONVERSATION : "chats"

    LIFE_AREA ||--o{ GOAL : "categorizes (optional)"
    LIFE_AREA ||--o{ HABIT : "categorizes (optional)"
    GOAL ||--o{ GOAL_MILESTONE : "breaks into"
    GOAL ||--o{ HABIT : "supported by (optional)"
    ROUTINE_STACK ||--o{ HABIT : "chains"
    HABIT ||--o{ HABIT : "stackedAfter (optional)"
    HABIT ||--o{ HABIT_LOG : "records"
    VACATION_PASS }o--o{ HABIT : "pauses (optional subset)"

    ROUTINE_STACK ||--o{ SCHEDULED_BLOCK : "time-blocks"
    HABIT ||--o{ SCHEDULED_BLOCK : "time-blocks"
    GOAL_MILESTONE ||--o{ SCHEDULED_BLOCK : "time-blocks"

    LLM_CONNECTION ||--o{ LLM_MODEL_CONFIGURATION : "hosts"
    LLM_MODEL_CONFIGURATION ||--o{ LLM_MODEL_PROFILE : "tunes"
    WEEKLY_COACHING_BRIEF ||--o{ COACH_PROPOSAL : "suggests"
    COACH_CONVERSATION ||--o{ COACH_MESSAGE : "contains"
    COACH_MESSAGE ||--o{ COACH_PROPOSAL : "attaches (optional)"
```

### Entity Reference & Key Fields

- **`UserCoachPreferences` (`IAuditable`, 1:1 with `User`):**
  - `UserId` (unique FK), `TimeZoneId` (IANA/Windows timezone, e.g., `America/Denver`), `ActiveDayStartLocal`, `ActiveDayEndLocal`, `QuietHoursStartLocal`, `QuietHoursEndLocal`, `EnergyPeakWindow` (e.g., `Morning`, `Midday`, `Afternoon`, `Evening`, or custom ranges).
  - Coaching & AI: `AiEnabled` (`bool`), `PersonaPreset` (`SupportivePragmatic` [default] | `DirectToughLove` | `AnalyticalDataDriven` | `WarmAccountability`), `PersonalContextNote` (optional `"About me & coaching style"` text injected into LLM prompts).
  - Notifications & Rituals: `MorningRitualTimeLocal`, `EveningRitualTimeLocal`, `EnableMorningPush`, `EnableEveningPush`, `EnableAtRiskNudgePush`, `EnableCalendarConflictPush`, `EnableWeeklyBriefPush`.
- **`LifeArea` (`IAuditable`):**
  - `UserId`, `Name`, `IconName` (Material Symbols name), `ColorToken`, `SortOrder`, `IsArchived`.
  - Seeded per user on first login/account creation with editable defaults: _Health & Fitness_, _Career & Focus_, _Learning_, _Mindfulness_, _Personal & Home_, _Finance_.
- **`Goal` (`IAuditable`) & `GoalMilestone` (`IAuditable`):**
  - `Goal`: `UserId`, `LifeAreaId?`, `Title`, `Description`, `WhyStatement`, `Status` (`Active` | `Paused` | `Completed` | `Archived`), `TargetDate?` (`DateOnly?`), `TargetValue?` (`decimal?`), `TargetUnit?`, `CurrentValue?` (`decimal?`), `SortOrder`.
  - `GoalMilestone`: `GoalId`, `Title`, `Notes`, `DueDate?`, `EstimatedMinutes?`, `SortOrder`, `IsCompleted`, `CompletedAtUtc?`.
- **`RoutineStack` (`IAuditable`):**
  - `UserId`, `Name` (e.g., `"Morning Startup"`, `"Evening Wind-Down"`), `Description`, `PreferredWindowStartLocal?`, `PreferredWindowEndLocal?`, `ScheduleAsSingleBlock` (`bool`), `IsArchived`, `SortOrder`.
- **`Habit` (`IAuditable`):**
  - Ownership & organization: `UserId`, `GoalId?`, `LifeAreaId?`, `RoutineStackId?`, `RoutineOrder?`, `Title`, `Description`, `Kind` (`Build` | `QuitAvoid` | `Quantitative`), `IsArchived`, `IsMutedForPush`.
  - Cadence: `CadenceType` (`Daily` | `SpecificWeekdays` | `TimesPerWeek` | `EveryNDays`), `WeekdaysMask?` (bitmask Mon–Sun), `TimesPerWeekTarget?` (`1–7`), `EveryNDaysInterval?` (`>= 2`), `StartDate` (`DateOnly`).
  - Target & Minimum Viable fallback: `TargetValue?`, `TargetUnit?` (e.g., `minutes`, `pages`, `glasses`, `reps`, `km`), `MinimumViableTitle?` (e.g., `"10-minute walk around the block"`), `MinimumViableTarget?`.
  - Quit/Avoid config: `MaxAllowedValue?` (optional daily cap, e.g., `<= 2` coffees or `< 30` min social media; `null` = strict zero-tolerance), `AutoCleanMode` (`bool`, default `false` — active evening check-in by default; `true` = passive clean until slip logged).
  - Behavioral guardrails: `CueText?`, `StackedAfterHabitId?`, `IfThenPlan?`, `WhyStatement?`.
  - Scheduling prefs: `PreferredWindowStartLocal?`, `PreferredWindowEndLocal?`, `EstimatedMinutes` (`int?`), `BufferMinutes` (`int`, default `5`), `AutoScheduleEnabled` (`bool`).
  - Progressive ramp-up: `RampEnabled` (`bool`), `RampStepDelta?` (`decimal?`), `RampIntervalWeeks?` (`int?`), `RampMaxTarget?` (`decimal?`), `LastRampEvaluatedDate?`.
- **`HabitLog` (`IAuditable`) & `VacationPass` (`IAuditable`):**
  - `HabitLog`: `UserId`, `HabitId`, `LocalDate` (`DateOnly`), `Status` (`Full` | `MinimumViable` | `PlannedSkip` | `Slipped` | `Missed`), `LoggedValue?`, `DurationSeconds?`, `SlipReasonTagsJson?` (array of reason codes/custom tags), `Note?`, `CompletedAtUtc?`, `ClientMutationId?` (unique per user when non-null for idempotent offline replay). Unique index on `(HabitId, LocalDate)`.
  - `VacationPass`: `UserId`, `Title`, `StartDate`, `EndDate`, `AppliesToAllHabits` (`bool`), plus join table `VacationPassHabit` when scoped to specific habits.
- **`DailyCheckIn` (`IAuditable`):**
  - `UserId`, `LocalDate` (unique index on `(UserId, LocalDate)`), `MorningIntention?`, `MorningEnergyPulse?` (`1–5`), `MorningMoodPulse?` (`1–5`), `EveningReflection?`, `EveningEnergyPulse?` (`1–5`), `EveningMoodPulse?` (`1–5`), `AiMorningBriefing?`, `AiEveningBriefing?`.
- **`CalendarConnection` (`IAuditable`), `IcsSubscription` (`IAuditable`), `ExternalCalendarEvent` & `ScheduledBlock` (`IAuditable`):**
  - `CalendarConnection`: `UserId` (unique), `Provider` (`Google`), `AccountEmail`, `EncryptedAccessToken`, `EncryptedRefreshToken`, `TokenExpiresAtUtc`, `SelectedReadCalendarIdsJson`, `CoachCalendarId` (the dedicated secondary `"Coach"` Google Calendar), `CoachCalendarSummary`, `SyncToken?`, `LastSyncedAtUtc?`, `LastSyncError?`.
  - `IcsSubscription`: `UserId`, `Name`, `FeedUrl` (SSRF-validated), `ColorHex?`, `IsEnabled`, `LastSyncedAtUtc?`, `LastSyncError?`.
  - `ExternalCalendarEvent`: `UserId`, `SourceType` (`Google` | `Ics`), `SourceId`, `ExternalEventId`, `Title`, `StartUtc`, `EndUtc`, `IsAllDay`, `IsBusy` (`bool`), `LastSeenAtUtc`.
  - `ScheduledBlock`: `UserId`, `TargetType` (`Habit` | `RoutineStack` | `GoalMilestone`), `HabitId?`, `RoutineStackId?`, `GoalMilestoneId?`, `LocalDate`, `StartUtc`, `EndUtc`, `IsMinimumViableBlock`, `State` (`Proposed` | `Confirmed` | `Synced` | `Completed` | `Skipped` | `Cancelled`), `GoogleEventId?`, `HasConflict` (`bool`), `ConflictEventSummary?`, `ConflictResolutionState` (`None` | `Detected` | `Resolved` | `Ignored`).
- **Local LLM & Coaching Entities:**
  - `LlmConnection`, `LlmModelConfiguration`, `LlmModelProfile`: Shared admin-managed schema mirrored from LocalRoast (supporting `Ollama` and `OpenAI-compatible /v1`, encrypted/masked API keys, `OllamaKeepAlive`, `OllamaCpuOnly`, `EnableThinking`, sampling parameters, context window, timeout, `MaxConcurrentRequests = 1` default, RPM/daily quota safeguards). Workflows assigned: `Fast` (chat, SOS rescue, daily briefings, quick schedule advice) and `Reasoning` (Goal & Habit Architect, Weekly Coaching Briefs).
  - `CoachAiJob` (`IAuditable`): SQL-backed queue (`UserId`, `JobType`: `GoalArchitect` | `WeeklyReview` | `ScheduleAdvice` | `DailyBriefing`, `Status`: `Queued` | `WaitingForLlmHost` | `Processing` | `Completed` | `Failed` | `Cancelled`, `InputPayloadJson`, `ResultPayloadJson`, `AttemptCount`, `LastError`, `NextAttemptAtUtc`).
  - `WeeklyCoachingBrief` (`IAuditable`): `UserId`, `WeekStartDate`, `WeekEndDate`, `SummaryMarkdown`, `PatternsJson`, `GeneratedByModel?`, `IsRead`, `GeneratedAtUtc`.
  - `CoachProposal` (`IAuditable`): Structured, actionable, 1-click suggestion attached to a `WeeklyCoachingBrief`, `CoachMessage`, or ramp-up evaluator (`UserId`, `ProposalType`: `AdjustTarget` | `UpdateMinimumViable` | `ShiftScheduleWindow` | `ChangeCadence` | `AddIfThenPlan` | `ResolveConflict` | `CreateHabit` | `CreateGoal`, `Summary`, `Rationale`, `ActionPayloadJson`, `Status`: `Pending` | `Accepted` | `Dismissed`, `ResolvedAtUtc?`).
  - `CoachConversation` (`IAuditable`) & `CoachMessage` (`IAuditable`): `UserId`, `Title`, `Messages` with `Role` (`User` | `Assistant`), `ContentMarkdown`, `ModelUsed?`, optional attached `CoachProposal` items.

> [!WARNING]
> **SQL Server Multiple Cascade Path Constraint:** SQL Server rejects schemas with multiple cascade delete paths to the same table. Secondary foreign keys (`Habit.GoalId`, `Habit.LifeAreaId`, `Habit.RoutineStackId`, `Habit.StackedAfterHabitId`, `Goal.LifeAreaId`, `ScheduledBlock.HabitId`, `ScheduledBlock.RoutineStackId`, `ScheduledBlock.GoalMilestoneId`, `CoachProposal.*`) **must** use `DeleteBehavior.Restrict` or `DeleteBehavior.NoAction` (with nullable columns or explicit service-layer cleanup before deleting parents).

---

## 4. Functional Requirements & Business Logic

### 4.1 Goals, Milestones, Life Areas & Routine Stacks

- **Unified Hierarchy:**
  - Goals can exist standalone (e.g., _"Read 12 non-fiction books this year"_) or link to ordered `GoalMilestone` checkpoints (e.g., _"Complete 5K time trial"_, _"Register for 10K race"_) and recurring `Habit`s (e.g., _"Run 3x/week"_).
  - Habits can link to a parent `Goal` or exist standalone (e.g., _"Drink 8 glasses of water"_, _"Zero doomscrolling after 10 PM"_).
  - Goal progress combines explicit numeric progress (`CurrentValue / TargetValue`), Milestone completion ratio, and linked Habit consistency—displayed clearly without forcing artificial weights.
- **Customizable Life Areas:**
  - Users can rename, recolor, pick icons, reorder, add, or archive Life Areas. Archiving a Life Area never deletes linked goals or habits.
- **Routine Stacks:**
  - Group ordered habits into named sequences (e.g., _"Morning Startup"_: Hydrate → 10 min Stretch → Plan Top 3).
  - Users can run a Routine Stack inside the **Guided Routine Runner** (advancing habit-by-habit with built-in timers and 1-tap Done / Minimum Viable / Skip).
  - When `ScheduleAsSingleBlock = true`, the scheduler calculates the combined duration of the stack's habits + buffers and proposes one contiguous block on the `"Coach"` Google Calendar.

### 4.2 Habits, Flexible Cadences & Quit/Avoid Semantics

- **Three Habit Kinds:**
  - `Build`: Positive recurring action (boolean completion or target duration, e.g., _"Meditate 15 min"_).
  - `Quantitative`: Measurable count/volume/distance target (e.g., _"Read 25 pages"_, _"Walk 8,000 steps"_, _"Drink 80 oz water"_), supporting incremental quick-add logging throughout the day.
  - `QuitAvoid`: Breaking or capping an unwanted behavior.
    - **Strict Zero-Tolerance (`MaxAllowedValue = null`):** Staying at 0 counts as clean (`Full`). Any occurrence logs `Slipped`.
    - **Optional Daily Cap (`MaxAllowedValue = X`):** e.g., `<= 2` coffees or `<= 30` min social media. Staying at or below the cap counts as `Full`; exceeding logs `Slipped` with the recorded value.
    - **Check-In Mode:** Defaults to **active evening confirmation** (_"Did you stay clean / within cap today?"_) to positively reinforce wins. Users can toggle **`AutoCleanMode = true`** per habit (ideal for long-running quit habits) so days automatically record as clean unless the user explicitly logs a slip.
- **Flexible Cadences:**
  - `Daily` (every day).
  - `SpecificWeekdays` (e.g., Mon/Wed/Fri).
  - `TimesPerWeek` (e.g., 4x per week — any 4 days satisfy the weekly target without penalizing specific days until remaining days can no longer meet quota).
  - `EveryNDays` (e.g., every 3 days, anchored from `StartDate` or last completion).

### 4.3 Adherence Math & Anti-Breaking Guardrails

- **Rolling Consistency Score & Habit Strength (0–100):**
  - **Rolling 30-Day & 90-Day Consistency:** `(Full + MinimumViable) / EligibleScheduledDays` (where `PlannedSkip` and `VacationPass` days are excluded from the denominator).
  - **Habit Strength (0–100):** Exponentially weighted moving score so one bad day after 3 weeks of consistency dips gently rather than crashing to zero, visually reinforcing momentum.
  - **Streak Preservation Rules (displayed alongside Consistency):**
    - `Full` and `MinimumViable` **both preserve** the active streak (distinguished visually in heatmaps and logs so full reps and rescue reps stay honest).
    - `PlannedSkip` and `VacationPass` **pause/preserve** the active streak without incrementing it or inflating completion counts.
    - `Missed` or `Slipped` resets the raw streak and immediately activates a **"Never Miss Twice"** recovery banner/prompt on the next scheduled day, spotlighting the habit's Minimum Viable version and If-Then plan.
- **Slip & Friction Logging:**
  - When recording `Missed`, `Slipped`, or `PlannedSkip`, Coach offers 1-tap friction tags (`TooTired`, `CalendarConflict`, `Forgot`, `LowMotivation`, `Travel`, `Sick`, `Overcommitted`, plus user-defined `Custom` tags) and an optional short note.
- **Cues, Habit Stacking & If-Then Rescue Plans:**
  - Every habit supports an explicit anchor cue (`"After morning coffee"`), an optional `StackedAfterHabitId` link to another habit, a `WhyStatement`, and an implementation-intention `"If [obstacle], then [fallback action]"` plan.
- **Morning Plan & Evening Reflection Ritual (`DailyCheckIn`):**
  - Morning ritual: review today's scheduled blocks and habits, commit to Top priorities, record optional 1-tap Energy/Mood pulse (`1–5`), and view an optional tailored morning briefing.
  - Evening ritual: confirm pending habits (including active-confirm Quit/Avoid habits), record brief reflection + optional Energy/Mood pulse (`1–5`), and preview tomorrow's conflicts or `"Never Miss Twice"` priorities.
- **Urge / SOS Rescue Mode:**
  - Accessible with 1 tap from Today, any Habit card, or the global quick-action button when feeling tempted to skip or slip:
    1. Displays the habit's personal `WhyStatement` and `IfThenPlan`.
    2. Starts a **2–5 minute urge-surfing pause timer** (wake-lock friendly).
    3. Offers 1-tap **"Do Minimum Viable instead"** (`MinimumViableTitle`), **"Log Slip honestly"** (with friction tags), or **"I rode it out"**.
    4. When local LLM is enabled and reachable, streams/returns a concise persona-matched coaching pep talk grounded in the user's goal and recent wins; otherwise displays crisp deterministic encouragement immediately.
- **Progressive Ramp-Up (Always User-Confirmed):**
  - For habits with `RampEnabled = true`:
    - After `RampIntervalWeeks` with `>= 85%` adherence, Coach creates a `CoachProposal` suggesting stepping `TargetValue` up by `RampStepDelta` (capped at `RampMaxTarget`).
    - After a sustained multi-day slump (e.g., `< 50%` adherence across the past 7 scheduled days), Coach proposes temporarily easing down to stabilize consistency.
    - Ramp-up **never** silently alters a habit's target without user confirmation.

### 4.4 Two-Way Google Calendar Integration & "Propose & Confirm" Scheduler

```mermaid
flowchart LR
    subgraph Sources["External Calendar Sources (Read-Only)"]
        GC["Selected Google Calendars (OAuth2)"]
        ICS["Private .ics Feeds (Work / Family)"]
    end
    subgraph CoachEngine["Coach Deterministic Scheduler (+ Optional LLM Advice)"]
        FREE["Free-Slot & Conflict Analyzer"]
        PROP["Propose & Confirm Draft Plan"]
    end
    subgraph Target["Dedicated Write Target"]
        SUB["Google Sub-Calendar: 'Coach'"]
    end
    GC --> FREE
    ICS --> FREE
    FREE --> PROP
    PROP -->|"User approves / tweaks"| SUB
    SUB -->|"Sync back & detect overlaps"| FREE
```

- **Strict Dedicated Sub-Calendar Isolation:**
  - On Google OAuth2 connect, Coach creates (or reconnects to) a dedicated secondary Google Calendar named **`"Coach"`** (`CoachCalendarId`).
  - Coach **reads** events from user-selected Google Calendars (primary, work, family, etc.) and optional private `.ics` URLs (validated against SSRF — blocking loopback, link-local, RFC 1918 private IPs unless explicitly allowed, and non-HTTP/S schemes).
  - Coach **writes, updates, and deletes events strictly on the dedicated `"Coach"` sub-calendar**—never touching events on the user's primary or other calendars.
- **Google Cloud OAuth Deployment Note:**
  - Self-hosters register a personal Google Cloud OAuth 2.0 Web Client with Calendar scope (`https://www.googleapis.com/auth/calendar`) and callback URL `https://<host>/api/calendar/google/callback`, passing `GoogleCalendar__ClientId` and `GoogleCalendar__ClientSecret` to the container.
  - Access and refresh tokens are encrypted at rest via ASP.NET Core Data Protection (persisted key ring volume in Docker) and refreshed automatically. Testing-mode consent screen token expiry limits are documented in the deployment guide.
- **Deterministic "Propose & Confirm" Planner:**
  - Generates a draft daily or weekly schedule inside Coach by fitting `AutoScheduleEnabled` habits, `RoutineStack` single blocks, and due `GoalMilestone` work blocks into open slots respecting user timezone, `ActiveDayStartLocal`/`EndLocal`, habit `PreferredWindowStart`/`End`, `EstimatedMinutes`, `BufferMinutes`, and existing busy events.
  - When local LLM is enabled and online, optional **Context-Aware Scheduling Advice** enriches slot choices using calendar event titles (e.g., avoiding scheduling deep reading right after a heavy `"On-Call"` or `"3-hour Board Review"` block), energy peak patterns, and past slip tags.
  - Nothing is written to Google Calendar until the user reviews, optionally drags/tweaks times, and clicks **Confirm & Sync**.
- **1-Click Conflict Rescue:**
  - Whenever calendar sync detects an external event overlapping a synced/confirmed `ScheduledBlock`, Coach flags `HasConflict = true`, broadcasts over SignalR (and optionally sends Web Push), and presents 3 one-click rescue actions:
    1. **Move to next open slot** (updates both `ScheduledBlock` and `"Coach"` Google event).
    2. **Switch to Minimum Viable** (shrinks the block to the fallback duration/title).
    3. **Mark Planned Skip** (clears the block, preserves streak, records `CalendarConflict` tag).

### 4.5 Optional Local LLM Engine ("Coach AI") & Embedded MCP Server (`/api/mcp`)

```mermaid
flowchart LR
    subgraph Triggers["User & Background Triggers"]
        GA["Goal & Habit Architect"]
        WR["Weekly Coaching Brief"]
        SA["Schedule / Conflict Advice"]
        CH["Conversational Coach Chat"]
        SOS["SOS Rescue & Ritual Briefings"]
    end
    subgraph Queue["SQL Queue & Gate (Concurrency = 1)"]
        J["CoachAiJob (Queued / WaitingForLlmHost / Processing)"]
    end
    subgraph LLM["Shared LAN LLM Host (Admin-Configured)"]
        FAST["Fast Profile (Chat, SOS, Briefings)"]
        DEEP["Reasoning Profile (Goal Architect, Weekly Review)"]
    end
    subgraph UX["Human-in-the-Loop Output"]
        PROP["1-Click CoachProposal / Review-before-Save"]
        FB["Deterministic Fallback (When Offline)"]
    end
    Triggers --> J
    J --> FAST
    J --> DEEP
    FAST --> PROP
    DEEP --> PROP
    J -.->|"LLM disabled or offline"| FB
```

- **Reusing LocalRoast's Multi-Profile & Offline-Queue Architecture:**
  - Admin configures shared `LlmConnection`s (`Ollama` or `OpenAI-compatible /v1` with optional API key, `OllamaKeepAlive`, `OllamaCpuOnly`, `MaxConcurrentRequests = 1` default, RPM/daily quotas), `LlmModelConfiguration`s, and `LlmModelProfile`s (`EnableThinking`, temperature, top-p/top-k, context window, request timeout).
  - Two logical workflows: **`Fast`** (Coach Chat, SOS Rescue, Morning/Evening briefings, quick conflict hints) and **`Reasoning`** (Goal & Habit Architect, Weekly Coaching Briefs).
  - Asynchronous jobs persist in SQL Server (`CoachAiJob`). If the LAN GPU host is offline/asleep/busy, jobs transition cleanly to `WaitingForLlmHost` and retry with exponential backoff without losing data or blocking the UI.
- **Coach Persona & Personal Context:**
  - Users choose a preset persona: _Supportive & Pragmatic_ (default), _Direct & Tough-Love_, _Analytical / Data-Driven_, or _Warm Accountability Partner_.
  - Optional per-user `PersonalContextNote` (e.g., _"Shift worker on Tue/Thu, recovering runner, prefer blunt honesty over cheerleading"_) is appended to coaching prompts alongside the user's live context.
  - Per-user `AiEnabled` toggle lets any user opt out completely.
- **Five Focused Local LLM Features:**
  1. **Goal & Habit Architect:** Turn a plain-English goal (e.g., _"Train for a 10K by fall without burning out"_) into a structured draft Goal, Milestones, starter Habits, Minimum Viable fallbacks, Cues, and If-Then plans inside a **Review-before-Save** editor.
  2. **Weekly Coaching Briefs & Pattern Spotting:** Scheduled/on-demand background job summarizing completions, slip friction tags, reflections, energy pulses, and busy calendar days—attaching structured 1-click `CoachProposal` adjustments (`Pending` → `Accepted` / `Dismissed`).
  3. **Context-Aware Scheduling & Conflict Advice:** Augments the deterministic scheduler using Google Calendar event titles, energy/mood trends, and historical slip patterns to suggest realistic placements and rescue plans.
  4. **Conversational Coach Chat:** Grounded in the user's live goals, habits, recent slips, check-ins, and upcoming calendar window. Can propose concrete habit/schedule edits as inline 1-click `CoachProposal` cards—**never silently mutating user data**.
  5. **Real-Time SOS Rescue & Morning/Evening Briefings:** Short, persona-matched prompts during SOS urge moments and Morning/Evening rituals, falling back instantly to deterministic prompts when the LLM host is offline or disabled.
- **Embedded MCP Server (`/api/mcp`):**
  - Streamable HTTP MCP endpoint authenticated via SHA-256-hashed `PersonalAccessToken`s (`pat_...`), executing strictly under the token owner's `UserId`.
  - Full read/write tool suite:
    - `get_today_plan`, `get_habits`, `create_or_update_habit`, `log_habit`, `log_slip`, `manage_vacation_pass`
    - `get_goals`, `create_or_update_goal`, `complete_milestone`
    - `list_schedule_conflicts`, `resolve_schedule_conflict`, `propose_daily_schedule`
    - `record_daily_checkin`, `get_weekly_brief`, `list_coach_proposals`, `respond_to_coach_proposal`, `get_habit_analytics`

### 4.6 Today Hub, Focus Timer, Real-Time Sync, Offline Queue & Notifications

- **Unified Today Timeline + Checklist:**
  - Displays today's Google/ICS calendar events, Coach `ScheduledBlock`s (highlighting conflicts and `"Never Miss Twice"` items), unscheduled due habits, active Routine Stacks, and due Goal Milestones.
  - 1-tap actions: **Done (Full)**, **Minimum Viable**, **Planned Skip**, **Log Slip** (opens reason-tag drawer), and quick numeric `+1` / value stepper for `Quantitative` habits.
  - Inline Morning Plan & Evening Reflection cards plus optional 1-tap Energy & Mood pulse (`1–5`).
- **Built-In Habit & Focus Timer:**
  - Launch directly from any timed habit, Routine Stack step, or Goal Milestone.
  - Modes: **Countdown**, **Stopwatch**, and **Pomodoro** (configurable focus/break intervals).
  - Uses `navigator.wakeLock.request('screen')` with automatic re-acquisition on visibility restore; on completion, auto-logs `DurationSeconds` and offers 1-tap completion (Full or Minimum Viable).
- **Real-Time SignalR Sync (`/api/hubs/coach`):**
  - Authenticated per-user SignalR groups broadcast check-ins, timer logs, schedule confirmations, detected calendar conflicts, and completed `CoachAiJob` briefs instantaneously across desktop and mobile sessions.
- **Offline-Tolerant PWA Check-In Queue:**
  - Check-in mutations (`log_habit`, `log_slip`, `record_daily_checkin`) persist to an IndexedDB outbox when offline (e.g., away from home LAN/VPN) with optimistic UI updates and a unique `ClientMutationId`.
  - When connectivity returns, mutations replay sequentially and idempotently, updating the sync badge cleanly.
- **Reminders & VAPID PWA Web Push:**
  - Combines native **Google Calendar reminders** on `"Coach"` time-blocks with **VAPID Web Push** (reusing the template's `WebPush` stack) for Morning/Evening rituals, `"at-risk"` habit/streak rescue nudges, calendar conflict alerts, and completed Weekly Coaching Briefs.
  - Respects per-user timezone **quiet hours** and per-habit `IsMutedForPush` flags.

### 4.7 Calm High-Signal Progress Analytics & Data Export

- **Consistency Heatmaps:** GitHub-style calendar grids with distinct accessible Material 3 colors for `Full`, `MinimumViable`, `PlannedSkip`/`VacationPass`, `Slipped`, and `Missed`.
- **Trend & Momentum Views:** Rolling 30/90-day consistency curves, Habit Strength scores (`0–100`), Goal Milestone timelines, and weekly/monthly completion summaries (zero XP/badges/confetti).
- **Pattern & Friction Breakdown:** Frequency charts for slip reason tags (`CalendarConflict`, `TooTired`, `Forgot`, etc.), completion rate by time-of-day window, and correlation with daily Energy/Mood pulse ratings.
- **Data Portability:** One-click per-user **JSON** (full structured archive) and **CSV** (habit logs & check-ins) export.

---

## 5. UX & Responsive Design Principles

| Surface / Workflow        | Mobile PWA UX Priority (`360px+`)                                                                                      | Desktop / Tablet UX Priority                                                                                                   |
| :------------------------ | :--------------------------------------------------------------------------------------------------------------------- | :----------------------------------------------------------------------------------------------------------------------------- |
| **Navigation**            | Bottom navigation bar (`Today`, `Schedule`, `Goals`, `Coach`, `Analytics`) + safe-area insets + quick SOS button.     | Left navigation rail, `Ctrl/Cmd + K` Spotlight search across goals/habits/briefs, and multi-column planning layouts.           |
| **Today Hub**             | Compact timeline strip + thumb-friendly habit cards with 1-tap `Full / Min / Skip / Slip` and quick numeric steppers. | Split view: chronological Google Calendar + Coach blocks timeline on left, Routine Stacks, Habits & Ritual cards on right.     |
| **Focus Timer & SOS**     | Full-screen wake-locked card with giant timer digits, personal `"Why"`, If-Then plan, and Pause/Complete targets.      | Pinned side drawer or focused dialog allowing background browsing while tracking elapsed time.                                 |
| **Schedule & Calendar**   | Vertical day agenda highlighting conflicts with 1-tap rescue sheets (`Move`, `Min Viable`, `Skip`).                      | Full 7-day planner grid overlaying Google/ICS busy events with drag-and-drop block tweaking before **Confirm & Sync**.         |
| **Goals & Architect**     | Stacked goal progress cards, collapsible milestones, and wizard-stepped Goal Architect draft review.                   | Side-by-side Goal & Milestone detail + **Review-before-Save** Goal Architect split view.                                       |
| **Coach AI & Analytics**  | Full-height chat with inline 1-click proposal cards; scrollable heatmaps and friction summary cards.                   | Two-pane Coach view (Weekly Brief + Proposals beside Chat); multi-chart calm analytics dashboard with CSV/JSON export actions. |

---

## 6. Phased Delivery Roadmap

To align with our `.agents/skills/plan-phase` and `/execute-phase` workflow (breaking each milestone into 2–3 focused vertical-slice phases), delivery is organized into four core milestones plus one deferred post-v1 milestone:

```mermaid
flowchart LR
    M1["M1: Core Goals, Habits, Routines, Today, Timer, SOS, SignalR & Offline Queue"] --> M2["M2: Google Calendar OAuth2, ICS Feeds, Propose & Confirm & Conflict Rescue"]
    M2 --> M3["M3: Optional Local LLM Engine, 5 AI Features, Personas & Full MCP Tools"]
    M3 --> M4["M4: Smart Web Push Nudges, Calm Analytics, Ramp-Up & Data Export"]
    M4 --> M5["M5: Shared Goals & Habits (Opt-In Collaboration)"]
```

- **Milestone 1 — Core Goals, Habits, Routine Stacks, Today Hub & Resilient Execution:**
  - Replace starter `Todo` slice; implement `UserCoachPreferences`, seeded customizable `LifeArea`s, `Goal` + `GoalMilestone`, `RoutineStack`, `Habit` (`Build`, `QuitAvoid` with daily cap & `AutoCleanMode`, `Quantitative`), `HabitLog`, `VacationPass`, and `DailyCheckIn` (with Morning/Evening rituals & Energy/Mood pulse).
  - Build adherence math engine (rolling 30/90-day consistency, Habit Strength `0–100`, streak preservation, `"Never Miss Twice"` recovery state, slip/friction reason tags, cues & If-Then plans).
  - Ship responsive **Today Hub**, **Guided Routine Runner**, wake-locked **Focus Timer** (countdown/stopwatch/Pomodoro), **Urge/SOS Rescue Mode** (deterministic), **SignalR** `/api/hubs/coach` live sync, and **IndexedDB offline check-in queue** with `ClientMutationId` idempotency.
- **Milestone 2 — Two-Way Google Calendar OAuth2, Private ICS Feeds & Conflict-Resilient Scheduling:**
  - Implement encrypted `CalendarConnection` Google OAuth2 flow creating/managing the dedicated `"Coach"` secondary calendar, plus SSRF-safe read-only `IcsSubscription` feeds and cached `ExternalCalendarEvent` sync.
  - Build deterministic daily/weekly **Propose & Confirm** scheduler (respecting windows, durations, buffers, `RoutineStack` single blocks, and timezone), drag-adjust review UI, Calendar sync writer, and **1-click conflict rescue** (`Move`, `Switch to Minimum Viable`, `Mark Planned Skip`).
- **Milestone 3 — Optional Local LLM Engine ("Coach AI") & Full Embedded MCP Server (`/api/mcp`):**
  - Port LocalRoast's Admin-managed `LlmConnection` / `LlmModelConfiguration` / `LlmModelProfile` architecture (`Ollama` & OpenAI-compatible `/v1`, `MaxConcurrentRequests = 1` default, offline-host retry) and SQL-backed `CoachAiJob` worker with `Fast` and `Reasoning` workflows.
  - Implement per-user AI toggle, Coach Persona presets, `PersonalContextNote`, and all 5 AI features: **Goal & Habit Architect**, **Weekly Coaching Briefs & Pattern Spotting** (`CoachProposal` 1-click actions), **Context-Aware Scheduling Advice**, **Conversational Coach Chat**, and **Real-Time SOS / Morning / Evening Briefings** with deterministic fallbacks.
  - Replace starter `TodoMcpTools` with full user-scoped Coach read/write tools on `/api/mcp`.
- **Milestone 4 — Smart VAPID Web Push Nudges, Calm Analytics, Ramp-Up Automation & Export:**
  - Wire VAPID Web Push delivery with timezone quiet hours, per-habit mute flags, morning/evening ritual nudges, at-risk streak rescue nudges, calendar conflict alerts, and weekly brief notifications (alongside native Google Calendar block reminders).
  - Build calm Material 3 **Analytics** dashboard (heatmaps, Habit Strength trends, Goal milestone timelines, slip friction / time-of-day / energy pulse breakdowns), **Progressive Ramp-Up** evaluator emitting user-confirmed `CoachProposal`s, and per-user **JSON / CSV export**.
- **Milestone 5 (Implemented) — Shared Goals & Habits (Opt-In Collaboration):**
  - Direct username/email invitation workflow (`GoalShare`, `HabitShare`) with prior collaborator quick-pick, in-app notification + SignalR `share.invite.updated` updates, and inline Accept/Decline controls in Notification Bell, Goals, and Today.
  - Role-based access: `Owner` (delete, member management, habit sharing mode), `Collaborator` (edit shared fields, manage shared Goal milestones & progress, link personal/shared habits, log habits), and `Viewer` (read-only accountability access shown in Today `Following` section excluded from personal KPI summary).
  - Configurable habit check-in mode: `Independent` (default — per-participant logs & streaks with live `ParticipantStatuses` strip) or `SharedCompletion` (single canonical daily completion with `LoggedByUsername` attribution).
  - Owner-private `LifeArea`, `RoutineStack`, `StackedAfterHabit`, and `Calendar*` settings remain strictly isolated and never leak to non-owners.
