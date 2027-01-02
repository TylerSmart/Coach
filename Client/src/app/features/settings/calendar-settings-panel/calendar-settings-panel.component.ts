import { DatePipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { FormBuilder, FormGroupDirective, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSlideToggleModule } from '@angular/material/slide-toggle';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { ActivatedRoute } from '@angular/router';
import { forkJoin } from 'rxjs';
import { CalendarConnectionDto, IcsSubscriptionDto } from '../../../core/models/coach.models';
import { CalendarService } from '../../../core/services/calendar/calendar.service';
import {
  ConfirmDialogComponent,
  ConfirmDialogData,
} from '../../../shared/components/confirm-dialog/confirm-dialog.component';

@Component({
  selector: 'app-calendar-settings-panel',
  imports: [
    DatePipe,
    ReactiveFormsModule,
    MatButtonModule,
    MatCardModule,
    MatCheckboxModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatProgressSpinnerModule,
    MatSelectModule,
    MatSlideToggleModule,
    MatTooltipModule,
  ],
  templateUrl: './calendar-settings-panel.component.html',
  styleUrl: './calendar-settings-panel.component.scss',
})
export class CalendarSettingsPanelComponent implements OnInit {
  private readonly fb = inject(FormBuilder);
  private readonly dialog = inject(MatDialog);
  private readonly calendarService = inject(CalendarService);
  private readonly snackBar = inject(MatSnackBar);
  private readonly route = inject(ActivatedRoute);

  protected readonly connection = signal<CalendarConnectionDto | null>(null);
  protected readonly icsFeeds = signal<IcsSubscriptionDto[]>([]);
  protected readonly selectedCalendarIds = signal<string[]>([]);
  protected readonly goalOnlyCalendarIds = signal<string[]>([]);
  protected readonly isLoading = signal<boolean>(true);
  protected readonly isSyncing = signal<boolean>(false);
  protected readonly isSavingFeed = signal<boolean>(false);
  protected readonly feedError = signal<string | null>(null);
  protected readonly oauthNotice = signal<string | null>(null);

  protected readonly icsForm = this.fb.nonNullable.group({
    name: ['', [Validators.required, Validators.maxLength(120)]],
    url: ['', [Validators.required, Validators.maxLength(2048)]],
  });

  ngOnInit(): void {
    const connected = this.route.snapshot.queryParamMap.get('connected');
    const oauthErr = this.route.snapshot.queryParamMap.get('calendarError');
    if (connected === 'true') {
      this.oauthNotice.set('Google Calendar connected with a dedicated "Coach" calendar.');
    } else if (oauthErr) {
      this.oauthNotice.set(`Google Calendar connection error: ${oauthErr}`);
    }

    this.loadData();
  }

  protected loadData(showSpinner = true): void {
    if (showSpinner) {
      this.isLoading.set(true);
    }

    forkJoin({
      status: this.calendarService.getStatus(),
      ics: this.calendarService.getIcsSubscriptions(),
    }).subscribe({
      next: ({ status, ics }) => {
        this.connection.set(status);
        this.selectedCalendarIds.set([...status.selectedReadCalendarIds]);
        this.goalOnlyCalendarIds.set([...(status.goalOnlyCalendarIds ?? [])]);
        this.icsFeeds.set(ics);
        this.isLoading.set(false);
      },
      error: () => {
        this.isLoading.set(false);
      },
    });
  }

  protected navigateToExternalUrl(url: string): void {
    window.location.href = url;
  }

  protected connectGoogle(): void {
    this.isSyncing.set(true);
    this.calendarService.startGoogleOAuth().subscribe({
      next: (res) => {
        if (!res.isConfigured || !res.authorizationUrl) {
          this.isSyncing.set(false);
          this.snackBar.open(
            res.message ?? 'Google Calendar OAuth client is not configured on this server.',
            'Close',
            { duration: 4000 },
          );
          return;
        }
        this.navigateToExternalUrl(res.authorizationUrl);
      },
      error: (err) => {
        this.isSyncing.set(false);
        this.snackBar.open(err?.error?.detail || 'Could not start Google OAuth.', 'Close', {
          duration: 3500,
        });
      },
    });
  }

  protected reconnectGoogle(): void {
    this.connectGoogle();
  }

  protected toggleReadCalendar(calendarId: string): void {
    const currentlySelected = this.selectedCalendarIds().includes(calendarId);
    this.selectedCalendarIds.update((curr) =>
      currentlySelected ? curr.filter((id) => id !== calendarId) : [...curr, calendarId],
    );
    if (currentlySelected) {
      this.goalOnlyCalendarIds.update((curr) => curr.filter((id) => id !== calendarId));
    }
  }

  protected toggleGoalOnlyCalendar(calendarId: string, isGoalOnly: boolean): void {
    this.goalOnlyCalendarIds.update((curr) => {
      const next = curr.filter((id) => id !== calendarId);
      if (isGoalOnly) {
        next.push(calendarId);
      }
      return next;
    });
  }

  protected saveSelectedCalendars(): void {
    this.isSyncing.set(true);
    this.calendarService
      .updateSelectedCalendars({
        selectedReadCalendarIds: this.selectedCalendarIds(),
        goalOnlyCalendarIds: this.goalOnlyCalendarIds(),
      })
      .subscribe({
        next: (conn) => {
          this.connection.set(conn);
          this.selectedCalendarIds.set([...conn.selectedReadCalendarIds]);
          this.goalOnlyCalendarIds.set([...(conn.goalOnlyCalendarIds ?? [])]);
          this.isSyncing.set(false);
          this.snackBar.open('Selected calendars saved and synced.', 'Close', { duration: 2500 });
        },
        error: (err) => {
          this.isSyncing.set(false);
          this.snackBar.open(err?.error?.detail || 'Failed to update calendars.', 'Close', {
            duration: 3500,
          });
        },
      });
  }

  protected disconnectGoogle(): void {
    const email = this.connection()?.accountEmail;
    this.dialog
      .open<ConfirmDialogComponent, ConfirmDialogData, boolean>(ConfirmDialogComponent, {
        data: {
          title: 'Disconnect Google Calendar?',
          message: email
            ? `Disconnect "${email}" and stop syncing Google Calendar events with Coach?`
            : 'Disconnect Google Calendar and stop syncing events with Coach?',
          confirmText: 'Disconnect',
          isDestructive: true,
        },
      })
      .afterClosed()
      .subscribe((confirmed) => {
        if (!confirmed) {
          return;
        }
        this.isSyncing.set(true);
        this.calendarService.disconnectGoogle().subscribe({
          next: () => {
            this.isSyncing.set(false);
            this.loadData(false);
            this.snackBar.open('Google Calendar disconnected.', 'Close', { duration: 2500 });
          },
          error: () => {
            this.isSyncing.set(false);
          },
        });
      });
  }

  protected syncNow(): void {
    this.isSyncing.set(true);
    this.calendarService.syncNow().subscribe({
      next: (res) => {
        this.isSyncing.set(false);
        this.loadData(false);
        const total = res.syncedGoogleEvents + res.syncedIcsEvents;
        const parts = [`Synced ${total} event(s).`];
        if (res.blocksUpdatedFromGoogle) {
          parts.push(`${res.blocksUpdatedFromGoogle} block(s) updated from Google.`);
        }
        if (res.blocksRemovedFromGoogle) {
          parts.push(`${res.blocksRemovedFromGoogle} deleted in Google marked skipped.`);
        }
        const firstWarning = res.warnings?.[0]?.trim();
        if (firstWarning) {
          const message =
            total === 0
              ? `Calendar sync issue: ${firstWarning}`
              : `${parts.join(' ')} Warning: ${firstWarning}`;
          this.snackBar.open(message, 'Close', { duration: 6000 });
          return;
        }
        this.snackBar.open(parts.join(' '), 'Close', { duration: 3500 });
      },
      error: (err) => {
        this.isSyncing.set(false);
        this.snackBar.open(err?.error?.detail || 'Calendar sync failed.', 'Close', {
          duration: 3500,
        });
      },
    });
  }

  protected addIcsFeed(formDirective?: FormGroupDirective): void {
    this.feedError.set(null);
    if (this.icsForm.invalid) {
      this.icsForm.markAllAsTouched();
      return;
    }

    const v = this.icsForm.getRawValue();
    this.isSavingFeed.set(true);
    this.calendarService
      .createIcsSubscription({ name: v.name.trim(), url: v.url.trim(), colorToken: 'secondary' })
      .subscribe({
        next: () => {
          this.isSavingFeed.set(false);
          if (formDirective) {
            formDirective.resetForm({ name: '', url: '' });
          } else {
            this.icsForm.reset({ name: '', url: '' });
          }
          this.icsForm.markAsPristine();
          this.icsForm.markAsUntouched();
          this.loadData(false);
          this.snackBar.open('Private ICS feed added.', 'Close', { duration: 2500 });
        },
        error: (err) => {
          this.isSavingFeed.set(false);
          this.feedError.set(err?.error?.detail || 'Invalid calendar feed URL.');
        },
      });
  }

  protected toggleIcsEnabled(feed: IcsSubscriptionDto): void {
    this.calendarService
      .updateIcsSubscription(feed.id, {
        name: feed.name,
        colorToken: feed.colorToken,
        isEnabled: !feed.isEnabled,
        includeInDefaultConflicts: feed.includeInDefaultConflicts ?? true,
      })
      .subscribe({
        next: () => this.loadData(false),
        error: () => undefined,
      });
  }

  protected setIcsDefaultScope(feed: IcsSubscriptionDto, includeInDefaultConflicts: boolean): void {
    this.calendarService
      .updateIcsSubscription(feed.id, {
        name: feed.name,
        colorToken: feed.colorToken,
        isEnabled: feed.isEnabled,
        includeInDefaultConflicts,
      })
      .subscribe({
        next: () => {
          this.loadData(false);
          this.snackBar.open(
            includeInDefaultConflicts
              ? `"${feed.name}" will block all goals by default.`
              : `"${feed.name}" will only block goals that opt in.`,
            'Close',
            { duration: 2800 },
          );
        },
        error: (err) => {
          this.snackBar.open(err?.error?.detail || 'Could not update feed scope.', 'Close', {
            duration: 3500,
          });
        },
      });
  }

  protected deleteIcsFeed(feed: IcsSubscriptionDto): void {
    this.dialog
      .open<ConfirmDialogComponent, ConfirmDialogData, boolean>(ConfirmDialogComponent, {
        data: {
          title: 'Remove Calendar Feed?',
          message: `Remove "${feed.name}" and its synced events from Coach?`,
          confirmText: 'Delete',
          isDestructive: true,
        },
      })
      .afterClosed()
      .subscribe((confirmed) => {
        if (!confirmed) {
          return;
        }
        this.calendarService.deleteIcsSubscription(feed.id).subscribe({
          next: () => {
            this.loadData(false);
            this.snackBar.open('ICS feed removed.', 'Close', { duration: 2500 });
          },
          error: () => undefined,
        });
      });
  }
}
