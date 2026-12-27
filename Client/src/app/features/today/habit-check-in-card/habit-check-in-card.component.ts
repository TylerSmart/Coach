import { DecimalPipe } from '@angular/common';
import { Component, computed, input, output } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatIconModule } from '@angular/material/icon';
import { MatMenuModule } from '@angular/material/menu';
import { MatTooltipModule } from '@angular/material/tooltip';
import { HabitDto, HabitLogStatus } from '../../../core/models/coach.models';

@Component({
  selector: 'app-habit-check-in-card',
  imports: [
    DecimalPipe,
    MatButtonModule,
    MatCardModule,
    MatIconModule,
    MatMenuModule,
    MatTooltipModule,
  ],
  templateUrl: './habit-check-in-card.component.html',
  styleUrl: './habit-check-in-card.component.scss',
})
export class HabitCheckInCardComponent {
  readonly habit = input.required<HabitDto>();
  readonly compact = input<boolean>(false);
  readonly busy = input<boolean>(false);

  readonly logStatus = output<{ habit: HabitDto; status: HabitLogStatus }>();
  readonly incrementValue = output<{ habit: HabitDto; delta: number }>();
  readonly openSlip = output<HabitDto>();
  readonly openTimer = output<HabitDto>();
  readonly openSos = output<HabitDto>();
  readonly editHabit = output<HabitDto>();
  readonly shareHabit = output<HabitDto>();
  readonly clearTodayLog = output<HabitDto>();

  protected readonly isViewer = computed(() => (this.habit().accessRole ?? 'Owner') === 'Viewer');
  protected readonly todayLog = computed(() => this.habit().adherence.todayLog);
  protected readonly currentStatus = computed(() => this.todayLog()?.status ?? null);
  protected readonly loggedValue = computed(() => this.todayLog()?.loggedValue ?? 0);

  protected readonly sharedBadgeLabel = computed(() => {
    const h = this.habit();
    if (!h.isShared) {
      return null;
    }
    const role = h.accessRole ?? 'Owner';
    if (role === 'Viewer') {
      return `Following · ${h.ownerUsername ?? 'Owner'}`;
    }
    return h.sharingMode === 'SharedCompletion' ? 'Shared · Team' : 'Shared';
  });

  protected readonly loggedByLabel = computed(() => {
    const h = this.habit();
    const log = this.todayLog();
    if (h.isShared && h.sharingMode === 'SharedCompletion' && log?.loggedByUsername) {
      return `by ${log.loggedByUsername}`;
    }
    return null;
  });

  protected participantInitial(username: string): string {
    return username.trim().charAt(0).toUpperCase() || '?';
  }

  protected participantStatusLabel(status: HabitLogStatus | null): string {
    switch (status) {
      case 'Full':
        return 'Done';
      case 'MinimumViable':
        return 'Min';
      case 'PlannedSkip':
        return 'Skip';
      case 'Slipped':
        return 'Slip';
      case 'Missed':
        return 'Missed';
      default:
        return 'Pending';
    }
  }

  protected readonly statusLabel = computed(() => {
    const status = this.currentStatus();
    if (!status) {
      if (this.habit().adherence.isOnVacationToday) {
        return 'Rest Pass';
      }
      if (this.habit().cadenceType === 'Unscheduled') {
        return 'Not checked';
      }
      if (this.habit().kind === 'QuitAvoid' && this.habit().autoCleanMode) {
        return 'Auto-Clean';
      }
      return this.habit().adherence.isNeverMissTwiceActive ? 'Recover Today' : 'Pending';
    }
    switch (status) {
      case 'Full':
        return 'Done';
      case 'MinimumViable':
        return 'Min Viable';
      case 'PlannedSkip':
        return 'Skipped';
      case 'Slipped':
        return 'Slipped';
      case 'Missed':
        return 'Missed';
    }
  });

  protected readonly streakUnit = computed(() => {
    switch (this.habit().cadenceType) {
      case 'TimesPerWeek':
        return 'w';
      case 'Monthly':
        return 'mo';
      case 'Yearly':
        return 'yr';
      case 'EveryNWeeks':
      case 'EveryNDays':
        return '×';
      default:
        return 'd';
    }
  });

  protected readonly kindBadgeLabel = computed(() => {
    const h = this.habit();
    if (h.kind === 'QuitAvoid') {
      return h.maxAllowedValue != null
        ? `Cap ≤ ${h.maxAllowedValue} ${h.targetUnit ?? ''}`.trim()
        : 'Avoid';
    }
    if (h.kind === 'Quantitative' && h.targetValue != null) {
      return `${h.targetValue} ${h.targetUnit ?? ''}`.trim();
    }
    return h.estimatedMinutes ? `${h.estimatedMinutes} min` : 'Build';
  });

  protected onAction(status: HabitLogStatus): void {
    this.logStatus.emit({ habit: this.habit(), status });
  }
}
