import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { MatBadgeModule } from '@angular/material/badge';
import { MatButtonModule } from '@angular/material/button';
import { MatRippleModule } from '@angular/material/core';
import { MatDialog } from '@angular/material/dialog';
import { MatDividerModule } from '@angular/material/divider';
import { MatIconModule } from '@angular/material/icon';
import { MatMenuModule } from '@angular/material/menu';
import { MatToolbarModule } from '@angular/material/toolbar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import {
  ActivatedRouteSnapshot,
  NavigationEnd,
  Router,
  RouterLink,
  RouterLinkActive,
  RouterOutlet,
} from '@angular/router';
import { filter, map, startWith } from 'rxjs';
import { APP_BRAND_ICON, APP_BRAND_MARK_SRC, APP_NAME } from '../../../app.branding';
import { AccountService } from '../../../core/services/account/account.service';
import { AuthService } from '../../../core/services/auth/auth.service';
import { CoachRealtimeService } from '../../../core/services/coach-realtime/coach-realtime.service';
import { FocusTimerService } from '../../../core/services/focus-timer/focus-timer.service';
import { OfflineCheckInQueueService } from '../../../core/services/offline-queue/offline-check-in-queue.service';
import { PwaService } from '../../../core/services/pwa/pwa.service';
import { ThemeMode, ThemeService } from '../../../core/services/theme/theme.service';
import { NotificationBellComponent } from '../../notifications/notification-bell/notification-bell.component';
import { GlobalSearchDialogComponent } from '../global-search-dialog/global-search-dialog.component';

const THEME_ICONS: Record<ThemeMode, string> = {
  light: 'light_mode',
  dark: 'dark_mode',
  system: 'brightness_auto',
};

const THEME_LABELS: Record<ThemeMode, string> = {
  light: 'Light',
  dark: 'Dark',
  system: 'System',
};

function hasFullWidthData(route: ActivatedRouteSnapshot): boolean {
  let current: ActivatedRouteSnapshot | null = route;
  while (current) {
    if (current.data['fullWidth'] === true) {
      return true;
    }
    current = current.firstChild;
  }
  return false;
}

@Component({
  imports: [
    RouterOutlet,
    RouterLink,
    RouterLinkActive,
    MatBadgeModule,
    MatButtonModule,
    MatRippleModule,
    MatIconModule,
    MatMenuModule,
    MatToolbarModule,
    MatTooltipModule,
    MatDividerModule,
    NotificationBellComponent,
  ],
  selector: 'app-shell',
  templateUrl: './app-shell.component.html',
  styleUrl: './app-shell.component.scss',
  host: {
    '(window:keydown)': 'onGlobalKeydown($event)',
  },
})
export class AppShellComponent {
  protected readonly appName = APP_NAME;
  protected readonly brandIcon = APP_BRAND_ICON;
  protected readonly brandMarkSrc = APP_BRAND_MARK_SRC;
  protected readonly accountService = inject(AccountService);
  protected readonly authService = inject(AuthService);
  protected readonly themeService = inject(ThemeService);
  protected readonly pwaService = inject(PwaService);
  protected readonly timerService = inject(FocusTimerService);
  protected readonly offlineQueue = inject(OfflineCheckInQueueService);
  protected readonly realtimeService = inject(CoachRealtimeService);
  private readonly dialog = inject(MatDialog);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly isRemountingOutlet = signal<boolean>(false);
  private remountTimerId: ReturnType<typeof setTimeout> | null = null;

  constructor() {
    this.authService.backendRecovered$
      ?.pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((bootedWhileOffline) => {
        if (bootedWhileOffline && this.dialog.openDialogs.length === 0) {
          this.remountActiveView();
        }
      });

    this.destroyRef.onDestroy(() => {
      if (this.remountTimerId !== null) {
        clearTimeout(this.remountTimerId);
        this.remountTimerId = null;
      }
    });
  }

  /** Routes opt out of the centered max-width layout with `data: { fullWidth: true }`. */
  protected readonly isFullWidthRoute = toSignal(
    this.router.events.pipe(
      filter((event) => event instanceof NavigationEnd),
      startWith(null),
      map(() => hasFullWidthData(this.router.routerState.snapshot.root)),
    ),
    { initialValue: false },
  );

  protected readonly themeIcon = computed(() => THEME_ICONS[this.themeService.mode()]);
  protected readonly themeLabel = computed(() => THEME_LABELS[this.themeService.mode()]);

  onGlobalKeydown(event: KeyboardEvent): void {
    if ((event.ctrlKey || event.metaKey) && !event.altKey && event.key.toLowerCase() === 'k') {
      event.preventDefault();
      this.openGlobalSearch();
    }
  }

  openGlobalSearch(): void {
    const existing = this.dialog.openDialogs?.find(
      (ref) => ref.componentInstance instanceof GlobalSearchDialogComponent,
    );
    if (existing) {
      existing.close();
      return;
    }

    this.dialog.open(GlobalSearchDialogComponent, {
      width: '620px',
      maxWidth: '95vw',
      position: { top: 'min(8vh, 64px)' },
      panelClass: 'search-dialog-panel',
      autoFocus: false,
    });
  }

  async openFocusTimer(): Promise<void> {
    const { FocusTimerDialogComponent } =
      await import('../../today/focus-timer-dialog/focus-timer-dialog.component');
    this.dialog.open(FocusTimerDialogComponent, {
      width: '440px',
      maxWidth: '95vw',
    });
  }

  async openSosRescue(): Promise<void> {
    const { SosRescueDialogComponent } =
      await import('../../today/sos-rescue-dialog/sos-rescue-dialog.component');
    this.dialog.open(SosRescueDialogComponent, {
      width: '540px',
      maxWidth: '95vw',
    });
  }

  onLogout(): void {
    this.authService.logout();
  }

  private remountActiveView(): void {
    if (this.remountTimerId !== null) {
      clearTimeout(this.remountTimerId);
    }
    this.isRemountingOutlet.set(true);
    this.remountTimerId = setTimeout(() => {
      this.remountTimerId = null;
      this.isRemountingOutlet.set(false);
    }, 0);
  }
}
