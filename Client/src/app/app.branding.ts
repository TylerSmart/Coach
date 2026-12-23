/**
 * Project-specific branding constants.
 *
 * When initializing a new project from this template (or maintaining a downstream fork),
 * keep all frontend brand names, icons, and localStorage prefixes in this file so shared
 * components and services merge cleanly without conflicts.
 */
export const APP_NAME = 'Coach';
export const APP_STORAGE_PREFIX = 'coach';
export const APP_BRAND_ICON = 'track_changes';
export const APP_BRAND_MARK_SRC: string | null = 'branding/mark-current-color.svg';
export const APP_BRAND_MARK_LIGHT_SRC: string | null = 'branding/mark-mono-black.svg';
export const APP_LOGIN_SUBTITLE = 'Sign in to track your habits, goals, and daily plan';
export const APP_REGISTER_SUBTITLE = 'Create an account to get started with Coach';
export const APP_PWA_SUBTITLE = 'Add Coach to your Home Screen for quick check-ins and timers';
export const APP_PUSH_DESCRIPTION =
  'Receive check-in reminders, at-risk streak nudges, and calendar conflict alerts on this device—even when the app is closed.';
export const APP_PWA_SUPPRESS_UPDATE_URL_SEGMENTS: readonly string[] = [];

export const APP_PREVIEW_HEADING = 'Coach Daily Hub';
export const APP_PREVIEW_CHIP = 'On Track';
export const APP_PREVIEW_BODY =
  'Preview how your Material 3 palette and typography look across habits, goals, timelines, and coaching briefs.';
export const APP_PREVIEW_PRIMARY_ICON = 'add';
export const APP_PREVIEW_PRIMARY_LABEL = 'New Habit';
export const APP_PREVIEW_SECONDARY_ICON = 'check_circle';
export const APP_PREVIEW_SECONDARY_LABEL = 'Check In';

export const APP_FONT_SAMPLES: Readonly<
  Record<'roboto' | 'roboto-mono' | 'caveat' | 'share-tech' | 'pacifico', string>
> = {
  roboto: 'Protect your morning walk and close out your evening check-in',
  'roboto-mono': 'consistency: 92% · streak: 14d · minimum_viable: ready',
  caveat: 'If meetings run late, switch to the 10-minute reset walk',
  'share-tech': 'WEEK 06 // 21 FULL // 3 MINIMUM // 0 MISSED TWICE',
  pacifico: 'Show Up Consistently',
};

export const APP_MCP_DESCRIPTION =
  'Personal access tokens allow external tools and AI agents (such as Antigravity, Claude Desktop, or Open WebUI) to securely connect to Coach via the Model Context Protocol (MCP).';
export const APP_MCP_PLACEHOLDER = 'e.g. Antigravity Agent';
export const APP_MCP_CAPABILITIES: readonly { readonly icon: string; readonly label: string }[] = [
  { icon: 'track_changes', label: 'Habits & Goals' },
  { icon: 'calendar_month', label: 'Schedule & Conflicts' },
  { icon: 'psychology', label: 'Coaching & Reviews' },
];

export interface AppLegalScope {
  readonly scope: string;
  readonly purpose: string;
}

export interface AppLegalConfig {
  readonly appSummary: string;
  readonly features: readonly string[];
  readonly dataCollected: readonly string[];
  readonly googleApiScopes?: readonly AppLegalScope[];
  readonly thirdPartyServices: readonly string[];
  readonly repositoryUrl: string;
  readonly lastUpdated: string;
}

export const APP_LEGAL: AppLegalConfig = {
  appSummary:
    'Self-hosted habit and goal coaching platform featuring deterministic daily time-blocking, two-way Google Calendar conflict awareness, streak & Never Miss Twice analytics, and optional local AI coaching.',
  features: [
    'Track goals, milestones, build/quit/quantitative habits, routine stacks, and 365-day adherence analytics',
    'Propose and manage daily time blocks around external calendars with automatic conflict detection',
    'Sync external busy intervals from Google Calendar and iCalendar (.ics) feeds while writing blocks strictly to a dedicated "Coach" secondary calendar',
    'Optionally generate coaching insights and habit architecture suggestions using your own local OpenAI-compatible LLM endpoint',
  ],
  dataCollected: [
    'Account identity information (username, email address, and external sign-in provider identifier)',
    'User-entered goals, milestones, habits, check-in logs, routines, scheduled blocks, and notification preferences',
    'Encrypted Google Calendar OAuth tokens and selected read/write calendar identifiers stored per user inside this instance',
    'Optional external iCalendar (.ics) feed URLs and cached busy interval metadata needed to detect scheduling conflicts',
  ],
  googleApiScopes: [
    {
      scope: 'https://www.googleapis.com/auth/calendar',
      purpose:
        'Reads free/busy and event times from calendars you explicitly select to detect schedule conflicts, and creates, updates, or deletes Coach blocks strictly inside your dedicated "Coach" secondary calendar.',
    },
  ],
  thirdPartyServices: [
    'Google Identity / OAuth 2.0 and Google Calendar API when connected by the user or configured by the administrator',
    'Optional user-configured ICS calendar feeds and self-hosted OpenAI-compatible local LLM endpoints',
    'Google Fonts stylesheets loaded by the web client unless customized or disabled by your deployment',
  ],
  repositoryUrl: 'https://github.com/TylerSmart/Coach',
  lastUpdated: 'December 23, 2026',
};
