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
