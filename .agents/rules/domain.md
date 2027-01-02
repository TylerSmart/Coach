# Coach Domain Overview & Invariants

## 1. Source of Truth & Assigned Ports

- **Product Requirements:** [`docs/prd.md`](../../docs/prd.md) is the authoritative specification for Coach entities, adherence math, Google Calendar scheduling, local-LLM workflows, MCP tools, and milestone phases.
- **Local Development Ports (assigned via `scripts/randomize-ports.ps1`):**
  - SQL Server (Docker `coach-sqlserver`): `localhost,14874` (Database `Coach`)
  - .NET API: `http://localhost:5413` / `https://localhost:7609`
  - Angular Client Dev Server: `http://localhost:4585` (proxies `/api` to `http://127.0.0.1:5413`)
- **Production Container Host Port:** `49758:8080` (`docker-compose` mapping; `ghcr.io/tylersmart/coach:latest`).

---

## 2. Core Identity & Platform Entities (`App.Data.Entities`)

- **`User` (`IAuditable`):**
  - Stores local credentials (`Email`, `NormalizedEmail`, `Username`, `NormalizedUsername`, `PasswordHash`), `IsAdmin` privilege flag (granted automatically to the first registered user), and optional external OIDC identity (`ExternalProvider`, `ExternalSubjectId`).
  - Persists user-level UI preferences in `ThemeSettings` (JSON up to 4000 chars) via `AccountController` (`/api/account/theme`).
- **`UserInvite` (`IAuditable`):**
  - Stores single-use, expiring, SHA-256 hashed invitation tokens (`inv_...` prefix) created by Admin users via `/api/account/invites` to govern `FirstUserOnly` and `InviteOnly` onboarding.
- **`PersonalAccessToken` (`IAuditable`):**
  - Stores SHA-256 hashed API/MCP tokens (`pat_...` prefix, `TokenPrefix`, `TokenHash`, `ExpiresAt`, `RevokedAt`, `LastUsedAt`) scoped to `UserId`.
  - Authenticated by `PersonalAccessTokenAuthenticationHandler` for `/api/mcp` Streamable HTTP MCP endpoints.

---

## 3. Core Coach Domain Invariants (`docs/prd.md`)

- **Strict Per-User Privacy & Opt-In Sharing:**
  - Every personal domain entity (`UserCoachPreferences`, `LifeArea`, `Goal`, `GoalMilestone`, `RoutineStack`, `Habit`, `HabitLog`, `VacationPass`, `CalendarConnection`, `IcsSubscription`, `ExternalCalendarEvent`, `ScheduledBlock`, `CoachAiJob`, `WeeklyCoachingBrief`, `CoachProposal`, `CoachConversation`, `CoachMessage`) is strictly scoped to its owning `UserId` by default.
  - Queries must filter by `UserId == currentUserId` (or an **accepted** `GoalShare`/`HabitShare` where explicitly supported). Single-item access, update, or delete against another user's unshared or pending record must throw `ForbiddenException` (`403`).
  - **Shared Goals & Habits (Opt-In Collaboration):**
    - `GoalShare` and `HabitShare` support direct invitations by username/email with explicit `Pending` → `Accepted` / `Declined` workflow via in-app notification + SignalR (`share.invite.updated`).
    - Roles: `Owner` (full control, deletion, member management, habit `SharingMode`), `Collaborator` (edit shared fields, manage shared goal milestones, link habits to shared goals, log habits), and `Viewer` (read-only accountability access; followed habits surface under `TodayPlanDto.FollowingHabits` excluded from personal `Summary`).
    - Shared Habit check-in modes (`HabitSharingMode`): `Independent` (default — each participant tracks their own `HabitLog`s and streaks while seeing `ParticipantStatuses`) or `SharedCompletion` (single canonical daily completion stored under owner's `UserId` with `LoggedByUserId` attribution).
    - Owner-private metadata (`LifeArea`, `RoutineStack`, `StackedAfterHabit`, `Calendar*` scoping/reminders, `AutoScheduleEnabled`, `IsMutedForPush`, `IsArchived`) is never leaked to or overwritten by non-owner collaborators.
  - **Admin-Only Shared Infrastructure:** `LlmConnection`, `LlmModelConfiguration`, `LlmModelProfile`, and instance Google OAuth app credentials (`GoogleCalendar:ClientId`/`ClientSecret`) are managed solely by `User.IsAdmin` (or env vars). Each user retains independent control over their AI opt-in flag, Coach Persona, personal context note, quiet hours, and personal Google Calendar OAuth tokens.
- **Adherence & Anti-Breaking Math Invariants:**
  - `Unscheduled` habits are optional daily checkbox items surfaced every day on Today under `AnytimeHabits`; they never count as missed, never affect rolling consistency / Habit Strength / streaks / Never Miss Twice / push nudges, and are never auto-scheduled.
  - Extended recurrence cadences (`EveryNWeeks`, `Monthly`, `Yearly`) use Slide-style day-of-month clamping, ordinal weekday (`First..Last` + weekday/weekend day), and last-day-of-month rules while preserving Coach's `Monday = 1 .. Sunday = 64` weekday bitmask.
  - Both `Full` and `MinimumViable` statuses **preserve** the active streak and count positively in rolling 30/90-day consistency (rendered distinctly on heatmaps and logs so honest distinction is preserved).
  - `PlannedSkip` and active `VacationPass` dates **pause/preserve** streaks and are excluded from the eligible-day denominator (they never break a streak and never inflate completion counts).
  - `Missed` or `Slipped` resets the raw streak and immediately activates the **"Never Miss Twice"** recovery state on the next scheduled day.
  - `QuitAvoid` habits support an optional daily cap (`MaxAllowedValue`) alongside strict zero-tolerance (`null`). They default to **active evening confirmation**; per-habit `AutoCleanMode = true` counts days as clean passively unless a slip is logged.
  - **Progressive Ramp-Up:** Target increases or slump easing suggestions must emit a pending `CoachProposal` and **never** silently mutate a habit's target without user confirmation.
- **Dedicated `"Coach"` & Per-Goal / Per-Habit Custom Google Calendar Isolation:**
  - Coach **never** creates, updates, or deletes events on a user's primary calendar (`IsPrimary` / `"primary"` / account email) or read-only calendars.
  - Outbound writes default to the dedicated secondary Google Calendar (`CoachCalendarId`). Goal and habit owners and accepted collaborators may independently route specific goals or individual/standalone habits to an existing writable secondary Google Calendar or a newly created/shared secondary Google Calendar (stored per user on `Goal`/`GoalShare` and `Habit`/`HabitShare`, never leaking across accounts).
  - Private `.ics` subscription URLs must pass SSRF validation (blocking loopback, link-local, RFC 1918 private networks by default, and non-HTTP/HTTPS schemes).
  - Scheduling uses a **Propose & Confirm** workflow—auto-generated plans stay `Proposed` inside Coach until the user explicitly confirms and syncs them to Google Calendar.
- **Optional Local LLM, Concurrency & Zero-Silent-Mutation Invariants:**
  - The core application (goals, habits, check-ins, adherence math, deterministic scheduler, Focus Timer, SOS Rescue, analytics) must remain **100% functional and instant** when AI is disabled per-user or the LAN LLM host is offline/asleep.
  - Async AI jobs (`CoachAiJob`) persist in SQL Server and transition cleanly to `WaitingForLlmHost` with exponential backoff when the LLM host is unreachable.
  - **Single-Request Homelab Default:** `LlmConnection.MaxConcurrentRequests` defaults to **`1`** to protect single-GPU LAN Ollama hosts from overlapping inference requests.
  - LLM outputs (Goal & Habit Architect drafts, Weekly Brief `CoachProposal` items, Coach Chat proposals) **must never** silently mutate user data; every proposed creation or adjustment requires explicit user confirmation (1-click Accept or Review-before-Save).
- **SQL Server Cascade-Path Invariant:**
  - SQL Server disallows multiple cascade delete paths to the same table. Configure secondary foreign keys (`Habit.GoalId`, `Habit.LifeAreaId`, `Habit.RoutineStackId`, `Habit.StackedAfterHabitId`, `Goal.LifeAreaId`, `ScheduledBlock.*`, `CoachProposal.*`) with `DeleteBehavior.Restrict` or `DeleteBehavior.NoAction`.
- **Offline PWA Queue Idempotency Invariant:**
  - Offline-queued check-in mutations must supply a `ClientMutationId` (unique per `UserId` when non-null) so replayed requests on reconnect are strictly idempotent and never duplicate logs or slips.
- **Notifications & Scope Discipline:**
  - All VAPID Web Push reminders must respect the user's timezone quiet hours and per-habit `IsMutedForPush` flag.
  - Do **not** introduce noisy XP/level/badge gamification. Shared Goals & Habits are opt-in only; private defaults remain enforced on all unshared entities.
- **MCP Security Boundary:**
  - `/api/mcp` authenticates via SHA-256-hashed `PersonalAccessToken`s (`pat_...`) and executes Coach domain services strictly under the token owner's `UserId`.
