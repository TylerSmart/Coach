import { DatePipe } from '@angular/common';
import {
  Component,
  DestroyRef,
  ElementRef,
  OnInit,
  afterRenderEffect,
  computed,
  effect,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatBadgeModule } from '@angular/material/badge';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatRippleModule } from '@angular/material/core';
import { MatDividerModule } from '@angular/material/divider';
import { MatIconModule } from '@angular/material/icon';
import { MatMenuModule, MatMenuTrigger } from '@angular/material/menu';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { Router } from '@angular/router';
import { catchError, of } from 'rxjs';
import { ShareInvitationDto } from '../../../core/models/coach.models';
import {
  NotificationTypes,
  type NotificationType,
  type UserNotificationDto,
} from '../../../core/models/notification.models';
import { AccountService } from '../../../core/services/account/account.service';
import { AuthService } from '../../../core/services/auth/auth.service';
import { CoachRealtimeService } from '../../../core/services/coach-realtime/coach-realtime.service';
import { GoalsService } from '../../../core/services/goals/goals.service';
import { HabitsService } from '../../../core/services/habits/habits.service';
import { NotificationService } from '../../../core/services/notification/notification.service';
import { PwaService } from '../../../core/services/pwa/pwa.service';
import { SharingService } from '../../../core/services/sharing/sharing.service';
import { TodayService } from '../../../core/services/today/today.service';

export interface NotificationCardMeta {
  readonly icon: string;
  readonly label: string;
  readonly tone: 'accent' | 'success' | 'warning' | 'error' | 'neutral';
}

const NOTIFICATION_META_MAP: Record<number, NotificationCardMeta> = {
  [NotificationTypes.General]: { icon: 'notifications', label: 'Notification', tone: 'accent' },
  [NotificationTypes.System]: { icon: 'campaign', label: 'System', tone: 'success' },
  [NotificationTypes.TaskActivity]: { icon: 'task_alt', label: 'Task', tone: 'accent' },
  [NotificationTypes.Security]: { icon: 'shield', label: 'Security', tone: 'warning' },
};

const DEFAULT_NOTIFICATION_META: NotificationCardMeta = {
  icon: 'notifications',
  label: 'Notification',
  tone: 'neutral',
};

@Component({
  selector: 'app-notification-bell',
  imports: [
    DatePipe,
    MatBadgeModule,
    MatButtonModule,
    MatCardModule,
    MatDividerModule,
    MatIconModule,
    MatMenuModule,
    MatProgressSpinnerModule,
    MatRippleModule,
    MatTooltipModule,
  ],
  templateUrl: './notification-bell.component.html',
  styleUrl: './notification-bell.component.scss',
})
export class NotificationBellComponent implements OnInit {
  private readonly notificationService = inject(NotificationService);
  private readonly sharingService = inject(SharingService, { optional: true });
  private readonly realtimeService = inject(CoachRealtimeService, { optional: true });
  private readonly goalsService = inject(GoalsService, { optional: true });
  private readonly habitsService = inject(HabitsService, { optional: true });
  private readonly todayService = inject(TodayService, { optional: true });
  private readonly snackBar = inject(MatSnackBar, { optional: true });
  private readonly authService = inject(AuthService);
  private readonly accountService = inject(AccountService, { optional: true });
  private readonly pwaService = inject(PwaService, { optional: true });
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly hostRef = inject(ElementRef<HTMLElement>);

  private readonly menuTrigger = viewChild(MatMenuTrigger);
  private readonly menuSurface = viewChild<ElementRef<HTMLElement>>('notifMenuSurface');

  protected readonly unreadCount = this.notificationService.unreadCount;
  protected readonly pendingInvitations = this.sharingService?.pendingInvitations ?? signal([]);
  protected readonly pendingInviteCount = this.sharingService?.pendingCount ?? signal(0);
  protected readonly totalBadgeCount = computed(
    () => this.unreadCount() + this.pendingInviteCount(),
  );
  protected readonly respondingShareId = signal<string | null>(null);
  protected readonly loading = signal(false);
  protected readonly items = signal<readonly UserNotificationDto[]>([]);

  constructor() {
    effect(() => {
      void this.pwaService?.setAppBadge?.(this.totalBadgeCount());
    });

    afterRenderEffect(() => {
      this.totalBadgeCount();
      const badgeEl = this.hostRef.nativeElement.querySelector('.mat-badge-content');
      badgeEl?.setAttribute('data-testid', 'notification-unread-badge');
    });

    effect((onCleanup) => {
      const surface = this.menuSurface()?.nativeElement;
      if (!surface) {
        return;
      }

      const stopPanelClose = (event: Event): void => {
        event.stopPropagation();
      };
      surface.addEventListener('click', stopPanelClose);
      onCleanup(() => surface.removeEventListener('click', stopPanelClose));
    });
  }

  protected notificationMeta(type: NotificationType): NotificationCardMeta {
    return NOTIFICATION_META_MAP[type] ?? DEFAULT_NOTIFICATION_META;
  }

  ngOnInit(): void {
    if (this.authService.isAuthenticated()) {
      this.notificationService.refreshUnreadCountSafe();
      this.notificationService.syncBrowserTimeZoneSafe?.();
      this.sharingService?.refreshPendingInvitationsSafe?.();
    }

    this.realtimeService?.events$?.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((ev) => {
      if (ev.eventType === 'share.invite.updated') {
        this.sharingService?.refreshPendingInvitationsSafe?.();
        this.notificationService.refreshUnreadCountSafe();
      }
    });

    if (typeof document !== 'undefined') {
      const handleVisibilityChange = (): void => {
        if (document.visibilityState === 'visible' && this.authService.isAuthenticated()) {
          this.notificationService.refreshUnreadCountSafe();
          this.sharingService?.refreshPendingInvitationsSafe?.();
        }
      };
      document.addEventListener('visibilitychange', handleVisibilityChange);
      this.destroyRef.onDestroy(() => {
        document.removeEventListener('visibilitychange', handleVisibilityChange);
      });
    }

    if (typeof window !== 'undefined') {
      const pollId = window.setInterval(() => {
        if (this.authService.isAuthenticated()) {
          this.notificationService.refreshUnreadCountSafe();
          this.sharingService?.refreshPendingInvitationsSafe?.();
        }
      }, 60_000);
      this.destroyRef.onDestroy(() => window.clearInterval(pollId));
    }
  }

  protected openNotificationSettings(): void {
    this.menuTrigger()?.closeMenu();
    void this.accountService?.openAccountSettingsDialog?.('notifications');
  }

  protected loadFeed(): void {
    if (!this.authService.isAuthenticated()) {
      return;
    }

    this.sharingService?.refreshPendingInvitationsSafe?.();
    this.loading.set(true);
    this.notificationService
      .getFeed(false, 25)
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        catchError(() => of(null)),
      )
      .subscribe((feed) => {
        if (feed) {
          this.items.set(feed.items);
        }
        this.loading.set(false);
      });
  }

  protected respondToInvite(invite: ShareInvitationDto, accept: boolean): void {
    if (!this.sharingService || this.respondingShareId()) {
      return;
    }
    this.respondingShareId.set(invite.shareId);
    this.sharingService
      .respondToInvitation(invite.shareId, invite.itemType, accept)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.respondingShareId.set(null);
          this.snackBar?.open(
            accept ? `Joined "${invite.itemTitle}".` : `Declined "${invite.itemTitle}".`,
            'Close',
            { duration: 2500 },
          );
          if (accept) {
            this.goalsService?.notifyGoalsChanged?.();
            this.habitsService?.notifyHabitsChanged?.();
            this.todayService?.requestRefresh?.();
          }
        },
        error: () => {
          this.respondingShareId.set(null);
          this.snackBar?.open('Could not respond to invitation.', 'Close', { duration: 2500 });
        },
      });
  }

  protected markAllRead(): void {
    this.notificationService
      .markAllRead()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.items.update((list) => list.map((item) => ({ ...item, isRead: true })));
        },
      });
  }

  protected openNotification(item: UserNotificationDto): void {
    if (!item.isRead) {
      this.notificationService
        .markRead(item.id)
        .pipe(takeUntilDestroyed(this.destroyRef))
        .subscribe({
          next: () => {
            this.items.update((list) =>
              list.map((entry) => (entry.id === item.id ? { ...entry, isRead: true } : entry)),
            );
          },
        });
    }

    if (item.actionUrl) {
      void this.router.navigateByUrl(item.actionUrl);
    }

    this.menuTrigger()?.closeMenu();
  }
}
