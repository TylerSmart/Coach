<p align="center">
  <img src="docs/branding/social-banner-1280x640.svg" alt="Coach — Self-hosted habit &amp; goal tracker, Google Calendar scheduler, and optional local AI coach" width="100%" />
</p>

# Coach

[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)
[![Publish Docker](https://github.com/TylerSmart/Coach/actions/workflows/docker-publish.yml/badge.svg)](https://github.com/TylerSmart/Coach/actions/workflows/docker-publish.yml)

**Coach** is an open-source, self-hosted **personal habit, goal, and routine coaching app** with **two-way Google Calendar scheduling**, **anti-breaking behavioral guardrails**, and **optional local-LLM coaching** (`Ollama` or OpenAI-compatible `/v1` host) built for **TrueNAS Scale** and homelab environments.

Build habits that actually stick without fragile all-or-nothing streaks: link recurring habits to goals and milestones, chain them into Routine Stacks, protect consistency with Minimum Viable fallbacks and _"Never Miss Twice"_ recovery prompts, propose-and-confirm schedules on a dedicated `"Coach"` Google Calendar, and optionally connect a LAN LLM (plus external AI assistants over `/api/mcp`) for Goal Architecting, weekly coaching briefs, conflict advice, SOS rescue, and conversational coaching.

- **[Product Requirements Document (PRD)](docs/prd.md)** — Full domain model, adherence math, Google Calendar & local-LLM architecture, MCP tools, and phased roadmap.
- **[TrueNAS Scale Deployment Guide](docs/deployment/truenas-scale.md)** — Dataset setup, Docker Compose, and Nginx Proxy Manager / Caddy configuration.
- **[Production Docker Deployment Guide](docs/deployment/docker-deployment.md)** — Docker Compose, reverse proxies, backups, and environment reference.
- **[Contributing & Local Development Guide](docs/contributing.md)** — Local Docker SQL Server setup, EF migrations, and testing commands.

---

## Core Capabilities

- **Unified Goals, Habits & Routine Stacks:** Model Goals with optional deadlines, numeric targets, and Milestone checkpoints alongside standalone or linked Habits (`Build`, `Quit/Avoid` with optional daily cap & auto-clean mode, and `Quantitative/Timed`), organized by customizable Life Areas and named Routine Stacks.
- **Resilient Adherence & Anti-Breaking Guardrails:** Track rolling 30/90-day Consistency and Habit Strength alongside streaks, flexible cadences (`Daily`, `SpecificWeekdays`, `TimesPerWeek`, `EveryNDays`), planned Skip/Rest/Vacation passes, Minimum Viable fallbacks, _"Never Miss Twice"_ recovery prompts, slip/friction reason logging, Cues & If-Then plans, Morning/Evening rituals with energy/mood pulse, Urge/SOS Rescue mode, and user-confirmed Progressive Ramp-Up.
- **Two-Way Google Calendar & "Propose & Confirm" Planner:** Read selected Google Calendars (plus optional private `.ics` feeds with SSRF protection) to spot conflicts, propose realistic daily/weekly schedules respecting preferred windows and buffers, and write/move Coach blocks **only** onto a dedicated `"Coach"` secondary Google Calendar with 1-click conflict rescue.
- **Optional Local LLM Engine & Embedded MCP Server (`/api/mcp`):** Reuse LAN `Ollama` or OpenAI-compatible (`/v1`) connections and model profiles with SQL-backed offline-queue resilience (`MaxConcurrentRequests = 1` default) for Goal & Habit Architecting, Weekly Coaching Briefs, context-aware schedule advice, Coach Chat (zero silent mutations), and SOS/ritual briefings—plus full user-scoped MCP tools over `/api/mcp` (`pat_...`).
- **Today Hub, Focus Timer, Live Sync & Offline Queue:** Unified Today timeline + checklist with built-in wake-locked Focus Timer (countdown, stopwatch, Pomodoro), SignalR real-time sync (`/api/hubs/coach`), IndexedDB offline check-in queue with idempotent replay, VAPID PWA Web Push nudges with quiet hours, and calm Material 3 progress analytics with JSON/CSV export.
- **Strictly Private Per-User Accounts:** Every personal goal, habit, log, reflection, calendar connection, and AI conversation is strictly isolated by `UserId`, while instance admins configure shared LAN LLM connections and Google OAuth app credentials.

---

## Tech Stack

| Layer               | Technology                                                                                                                                                     |
| ------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **Frontend**        | [Angular 22](https://angular.dev/), TypeScript, Angular Material 3, RxJS, Signals, PWA Service Worker + IndexedDB offline queue                                |
| **Backend**         | [ASP.NET Core 10](https://dotnet.microsoft.com/), SignalR, Model Context Protocol (`/api/mcp`), [Scalar](https://scalar.com/) OpenAPI (`/api/scalar`), Serilog |
| **AI & Calendar**   | Optional local-first `Ollama` & OpenAI-compatible (`/v1`) LLM integration, Google Calendar API v3 (OAuth2), read-only ICS feeds                                |
| **Data & ORM**      | [Microsoft SQL Server 2022](https://www.microsoft.com/sql-server), Entity Framework Core 10                                                                    |
| **Testing**         | MSTest (`Microsoft.Testing.Platform`) + `WebApplicationFactory` (InMemory DB), Vitest, Playwright (E2E)                                                        |
| **Packaging**       | Docker, Docker Compose, Multi-Arch Container Images via GitHub Actions                                                                                         |

---

## Quick Start (Docker Compose / TrueNAS Scale)

```yaml
name: coach-prod

services:
  api:
    image: ghcr.io/tylersmart/coach:latest
    container_name: coach-api
    restart: unless-stopped
    ports:
      - "49758:8080"
    environment:
      ASPNETCORE_ENVIRONMENT: Production
      ASPNETCORE_HTTP_PORTS: 8080
      ConnectionStrings__DefaultConnection: "Server=sqlserver;Database=Coach;User Id=sa;Password=YourStrongPassword123!_MustIncludeCaps;TrustServerCertificate=True;"
      Authentication__Jwt__Secret: "ReplaceWithAStrongSecretKeyAtLeast32CharactersLong!"
      # Optional: Google Calendar two-way sync automatically reuses Google OIDC credentials when configured
      # (just enable Google Calendar API and add /api/calendar/google/callback in Google Cloud Console).
      # Set GoogleCalendar__ClientId / ClientSecret explicitly only if using a separate client or non-Google OIDC:
      # GoogleCalendar__ClientId: "your-client-id.apps.googleusercontent.com"
      # GoogleCalendar__ClientSecret: "your-client-secret"
      # GoogleCalendar__PublicBaseUrl: "https://coach.yourdomain.com"
      # Optional: Seed defaults for your LAN Ollama / OpenAI-compatible host (editable in Admin UI)
      # Llm__Provider: "Ollama"
      # Llm__BaseUrl: "http://ollama.lan:11434"
    depends_on:
      sqlserver:
        condition: service_healthy

  sqlserver:
    image: mcr.microsoft.com/mssql/server:2022-latest
    container_name: coach-sqlserver
    restart: unless-stopped
    environment:
      ACCEPT_EULA: "Y"
      MSSQL_SA_PASSWORD: "YourStrongPassword123!_MustIncludeCaps"
      MSSQL_PID: "Developer"
    volumes:
      - sqlserver_data:/var/opt/mssql
    healthcheck:
      test:
        [
          "CMD-SHELL",
          "/opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P 'YourStrongPassword123!_MustIncludeCaps' -C -Q 'SELECT 1' -b -o /dev/null",
        ]
      interval: 5s
      timeout: 5s
      retries: 24
      start_period: 20s

volumes:
  sqlserver_data:
```

Run:

```bash
docker compose up -d
```

Open `http://localhost:49758` (or your reverse-proxied HTTPS domain) in your browser.

---

## Documentation

- 📋 **[Product Requirements Document (`docs/prd.md`)](docs/prd.md)**
- 🔄 **[Syncing Upstream Template Changes (`docs/template-sync.md`)](docs/template-sync.md)**
- 🐳 **[Production Docker Deployment Guide (`docs/deployment/docker-deployment.md`)](docs/deployment/docker-deployment.md)**
- 🚀 **[TrueNAS Scale Deployment Guide (`docs/deployment/truenas-scale.md`)](docs/deployment/truenas-scale.md)**
- 🔐 **[OIDC & SSO Authentication Guide (`docs/deployment/oidc-authentication.md`)](docs/deployment/oidc-authentication.md)**
- 🎨 **[Brand Assets & Monochrome Guidelines (`docs/branding/README.md`)](docs/branding/README.md)**
- 🎭 **[Playwright E2E Testing & Debugging Guide (`docs/e2e-testing-and-debugging.md`)](docs/e2e-testing-and-debugging.md)**
- 🛠️ **[Contributing & Development Guide (`docs/contributing.md`)](docs/contributing.md)**
- 🏷️ **[Versioning & Release Guide (`docs/releasing.md`)](docs/releasing.md)** — Cutting versioned `v*.*.*` releases via Git tags or GitHub Releases to publish GHCR images.

---

## License

This project is free and open-source software licensed under the **[MIT License](LICENSE)**.
