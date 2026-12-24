import {
  Component,
  DestroyRef,
  ElementRef,
  OnInit,
  computed,
  effect,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatDialog } from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar } from '@angular/material/snack-bar';
import { ActivatedRoute, ParamMap, RouterLink } from '@angular/router';
import { skip } from 'rxjs';
import { fromDateOnly, toDateOnly } from '../../../core/api/iso-date';
import {
  ConflictResolutionAction,
  CreateOrUpdateBlockRequest,
  DayScheduleDto,
  ExternalCalendarEventDto,
  HabitDto,
  RescheduleBlockScope,
  RoutineStackDto,
  ScheduleAdviceResponseDto,
  ScheduledBlockDto,
  UnplacedScheduleItemDto,
} from '../../../core/models/coach.models';
import { CalendarService } from '../../../core/services/calendar/calendar.service';
import { CoachPreferencesService } from '../../../core/services/coach-preferences/coach-preferences.service';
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
  trackKey: string;
  kind: 'external' | 'block';
  sortMs: number;
  external?: ExternalCalendarEventDto;
  block?: ScheduledBlockDto;
}

interface DayGroup {
  localDate: string;
  label: string;
  isToday: boolean;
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
  private readonly preferencesService = inject(CoachPreferencesService);
  private readonly coachAiService = inject(CoachAiService);
  private readonly habitsService = inject(HabitsService);
  private readonly routinesService = inject(RoutinesService);
  private readonly realtimeService = inject(CoachRealtimeService);
  private readonly dialog = inject(MatDialog);
  private readonly route = inject(ActivatedRoute);
  private readonly hostElement = inject(ElementRef<HTMLElement>);

  private readonly daysBoardRef = viewChild<ElementRef<HTMLDivElement>>('daysBoard');
  private readonly snackBar = inject(MatSnackBar);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly schedule = signal<DayScheduleDto | null>(null);
  protected readonly startDate = signal<string>(toDateOnly(new Date()));
  protected readonly viewDays = signal<1 | 7>(1);
  protected readonly highlightedBlockId = signal<string | null>(null);
  protected readonly boardCanScroll = signal<boolean>(false);
  protected readonly boardCanScrollLeft = signal<boolean>(false);
  protected readonly boardCanScrollRight = signal<boolean>(false);
  protected readonly isLoading = signal<boolean>(true);
  protected readonly isWorking = signal<boolean>(false);
  protected readonly loadError = signal<string | null>(null);
  protected readonly scheduleAdvice = signal<ScheduleAdviceResponseDto | null>(null);
  protected readonly isLoadingAdvice = signal<boolean>(false);
  protected readonly isUpdatingTimeZone = signal<boolean>(false);
  protected readonly browserTimeZone = this.detectBrowserTimeZone();
  protected readonly autoProposeSummary = signal<{
    enabled: boolean;
    horizonDays: number;
    timeLocal: string;
  } | null>(null);

  protected readonly isTimeZoneMismatch = computed<boolean>(() => {
    const scheduleTz = this.schedule()?.timeZoneId?.trim();
    const browserTz = this.browserTimeZone?.trim();
    if (!scheduleTz || !browserTz || scheduleTz === browserTz) {
      return false;
    }

    const safeScheduleTz = this.safeIntlTimeZone(scheduleTz);
    const safeBrowserTz = this.safeIntlTimeZone(browserTz);
    if (!safeScheduleTz || !safeBrowserTz) {
      return true;
    }

    const samples = [Date.UTC(2026, 0, 15, 12, 0, 0), Date.UTC(2026, 6, 15, 12, 0, 0)];
    return samples.some((ms) => {
      const date = new Date(ms);
      const fmtA = new Intl.DateTimeFormat('en-US', {
        timeZone: safeScheduleTz,
        year: 'numeric',
        month: '2-digit',
        day: '2-digit',
        hour: '2-digit',
        minute: '2-digit',
      }).format(date);
      const fmtB = new Intl.DateTimeFormat('en-US', {
        timeZone: safeBrowserTz,
        year: 'numeric',
        month: '2-digit',
        day: '2-digit',
        hour: '2-digit',
        minute: '2-digit',
      }).format(date);
      return fmtA !== fmtB;
    });
  });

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

    const tz = s.timeZoneId;
    const todayIso = this.toDateOnlyInTimeZone(new Date(), tz);

    for (const ev of s.externalEvents) {
      if (ev.isCoachOwned) {
        continue;
      }
      const startDateObj = new Date(ev.startUtc);
      const endDateObj = new Date(ev.endUtc);
      const startMs = startDateObj.getTime();
      const endMs = endDateObj.getTime();
      if (!Number.isFinite(startMs)) {
        continue;
      }

      const evStartDate = this.toDateOnlyInTimeZone(startDateObj, tz);
      const effectiveEndMs = Number.isFinite(endMs) && endMs > startMs ? endMs - 1 : startMs;
      const evEndDate = this.toDateOnlyInTimeZone(new Date(effectiveEndMs), tz);

      for (const d of dates) {
        if (d >= evStartDate && d <= evEndDate) {
          byDate.get(d)?.push({
            trackKey: `${d}:external:${ev.id}`,
            kind: 'external',
            sortMs: ev.isAllDay ? Number.MIN_SAFE_INTEGER : startMs,
            external: ev,
          });
        }
      }
    }

    for (const block of s.blocks) {
      const list = byDate.get(block.localDate) ?? byDate.get(dates[0]);
      if (list) {
        list.push({
          trackKey: `${block.localDate}:block:${block.id}`,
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
        isToday: d === todayIso,
        entries,
      };
    });
  });

  constructor() {
    effect((onCleanup) => {
      const ref = this.daysBoardRef();
      const days = this.viewDays();
      this.groupedDays();

      if (days !== 7 || !ref) {
        this.boardCanScroll.set(false);
        this.boardCanScrollLeft.set(false);
        this.boardCanScrollRight.set(false);
        return;
      }

      const el = ref.nativeElement;
      const measure = () => this.updateBoardScrollState(el);
      measure();

      let rafId: number | null = null;
      if (typeof requestAnimationFrame === 'function') {
        rafId = requestAnimationFrame(() => {
          rafId = null;
          measure();
        });
      }

      el.addEventListener('scroll', measure, { passive: true });
      if (typeof window !== 'undefined') {
        window.addEventListener('resize', measure, { passive: true });
      }

      const observer =
        typeof ResizeObserver !== 'undefined' ? new ResizeObserver(() => measure()) : null;
      observer?.observe(el);

      onCleanup(() => {
        if (rafId !== null && typeof cancelAnimationFrame === 'function') {
          cancelAnimationFrame(rafId);
        }
        el.removeEventListener('scroll', measure);
        if (typeof window !== 'undefined') {
          window.removeEventListener('resize', measure);
        }
        observer?.disconnect();
      });
    });

    effect((onCleanup) => {
      const targetId = this.highlightedBlockId();
      this.groupedDays();
      if (!targetId || typeof requestAnimationFrame !== 'function') {
        return;
      }

      const rafId = requestAnimationFrame(() => {
        const targetEl = this.hostElement.nativeElement.querySelector(
          `[data-testid="schedule-block-${targetId}"]`,
        ) as HTMLElement | null;
        if (targetEl && typeof targetEl.scrollIntoView === 'function') {
          targetEl.scrollIntoView({ behavior: 'smooth', block: 'center' });
        }
      });

      onCleanup(() => {
        if (typeof cancelAnimationFrame === 'function') {
          cancelAnimationFrame(rafId);
        }
      });
    });
  }

  ngOnInit(): void {
    this.applyQueryParams(this.route.snapshot.queryParamMap);
    this.loadSchedule();
    this.loadReferenceCaches();
    this.loadAutoProposeSummary();

    this.route.queryParamMap
      .pipe(skip(1), takeUntilDestroyed(this.destroyRef))
      .subscribe((params) => {
        if (this.applyQueryParams(params)) {
          this.loadSchedule();
        }
      });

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
        const parts = [
          `Synced ${total} event(s).`,
          `${res.conflictsDetected} conflict(s) detected.`,
        ];
        if (res.blocksUpdatedFromGoogle) {
          parts.push(`${res.blocksUpdatedFromGoogle} block(s) updated from Google.`);
        }
        if (res.blocksRemovedFromGoogle) {
          parts.push(`${res.blocksRemovedFromGoogle} deleted in Google marked skipped.`);
        }
        this.snackBar.open(parts.join(' '), 'Close', { duration: 4000 });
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
        if (action === 'IgnoreConflict') {
          const snackRef = this.snackBar.open('Conflict ignored for this block.', 'Undo', {
            duration: 4500,
          });
          snackRef?.onAction?.().subscribe(() => this.restoreIgnoredConflicts(block));
          return;
        }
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

  protected restoreIgnoredConflicts(block: ScheduledBlockDto): void {
    this.isWorking.set(true);
    this.scheduleService.restoreIgnoredConflicts(block.id).subscribe({
      next: () => {
        this.isWorking.set(false);
        this.loadSchedule(false);
        this.scheduleService.notifyScheduleChanged();
        this.snackBar.open('Conflict checks restored for this block.', 'Close', { duration: 3000 });
      },
      error: (err) => {
        this.isWorking.set(false);
        this.snackBar.open(err?.error?.detail || 'Could not restore conflict checks.', 'Close', {
          duration: 3500,
        });
      },
    });
  }

  protected isBlockOverdue(block: ScheduledBlockDto): boolean {
    if (
      block.status !== 'Confirmed' &&
      block.status !== 'Synced' &&
      block.status !== 'ConflictDetected'
    ) {
      return false;
    }
    const endMs = new Date(block.endUtc).getTime();
    return Number.isFinite(endMs) && endMs <= Date.now();
  }

  protected canRescheduleLaterThisWeek(block: ScheduledBlockDto): boolean {
    return block.habitCadenceType !== 'Daily';
  }

  protected completeBlock(block: ScheduledBlockDto, asMinimumViable = false): void {
    this.isWorking.set(true);
    this.scheduleService.completeBlock(block.id, { asMinimumViable }).subscribe({
      next: (updated) => {
        this.isWorking.set(false);
        if (this.highlightedBlockId() === block.id) {
          this.highlightedBlockId.set(null);
        }
        this.loadSchedule(false);
        this.scheduleService.notifyScheduleChanged();
        this.snackBar.open(`Completed "${updated.title}".`, 'Close', { duration: 3000 });
      },
      error: (err) => {
        this.isWorking.set(false);
        this.snackBar.open(err?.error?.detail || 'Could not complete block.', 'Close', {
          duration: 3500,
        });
      },
    });
  }

  protected rescheduleBlock(
    block: ScheduledBlockDto,
    scope: RescheduleBlockScope,
    shrinkToMinimumViable = false,
  ): void {
    this.isWorking.set(true);
    this.scheduleService.rescheduleBlock(block.id, { scope, shrinkToMinimumViable }).subscribe({
      next: (updated) => {
        this.isWorking.set(false);
        if (this.highlightedBlockId() === block.id) {
          this.highlightedBlockId.set(null);
        }
        const currentEnd = this.schedule()?.endDate;
        if (
          updated.localDate < this.startDate() ||
          (currentEnd && updated.localDate > currentEnd)
        ) {
          this.startDate.set(updated.localDate);
        }
        this.loadSchedule(false);
        this.scheduleService.notifyScheduleChanged();
        this.snackBar.open(
          `Rescheduled "${updated.title}" to ${updated.localDate} (${this.formatTimeRange(updated.startUtc, updated.endUtc)}).`,
          'Close',
          { duration: 3500 },
        );
      },
      error: (err) => {
        this.isWorking.set(false);
        this.snackBar.open(err?.error?.detail || 'Could not reschedule block.', 'Close', {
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

  protected switchToBrowserTimeZone(): void {
    const browserTz = this.browserTimeZone;
    if (!browserTz || this.isUpdatingTimeZone()) {
      return;
    }

    this.isUpdatingTimeZone.set(true);
    this.preferencesService.getPreferences().subscribe({
      next: (prefs) => {
        this.preferencesService
          .updatePreferences({
            timeZoneId: browserTz,
            activeDayStartLocal: prefs.activeDayStartLocal,
            activeDayEndLocal: prefs.activeDayEndLocal,
            quietHoursStartLocal: prefs.quietHoursStartLocal,
            quietHoursEndLocal: prefs.quietHoursEndLocal,
            energyPeakWindow: prefs.energyPeakWindow,
            aiEnabled: prefs.aiEnabled,
            personaPreset: prefs.personaPreset,
            personalContextNote: prefs.personalContextNote,
            morningRitualTimeLocal: prefs.morningRitualTimeLocal,
            eveningRitualTimeLocal: prefs.eveningRitualTimeLocal,
            enableMorningPush: prefs.enableMorningPush,
            enableEveningPush: prefs.enableEveningPush,
            enableAtRiskNudgePush: prefs.enableAtRiskNudgePush,
            enableCalendarConflictPush: prefs.enableCalendarConflictPush,
            enableWeeklyBriefPush: prefs.enableWeeklyBriefPush,
            defaultBufferMinutes: prefs.defaultBufferMinutes,
            autoProposeScheduleEnabled: prefs.autoProposeScheduleEnabled,
            autoProposeHorizonDays: prefs.autoProposeHorizonDays,
            autoProposeTimeLocal: prefs.autoProposeTimeLocal,
            enableAutoProposePush: prefs.enableAutoProposePush,
          })
          .subscribe({
            next: () => {
              this.isUpdatingTimeZone.set(false);
              const hasProposals = (this.schedule()?.proposedCount ?? 0) > 0;
              this.loadSchedule(false);
              const snackRef = this.snackBar.open(
                hasProposals
                  ? `Time zone updated to ${browserTz}. Re-run Propose Schedule for draft blocks.`
                  : `Time zone updated to ${browserTz}.`,
                hasProposals ? 'Re-propose' : 'Close',
                { duration: 5000 },
              );
              if (hasProposals) {
                snackRef.onAction().subscribe(() => this.proposeSchedule());
              }
            },
            error: (err) => {
              this.isUpdatingTimeZone.set(false);
              this.snackBar.open(err?.error?.detail || 'Could not update time zone.', 'Close', {
                duration: 3500,
              });
            },
          });
      },
      error: (err) => {
        this.isUpdatingTimeZone.set(false);
        this.snackBar.open(err?.error?.detail || 'Could not load preferences.', 'Close', {
          duration: 3500,
        });
      },
    });
  }

  protected formatTimeRange(startUtc: string, endUtc: string, isAllDay = false): string {
    if (isAllDay) {
      return 'All day';
    }
    const start = new Date(startUtc);
    const end = new Date(endUtc);
    const timeZone = this.safeIntlTimeZone(this.schedule()?.timeZoneId);
    const opts: Intl.DateTimeFormatOptions = {
      hour: 'numeric',
      minute: '2-digit',
      ...(timeZone ? { timeZone } : {}),
    };
    return `${start.toLocaleTimeString(undefined, opts)} – ${end.toLocaleTimeString(undefined, opts)}`;
  }

  private detectBrowserTimeZone(): string | null {
    try {
      return Intl?.DateTimeFormat?.().resolvedOptions().timeZone ?? null;
    } catch {
      return null;
    }
  }

  private safeIntlTimeZone(tz: string | null | undefined): string | undefined {
    const trimmed = tz?.trim();
    if (!trimmed) {
      return undefined;
    }
    try {
      new Intl.DateTimeFormat(undefined, { timeZone: trimmed });
      return trimmed;
    } catch {
      return undefined;
    }
  }

  private toDateOnlyInTimeZone(date: Date, timeZoneId?: string | null): string {
    const safeTz = this.safeIntlTimeZone(timeZoneId);
    if (!safeTz) {
      return toDateOnly(date);
    }
    try {
      return new Intl.DateTimeFormat('en-CA', {
        timeZone: safeTz,
        year: 'numeric',
        month: '2-digit',
        day: '2-digit',
      }).format(date);
    } catch {
      return toDateOnly(date);
    }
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

  protected scrollBoard(direction: -1 | 1): void {
    const el = this.daysBoardRef()?.nativeElement;
    if (!el) {
      return;
    }
    const step = Math.max(280, Math.round(el.clientWidth * 0.72));
    if (typeof el.scrollBy === 'function') {
      el.scrollBy({ left: direction * step, behavior: 'smooth' });
    } else {
      el.scrollLeft += direction * step;
      this.updateBoardScrollState(el);
    }
  }

  private updateBoardScrollState(el: HTMLDivElement): void {
    const maxScroll = Math.max(0, el.scrollWidth - el.clientWidth);
    this.boardCanScroll.set(maxScroll > 2);
    this.boardCanScrollLeft.set(el.scrollLeft > 2);
    this.boardCanScrollRight.set(el.scrollLeft < maxScroll - 2);
  }

  protected formatHm(hm: string): string {
    const match = /^(\d{2}):(\d{2})$/.exec(hm.trim());
    if (!match) {
      return hm;
    }
    const hours = Number(match[1]);
    const mins = Number(match[2]);
    const dt = new Date(2026, 0, 1, hours, mins, 0, 0);
    return dt.toLocaleTimeString(undefined, { hour: 'numeric', minute: '2-digit' });
  }

  private applyQueryParams(params: ParamMap): boolean {
    let changed = false;
    const daysParam = params.get('days');
    if (daysParam === '7' && this.viewDays() !== 7) {
      this.viewDays.set(7);
      changed = true;
    } else if (daysParam === '1' && this.viewDays() !== 1) {
      this.viewDays.set(1);
      changed = true;
    }

    const dateParam = params.get('date');
    if (dateParam && /^\d{4}-\d{2}-\d{2}$/.test(dateParam) && this.startDate() !== dateParam) {
      this.startDate.set(dateParam);
      changed = true;
    }

    const blockParam = params.get('block')?.trim() || null;
    if (this.highlightedBlockId() !== blockParam) {
      this.highlightedBlockId.set(blockParam);
    }

    return changed;
  }

  private loadAutoProposeSummary(): void {
    this.preferencesService.getPreferences().subscribe({
      next: (prefs) => {
        this.autoProposeSummary.set({
          enabled: prefs.autoProposeScheduleEnabled,
          horizonDays: prefs.autoProposeHorizonDays,
          timeLocal: prefs.autoProposeTimeLocal,
        });
      },
      error: () => undefined,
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
