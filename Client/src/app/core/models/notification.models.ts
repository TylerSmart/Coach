export type NotificationType = 0 | 1 | 2 | 3;

export const NotificationTypes = {
  General: 0 as NotificationType,
  System: 1 as NotificationType,
  TaskActivity: 2 as NotificationType,
  Security: 3 as NotificationType,
} as const;

export interface UserNotificationDto {
  readonly id: string;
  readonly type: NotificationType;
  readonly title: string;
  readonly body: string;
  readonly actionUrl: string | null;
  readonly isRead: boolean;
  readonly readAt: string | null;
  readonly createdAt: string;
}

export interface NotificationFeedDto {
  readonly unreadCount: number;
  readonly items: readonly UserNotificationDto[];
}

export interface UnreadCountDto {
  readonly unreadCount: number;
}

export interface UserNotificationPreferenceDto {
  readonly notifyOnGeneral: boolean;
  readonly notifyOnSystem: boolean;
  readonly notifyOnTaskActivity: boolean;
  readonly notifyOnSecurity: boolean;
  readonly enableWebPush: boolean;
  readonly quietHoursStartUtc: number | null;
  readonly quietHoursEndUtc: number | null;
  readonly timeZoneId?: string | null;
}

export type UpdateNotificationPreferencesRequest = UserNotificationPreferenceDto;
