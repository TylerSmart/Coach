import { Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatDialog } from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar } from '@angular/material/snack-bar';
import { RouterLink } from '@angular/router';
import { fromDateOnly, toDateOnly } from '../../../core/api/iso-date';
import {
  ConflictResolutionAction,
  CreateOrUpdateBlockRequest,
  DayScheduleDto,
  ExternalCalendarEventDto,
  HabitDto,
  RoutineStackDto,
  ScheduleAdviceResponseDto,
  ScheduledBlockDto,
  UnplacedScheduleItemDto,
} from '../../../core/models/coach.models';
import { CalendarService } from '../../../core/services/calendar/calendar.service';
import { CoachRealtimeService } from '../../../core/services/coach-realtime/coach-realtime.service';
import { CoachAiService } from '../../../core/services/coach/coach-ai.service';
import { HabitsService } from '../../../core/services/habits/habits.service';
import { RoutinesService } from '../../../core/services/routines/routines.service';
import { ScheduleService } from '../../../core/services/schedule/schedule.service';
import {
  BlockEditDialogComponent,
  BlockEditDialogData,
} from '../block-edit-dialog/block-edit-dialog.component';

interface TimelineEntry {
  kind: 'external' | 'block';
  sortMs: number;
  external?: ExternalCalendarEventDto;
  block?: ScheduledBlockDto;
}

interface DayGroup {
  localDate: string;
  label: string;
  entries: TimelineEntry[];
}

@Component({
  selector: 'app-schedule-planner',
  imports: [RouterLink, MatButtonModule, MatCardModule, MatIconModule, MatProgressSpinnerModule],
  templateUrl: './schedule-planner.component.html',
  styleUrl: './schedule-planner.component.scss',
})
export class SchedulePlannerComponent implements OnInit {
  private readonly scheduleService = inject(ScheduleService);
  private readonly calendarService = inject(CalendarService);
  private readonly coachAiService = inject(CoachAiService);
  private readonly habitsService = inject(HabitsService);
  private readonly routinesService = inject(RoutinesService);
  private readonly realtimeService = inject(CoachRealtimeService);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly schedule = signal<DayScheduleDto | null>(null);
  protected readonly startDate = signal<string>(toDateOnly(new Date()));
  protected readonly viewDays = signal<1 | 7>(1);
  protected readonly isLoading = signal<boolean>(true);
  protected readonly isWorking = signal<boolean>(false);
  protected readonly loadError = signal<string | null>(null);
  protected readonly scheduleAdvice = signal<ScheduleAdviceResponseDto | null>(null);
  protected readonly isLoadingAdvice = signal<boolean>(false);

  private habitsCache: HabitDto[] = [];
  private routinesCache: RoutineStackDto[] = [];

  protected readonly groupedDays = computed<DayGroup[]>(() => {
    const s = this.schedule();
    if (!s) {
      return [];
    }

    const dates: string[] = [];
    const base = fromDateOnly(s.startDate) ?? new Date();
    const end = fromDateOnly(s.endDate) ?? base;
    const totalDays = Math.max(1, Math.round((end.getTime() - base.getTime()) / 86_400_000) + 1);
    for (let i = 0; i < totalDays; i++) {
      const dt = new Date(base.getFullYear(), base.getMonth(), base.getDate() + i);
      dates.push(toDateOnly(dt));
    }

    const byDate = new Map<string, TimelineEntry[]>();
    for (const d of dates) {
      byDate.set(d, []);
    }

    for (const ev of s.externalEvents) {
      if (ev.isCoachOwned) {
        continue;
      }
      const evDate = toDateOnly(new Date(ev.startUtc));
      const targetList = byDate.get(evDate) ?? byDate.get(dates[0]);
      if (targetList) {
        targetList.push({
          kind: 'external',
          sortMs: new Date(ev.startUtc).getTime(),
          external: ev,
        });
      }
    }

    for (const block of s.blocks) {
      const list = byDate.get(block.localDate) ?? byDate.get(dates[0]);
      if (list) {
        list.push({
          kind: 'block',
          sortMs: new Date(block.startUtc).getTime(),
          block,
        });
      }
    }

    return dates.map((d) => {
      const entries = (byDate.get(d) ?? []).sort((a, b) => a.sortMs - b.sortMs);
      return {
        localDate: d,
        label: this.formatDayHeader(d),
        entries,
      };
    });
  });

  ngOnInit(): void {
    this.loadSchedule();
    this.loadReferenceCaches();

    this.scheduleService.scheduleChanged$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.loadSchedule(false));

    this.realtimeService.events$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((evt) => {
      if (evt.eventType === 'schedule.updated' || evt.eventType === 'schedule.conflict') {
        this.loadSchedule(false);
      }
    });
  }

  protected loadSchedule(showSpinner = true): void {
    if (showSpinner) {
      this.isLoading.set(true);
    }
    this.loadError.set(null);

    this.scheduleService.getSchedule(this.startDate(), this.viewDays()).subscribe({
      next: (dto) => {
        this.schedule.set(dto);
        this.isLoading.set(false);
      },
      error: (err) => {
        this.isLoading.set(false);
        this.loadError.set(err?.error?.detail || 'Could not load calendar schedule.');
      },
    });
  }

  protected setViewDays(days: 1 | 7): void {
    if (this.viewDays() === days) {
      return;
    }
    this.viewDays.set(days);
    this.loadSchedule();
  }

  protected shiftRange(direction: -1 | 1): void {
    const dt = fromDateOnly(this.startDate()) ?? new Date();
    const delta = direction * this.viewDays();
    const shifted = new Date(dt.getFullYear(), dt.getMonth(), dt.getDate() + delta);
    this.startDate.set(toDateOnly(shifted));
    this.loadSchedule();
  }

  protected resetToToday(): void {
    this.startDate.set(toDateOnly(new Date()));
    this.loadSchedule();
  }

  protected proposeSchedule(): void {
    this.isWorking.set(true);
    this.scheduleService
      .proposeSchedule({
        startDate: this.startDate(),
        days: this.viewDays(),
        replaceExistingProposals: true,
        includeMilestones: true,
      })
      .subscribe({
        next: (dto) => {
          this.isWorking.set(false);
          this.schedule.set(dto);
          const count = dto.blocks.filter((b) => b.status === 'Proposed').length;
          this.snackBar.open(
            count > 0
              ? `Proposed ${count} block(s) in open slots. Review and confirm when ready.`
              : 'No unscheduled items found to propose for this range.',
            'Close',
            { duration: 3500 },
          );
        },
        error: (err) => {
          this.isWorking.set(false);
          this.snackBar.open(err?.error?.detail || 'Could not propose schedule.', 'Close', {
            duration: 3500,
          });
        },
      });
  }

  protected confirmAllProposals(): void {
    const draftIds = (this.schedule()?.blocks ?? [])
      .filter((b) => b.status === 'Proposed')
      .map((b) => b.id);
    if (draftIds.length === 0) {
      return;
    }

    this.isWorking.set(true);
    this.scheduleService
      .confirmBlocks({ blockIds: draftIds, syncToGoogleCalendar: true })
      .subscribe({
        next: (dto) => {
          this.isWorking.set(false);
          this.schedule.set(dto);
          this.scheduleService.notifyScheduleChanged();
          this.snackBar.open('Schedule confirmed.', 'Close', { duration: 3000 });
        },
        error: (err) => {
          this.isWorking.set(false);
          this.snackBar.open(err?.error?.detail || 'Could not confirm blocks.', 'Close', {
            duration: 3500,
          });
        },
      });
  }

  protected syncCalendars(): void {
    this.isWorking.set(true);
    this.calendarService.syncNow().subscribe({
      next: (res) => {
        this.isWorking.set(false);
        this.loadSchedule(false);
        const total = res.syncedGoogleEvents + res.syncedIcsEvents;
        this.snackBar.open(
          `Synced ${total} event(s). ${res.conflictsDetected} conflict(s) detected.`,
          'Close',
          { duration: 3500 },
        );
      },
      error: (err) => {
        this.isWorking.set(false);
        this.snackBar.open(err?.error?.detail || 'Calendar sync failed.', 'Close', {
          duration: 3500,
        });
      },
    });
  }

  protected openCreateBlock(prefill?: {
    date?: string;
    title?: string;
    durationMinutes?: number;
    habitId?: string | null;
    routineStackId?: string | null;
    goalMilestoneId?: string | null;
  }): void {
    const ref = this.dialog.open<
      BlockEditDialogComponent,
      BlockEditDialogData,
      CreateOrUpdateBlockRequest
    >(BlockEditDialogComponent, {
      width: '540px',
      maxWidth: '95vw',
      data: {
        defaultDate: prefill?.date ?? this.startDate(),
        defaultTitle: prefill?.title,
        defaultDurationMinutes: prefill?.durationMinutes,
        defaultHabitId: prefill?.habitId,
        defaultRoutineStackId: prefill?.routineStackId,
        defaultGoalMilestoneId: prefill?.goalMilestoneId,
        habits: this.habitsCache,
        routines: this.routinesCache,
      },
    });

    ref.afterClosed().subscribe((result) => {
      if (!result) {
        return;
      }
      this.scheduleService.createBlock(result).subscribe({
        next: () => {
          this.loadSchedule(false);
          this.snackBar.open('Scheduled block created.', 'Close', { duration: 2500 });
        },
        error: (err) => {
          this.snackBar.open(err?.error?.detail || 'Could not create block.', 'Close', {
            duration: 3500,
          });
        },
      });
    });
  }

  protected openUnplacedInDialog(item: UnplacedScheduleItemDto): void {
    this.openCreateBlock({
      date: this.startDate(),
      title: item.title,
      durationMinutes: item.estimatedMinutes,
      habitId: item.itemType === 'Habit' ? item.itemId : null,
      routineStackId: item.itemType === 'Routine' ? item.itemId : null,
      goalMilestoneId: item.itemType === 'Milestone' ? item.itemId : null,
    });
  }

  protected openEditBlock(block: ScheduledBlockDto): void {
    const ref = this.dialog.open<
      BlockEditDialogComponent,
      BlockEditDialogData,
      CreateOrUpdateBlockRequest
    >(BlockEditDialogComponent, {
      width: '540px',
      maxWidth: '95vw',
      data: {
        block,
        habits: this.habitsCache,
        routines: this.routinesCache,
      },
    });

    ref.afterClosed().subscribe((result) => {
      if (!result) {
        return;
      }
      this.scheduleService.updateBlock(block.id, result).subscribe({
        next: () => {
          this.loadSchedule(false);
          this.snackBar.open('Block updated.', 'Close', { duration: 2500 });
        },
        error: (err) => {
          this.snackBar.open(err?.error?.detail || 'Could not update block.', 'Close', {
            duration: 3500,
          });
        },
      });
    });
  }

  protected deleteBlock(block: ScheduledBlockDto): void {
    this.scheduleService.deleteBlock(block.id).subscribe({
      next: () => {
        this.loadSchedule(false);
        this.snackBar.open('Block removed.', 'Close', { duration: 2500 });
      },
      error: (err) => {
        this.snackBar.open(err?.error?.detail || 'Could not delete block.', 'Close', {
          duration: 3500,
        });
      },
    });
  }

  protected resolveConflict(block: ScheduledBlockDto, action: ConflictResolutionAction): void {
    this.isWorking.set(true);
    this.scheduleService.resolveConflict(block.id, { action }).subscribe({
      next: () => {
        this.isWorking.set(false);
        this.loadSchedule(false);
        this.scheduleService.notifyScheduleChanged();
        const message =
          action === 'MoveToNextOpenSlot'
            ? 'Moved to next open slot.'
            : action === 'SwitchToMinimumViable'
              ? 'Switched block to Minimum Viable version.'
              : 'Marked as Planned Skip.';
        this.snackBar.open(message, 'Close', { duration: 3000 });
      },
      error: (err) => {
        this.isWorking.set(false);
        this.snackBar.open(err?.error?.detail || 'Could not resolve conflict.', 'Close', {
          duration: 3500,
        });
      },
    });
  }

  protected loadScheduleAdvice(): void {
    this.isLoadingAdvice.set(true);
    this.coachAiService.getScheduleAdvice(this.startDate(), this.viewDays()).subscribe({
      next: (advice) => {
        this.scheduleAdvice.set(advice);
        this.isLoadingAdvice.set(false);
      },
      error: () => {
        this.isLoadingAdvice.set(false);
      },
    });
  }

  protected respondAdviceProposal(proposalId: string, accept: boolean): void {
    this.isWorking.set(true);
    this.coachAiService.respondToProposal(proposalId, accept).subscribe({
      next: (res) => {
        this.isWorking.set(false);
        this.scheduleAdvice.update((curr) =>
          curr
            ? {
                ...curr,
                proposals: curr.proposals.map((p) => (p.id === proposalId ? res.proposal : p)),
              }
            : null,
        );
        this.loadSchedule(false);
        this.snackBar.open(res.summary, 'Close', { duration: 3000 });
      },
      error: () => {
        this.isWorking.set(false);
      },
    });
  }

  protected formatTimeRange(startUtc: string, endUtc: string, isAllDay = false): string {
    if (isAllDay) {
      return 'All day';
    }
    const start = new Date(startUtc);
    const end = new Date(endUtc);
    const opts: Intl.DateTimeFormatOptions = { hour: 'numeric', minute: '2-digit' };
    return `${start.toLocaleTimeString(undefined, opts)} – ${end.toLocaleTimeString(undefined, opts)}`;
  }

  private formatDayHeader(isoDate: string): string {
    const dt = fromDateOnly(isoDate);
    if (!dt) {
      return isoDate;
    }
    return dt.toLocaleDateString(undefined, {
      weekday: 'short',
      month: 'short',
      day: 'numeric',
    });
  }

  private loadReferenceCaches(): void {
    this.habitsService.getHabits().subscribe({
      next: (list) => (this.habitsCache = list),
      error: () => undefined,
    });
    this.routinesService.getAll().subscribe({
      next: (list) => (this.routinesCache = list),
      error: () => undefined,
    });
  }
}
