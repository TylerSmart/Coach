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
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatCardModule } from '@angular/material/card';
import { MatChipsModule } from '@angular/material/chips';
import { MatDialog } from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { ActivatedRoute, ParamMap, Router, RouterLink } from '@angular/router';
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
import {
  ExternalEventDetailDialogComponent,
  ExternalEventDetailDialogData,
  ExternalEventDetailDialogResult,
} from '../external-event-detail-dialog/external-event-detail-dialog.component';

const GRID_HOUR_HEIGHT = 64;
const GRID_MINUTES_PER_DAY = 24 * 60;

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

interface GridCalendarSource {
  sourceKey: string;
  label: string;
  sourceType: string;
  toneIndex: number;
}

interface GridTimedExternalItem {
  event: ExternalCalendarEventDto;
  startMinutes: number;
  endMinutes: number;
  topPx: number;
  heightPx: number;
  leftPct: number;
  widthPct: number;
  toneIndex: number;
  isCompact: boolean;
  timeLabel: string;
}

interface GridTimedBlockItem {
  block: ScheduledBlockDto;
  startMinutes: number;
  durationMinutes: number;
  topPx: number;
  heightPx: number;
  leftPct: number;
  widthPct: number;
  isCompact: boolean;
  isOverdue: boolean;
  isDragging: boolean;
  previewTimeLabel: string | null;
}

interface GridDayColumn {
  localDate: string;
  label: string;
  isToday: boolean;
  allDayEvents: { event: ExternalCalendarEventDto; toneIndex: number }[];
  timedEvents: GridTimedExternalItem[];
  timedBlocks: GridTimedBlockItem[];
}

interface GridDragState {
  mode: 'move' | 'resize';
  block: ScheduledBlockDto;
  originLocalDate: string;
  previewLocalDate: string;
  originStartMin: number;
  originDurationMin: number;
  previewStartMin: number;
  previewDurationMin: number;
  startClientX: number;
  startClientY: number;
  didMove: boolean;
}

@Component({
  selector: 'app-schedule-planner',
  imports: [
    RouterLink,
    MatButtonModule,
    MatButtonToggleModule,
    MatCardModule,
    MatChipsModule,
    MatIconModule,
    MatProgressSpinnerModule,
    MatTooltipModule,
  ],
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
  private readonly router = inject(Router);
  private readonly hostElement = inject(ElementRef<HTMLElement>);

  private readonly daysBoardRef = viewChild<ElementRef<HTMLDivElement>>('daysBoard');
  private readonly gridScrollRef = viewChild<ElementRef<HTMLDivElement>>('gridScrollBody');
  private readonly snackBar = inject(MatSnackBar);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly gridHourHeight = GRID_HOUR_HEIGHT;
  protected readonly showEarlyHours = signal<boolean>(false);
  protected readonly hiddenCalendarSources = signal<Set<string>>(new Set());

  protected readonly calendarSources = computed<GridCalendarSource[]>(() => {
    const s = this.schedule();
    if (!s) {
      return [];
    }
    const seen = new Map<string, GridCalendarSource>();
    for (const ev of s.externalEvents) {
      if (ev.isCoachOwned) {
        continue;
      }
      const sourceKey = this.resolveExternalSourceKey(ev);
      if (!seen.has(sourceKey)) {
        seen.set(sourceKey, {
          sourceKey,
          label: ev.sourceLabel || ev.sourceType || 'Calendar',
          sourceType: ev.sourceType,
          toneIndex: seen.size % 6,
        });
      }
    }
    return Array.from(seen.values());
  });

  protected readonly sourceToneMap = computed<Map<string, number>>(
    () => new Map(this.calendarSources().map((s) => [s.sourceKey, s.toneIndex])),
  );

  protected readonly hasEarlyItems = computed<boolean>(() => {
    const s = this.schedule();
    if (!s) {
      return false;
    }
    const tz = s.timeZoneId;
    const hidden = this.hiddenCalendarSources();
    const base = fromDateOnly(s.startDate) ?? new Date();
    const end = fromDateOnly(s.endDate) ?? base;
    const totalDays = Math.max(1, Math.round((end.getTime() - base.getTime()) / 86_400_000) + 1);
    const firstDate = toDateOnly(base);

    for (const b of s.blocks) {
      const startMin = this.getMinutesInTimeZone(new Date(b.startUtc), tz);
      if (startMin < 6 * 60) {
        return true;
      }
    }

    for (const ev of s.externalEvents) {
      if (ev.isCoachOwned || ev.isAllDay) {
        continue;
      }
      if (hidden.has(this.resolveExternalSourceKey(ev))) {
        continue;
      }
      const startObj = new Date(ev.startUtc);
      const endObj = new Date(ev.endUtc);
      if (!Number.isFinite(startObj.getTime())) {
        continue;
      }
      const evStartDate = this.toDateOnlyInTimeZone(startObj, tz);
      const effEndMs =
        Number.isFinite(endObj.getTime()) && endObj.getTime() > startObj.getTime()
          ? endObj.getTime() - 1
          : startObj.getTime();
      const evEndDate = this.toDateOnlyInTimeZone(new Date(effEndMs), tz);
      if (evStartDate < firstDate && evEndDate >= firstDate) {
        return true;
      }
      if (totalDays > 1 && evEndDate > evStartDate) {
        return true;
      }
      const startMin = this.getMinutesInTimeZone(startObj, tz);
      if (startMin < 6 * 60) {
        return true;
      }
    }

    return false;
  });

  protected readonly gridStartHour = computed<number>(() =>
    this.showEarlyHours() || this.hasEarlyItems() ? 0 : 6,
  );
  protected readonly visibleGridHours = computed<number[]>(() => {
    const start = this.gridStartHour();
    return Array.from({ length: 24 - start }, (_, idx) => start + idx);
  });
  protected readonly gridTotalHeight = computed<number>(
    () => (24 - this.gridStartHour()) * GRID_HOUR_HEIGHT,
  );

  protected readonly schedule = signal<DayScheduleDto | null>(null);
  protected readonly startDate = signal<string>(toDateOnly(new Date()));
  protected readonly viewDays = signal<1 | 7>(1);
  protected readonly viewLayout = signal<'agenda' | 'grid'>('agenda');
  protected readonly gridDrag = signal<GridDragState | null>(null);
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
  private activeDragCleanup: (() => void) | null = null;
  private suppressNextSlotClick = false;
  private readonly initializedGridScrollEls = new WeakSet<HTMLDivElement>();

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

  protected readonly gridColumns = computed<GridDayColumn[]>(() => {
    const s = this.schedule();
    if (!s) {
      return [];
    }

    const tz = s.timeZoneId;
    const drag = this.gridDrag();
    const hidden = this.hiddenCalendarSources();
    const toneMap = this.sourceToneMap();
    const startHour = this.gridStartHour();
    const dates = this.groupedDays().map((d) => ({
      localDate: d.localDate,
      label: d.label,
      isToday: d.isToday,
    }));
    const validDates = new Set(dates.map((d) => d.localDate));

    const eventsByDate = new Map<string, ExternalCalendarEventDto[]>();
    const rawBlocksByDate = new Map<
      string,
      {
        block: ScheduledBlockDto;
        startMinutes: number;
        durationMinutes: number;
        isDragging: boolean;
        previewTimeLabel: string | null;
      }[]
    >();

    for (const d of dates) {
      eventsByDate.set(d.localDate, []);
      rawBlocksByDate.set(d.localDate, []);
    }

    for (const ev of s.externalEvents) {
      if (ev.isCoachOwned || hidden.has(this.resolveExternalSourceKey(ev))) {
        continue;
      }
      const startObj = new Date(ev.startUtc);
      const endObj = new Date(ev.endUtc);
      if (!Number.isFinite(startObj.getTime())) {
        continue;
      }
      const evStartDate = this.toDateOnlyInTimeZone(startObj, tz);
      const effEndMs =
        Number.isFinite(endObj.getTime()) && endObj.getTime() > startObj.getTime()
          ? endObj.getTime() - 1
          : startObj.getTime();
      const evEndDate = this.toDateOnlyInTimeZone(new Date(effEndMs), tz);

      for (const d of dates) {
        if (d.localDate >= evStartDate && d.localDate <= evEndDate) {
          eventsByDate.get(d.localDate)?.push(ev);
        }
      }
    }

    for (const block of s.blocks) {
      const isDragged = drag?.block.id === block.id;
      const targetDate =
        isDragged && validDates.has(drag.previewLocalDate)
          ? drag.previewLocalDate
          : validDates.has(block.localDate)
            ? block.localDate
            : dates[0]?.localDate;
      if (!targetDate) {
        continue;
      }

      const zonedStartMin = this.getMinutesInTimeZone(new Date(block.startUtc), tz);
      const startMinutes = isDragged ? drag.previewStartMin : zonedStartMin;
      const durationMinutes = isDragged
        ? drag.previewDurationMin
        : Math.max(15, block.durationMinutes);
      const previewTimeLabel = isDragged
        ? `${this.formatMinutesLabel(startMinutes)} – ${this.formatMinutesLabel(startMinutes + durationMinutes)}`
        : null;

      rawBlocksByDate.get(targetDate)?.push({
        block,
        startMinutes,
        durationMinutes,
        isDragging: isDragged,
        previewTimeLabel,
      });
    }

    return dates.map((d) => {
      const dayEvents = eventsByDate.get(d.localDate) ?? [];
      const allDayEvents = dayEvents
        .filter((ev) => ev.isAllDay)
        .map((ev) => ({
          event: ev,
          toneIndex: toneMap.get(this.resolveExternalSourceKey(ev)) ?? 0,
        }));

      const rawTimedEvents = dayEvents
        .filter((ev) => !ev.isAllDay)
        .map((ev) => {
          const startDate = new Date(ev.startUtc);
          const endDate = new Date(ev.endUtc);
          const evStartDate = this.toDateOnlyInTimeZone(startDate, tz);
          const evEndDate = this.toDateOnlyInTimeZone(
            new Date(Math.max(startDate.getTime(), endDate.getTime() - 1)),
            tz,
          );
          const startMin = evStartDate < d.localDate ? 0 : this.getMinutesInTimeZone(startDate, tz);
          const endMin =
            evEndDate > d.localDate
              ? GRID_MINUTES_PER_DAY
              : Math.max(startMin + 15, this.getMinutesInTimeZone(endDate, tz));
          return {
            event: ev,
            startMin,
            endMin,
            toneIndex: toneMap.get(this.resolveExternalSourceKey(ev)) ?? 0,
            timeLabel: this.formatTimeRange(ev.startUtc, ev.endUtc),
          };
        });

      const { timedEvents, timedBlocks } = this.layoutDayGridItems(
        rawTimedEvents,
        rawBlocksByDate.get(d.localDate) ?? [],
        startHour,
      );

      return {
        localDate: d.localDate,
        label: d.label,
        isToday: d.isToday,
        allDayEvents,
        timedEvents,
        timedBlocks,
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

    effect((onCleanup) => {
      const scrollEl = this.gridScrollRef()?.nativeElement;
      if (!scrollEl || this.initializedGridScrollEls.has(scrollEl)) {
        return;
      }
      this.initializedGridScrollEls.add(scrollEl);
      const applyInitialScroll = () => {
        if (scrollEl.scrollHeight > scrollEl.clientHeight + 2) {
          const offsetHours = Math.max(0, 7 - this.gridStartHour());
          scrollEl.scrollTop = Math.max(0, offsetHours * GRID_HOUR_HEIGHT - 16);
        }
      };
      if (typeof requestAnimationFrame === 'function') {
        const rafId = requestAnimationFrame(applyInitialScroll);
        onCleanup(() => {
          if (typeof cancelAnimationFrame === 'function') {
            cancelAnimationFrame(rafId);
          }
        });
      } else {
        applyInitialScroll();
      }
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

    this.destroyRef.onDestroy(() => {
      this.activeDragCleanup?.();
      this.activeDragCleanup = null;
    });
  }

  protected setViewLayout(layout: 'agenda' | 'grid'): void {
    if (this.viewLayout() !== layout) {
      this.viewLayout.set(layout);
    }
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
    this.scheduleAdvice.set(null);
    this.viewDays.set(days);
    this.loadSchedule();
  }

  protected shiftRange(direction: -1 | 1): void {
    const dt = fromDateOnly(this.startDate()) ?? new Date();
    const delta = direction * this.viewDays();
    const shifted = new Date(dt.getFullYear(), dt.getMonth(), dt.getDate() + delta);
    this.scheduleAdvice.set(null);
    this.startDate.set(toDateOnly(shifted));
    this.loadSchedule();
  }

  protected resetToToday(): void {
    this.scheduleAdvice.set(null);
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
          const emptyMsg =
            dto.emptyProposalHint || 'No unscheduled items found to propose for this range.';
          this.snackBar.open(
            count > 0
              ? `Proposed ${count} block(s) in open slots. Review and confirm when ready.`
              : emptyMsg,
            'Close',
            { duration: count > 0 ? 3500 : 5000 },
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
        const firstWarning = res.warnings?.[0]?.trim();
        if (firstWarning) {
          const message =
            total === 0
              ? `Calendar sync issue: ${firstWarning}`
              : `${parts.join(' ')} Warning: ${firstWarning}`;
          const snackRef = this.snackBar.open(message, 'Settings', { duration: 7000 });
          snackRef
            ?.onAction()
            ?.pipe(takeUntilDestroyed(this.destroyRef))
            .subscribe(() => {
              void this.router.navigate(['/settings'], { queryParams: { tab: 'calendar' } });
            });
          return;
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
    defaultStartTimeLocal?: string;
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
        defaultStartTimeLocal: prefill?.defaultStartTimeLocal,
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
            enableAtRiskNudgePush: prefs.enableAtRiskNudgePush,
            enableCalendarConflictPush: prefs.enableCalendarConflictPush,
            enableWeeklyBriefPush: prefs.enableWeeklyBriefPush,
            defaultBufferMinutes: prefs.defaultBufferMinutes,
            autoProposeScheduleEnabled: prefs.autoProposeScheduleEnabled,
            autoProposeHorizonDays: prefs.autoProposeHorizonDays,
            autoProposeTimeLocal: prefs.autoProposeTimeLocal,
            enableAutoProposePush: prefs.enableAutoProposePush,
            enableOverdueBlockReminders: prefs.enableOverdueBlockReminders,
            overdueBlockGraceMinutes: prefs.overdueBlockGraceMinutes,
            autoWeeklyBriefEnabled: prefs.autoWeeklyBriefEnabled,
            hasCompletedOnboarding: prefs.hasCompletedOnboarding,
            enableMorningMotivationPush: prefs.enableMorningMotivationPush,
            morningMotivationTimeLocal: prefs.morningMotivationTimeLocal,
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

  protected toggleCalendarSource(sourceKey: string): void {
    this.hiddenCalendarSources.update((curr) => {
      const next = new Set(curr);
      if (next.has(sourceKey)) {
        next.delete(sourceKey);
      } else {
        next.add(sourceKey);
      }
      return next;
    });
  }

  protected setCalendarSourceHidden(sourceKey: string, hidden: boolean): void {
    this.hiddenCalendarSources.update((curr) => {
      const next = new Set(curr);
      if (hidden) {
        next.add(sourceKey);
      } else {
        next.delete(sourceKey);
      }
      return next;
    });
  }

  protected openExternalEventDetail(ev: ExternalCalendarEventDto, localDate: string): void {
    const col = this.gridColumns().find((c) => c.localDate === localDate);
    const toneMap = this.sourceToneMap();
    const tz = this.schedule()?.timeZoneId;
    const evStartObj = new Date(ev.startUtc);
    const evEndObj = new Date(ev.endUtc);
    const evStartMs = evStartObj.getTime();
    const evEndMs = evEndObj.getTime();

    const overlappingEvents = (col?.timedEvents ?? [])
      .filter((item) => {
        if (item.event.id === ev.id) {
          return false;
        }
        if (ev.isAllDay) {
          return true;
        }
        const sMs = new Date(item.event.startUtc).getTime();
        const eMs = new Date(item.event.endUtc).getTime();
        return sMs < evEndMs && eMs > evStartMs;
      })
      .map((item) => ({
        event: item.event,
        timeLabel: item.timeLabel,
        toneIndex: item.toneIndex,
      }));

    const overlappingBlocks = (col?.timedBlocks ?? [])
      .filter((item) => {
        if (ev.isAllDay) {
          return true;
        }
        const sMs = new Date(item.block.startUtc).getTime();
        const eMs = new Date(item.block.endUtc).getTime();
        return sMs < evEndMs && eMs > evStartMs;
      })
      .map((item) => ({
        block: item.block,
        timeLabel: this.formatTimeRange(item.block.startUtc, item.block.endUtc),
      }));

    const ref = this.dialog.open<
      ExternalEventDetailDialogComponent,
      ExternalEventDetailDialogData,
      ExternalEventDetailDialogResult
    >(ExternalEventDetailDialogComponent, {
      width: '480px',
      maxWidth: '95vw',
      data: {
        event: ev,
        localDateLabel: this.formatDayHeader(localDate),
        timeRangeLabel: this.formatTimeRange(ev.startUtc, ev.endUtc, ev.isAllDay),
        sourceToneIndex: toneMap.get(this.resolveExternalSourceKey(ev)) ?? 0,
        overlappingEvents,
        overlappingBlocks,
      },
    });

    ref.afterClosed().subscribe((result) => {
      if (result?.editBlock) {
        this.openEditBlock(result.editBlock);
      }
    });
    void tz;
  }

  protected isTouchOrMobileDragDisabled(event?: PointerEvent): boolean {
    if (event?.pointerType === 'touch') {
      return true;
    }
    if (typeof window === 'undefined') {
      return false;
    }
    if (typeof window.matchMedia === 'function' && window.matchMedia('(pointer: coarse)').matches) {
      return true;
    }
    return window.innerWidth <= 768;
  }

  protected onGridBlockClick(event: MouseEvent, block: ScheduledBlockDto): void {
    const targetEl = event.target as HTMLElement | null;
    if (targetEl?.closest('button')) {
      return;
    }
    event.stopPropagation();
    if (this.isTouchOrMobileDragDisabled()) {
      this.openEditBlock(block);
    }
  }

  protected onGridBlockKeyEnter(event: Event, block: ScheduledBlockDto): void {
    if (event.target !== event.currentTarget) {
      return;
    }
    event.preventDefault();
    event.stopPropagation();
    this.openEditBlock(block);
  }

  protected formatGridHour(hour: number): string {
    const dt = new Date(2026, 0, 1, hour, 0, 0, 0);
    return dt.toLocaleTimeString(undefined, { hour: 'numeric' });
  }

  protected onGridDayBodyClick(event: MouseEvent, localDate: string): void {
    if (this.suppressNextSlotClick) {
      this.suppressNextSlotClick = false;
      return;
    }
    const targetEl = event.target as HTMLElement | null;
    if (targetEl?.closest('.grid-block') || targetEl?.closest('.grid-external')) {
      return;
    }
    const container = event.currentTarget as HTMLElement | null;
    if (!container) {
      return;
    }
    const rect = container.getBoundingClientRect();
    const totalHeight = this.gridTotalHeight();
    const offsetY = Math.max(0, Math.min(totalHeight - 1, event.clientY - rect.top));
    const rawMin = this.gridStartHour() * 60 + (offsetY / GRID_HOUR_HEIGHT) * 60;
    const snapped = Math.max(0, Math.min(GRID_MINUTES_PER_DAY - 30, Math.floor(rawMin / 15) * 15));
    this.openCreateBlock({
      date: localDate,
      defaultStartTimeLocal: this.formatMinutesHm(snapped),
      durationMinutes: 30,
    });
  }

  protected onGridDayBodyKeyEnter(event: Event, localDate: string): void {
    if (event.target !== event.currentTarget) {
      return;
    }
    event.preventDefault();
    this.openCreateBlock({ date: localDate, durationMinutes: 30 });
  }

  protected onGridBlockPointerDown(
    event: PointerEvent,
    block: ScheduledBlockDto,
    startMinutes: number,
    durationMinutes: number,
    mode: 'move' | 'resize',
  ): void {
    if (
      this.isTouchOrMobileDragDisabled(event) ||
      event.button !== 0 ||
      block.status === 'Completed' ||
      block.status === 'Skipped'
    ) {
      return;
    }
    const targetEl = event.target as HTMLElement | null;
    if (targetEl?.closest('button')) {
      return;
    }

    event.preventDefault();
    event.stopPropagation();
    this.activeDragCleanup?.();

    const originDate = block.localDate;
    const minStartMin = this.gridStartHour() * 60;
    this.gridDrag.set({
      mode,
      block,
      originLocalDate: originDate,
      previewLocalDate: originDate,
      originStartMin: startMinutes,
      originDurationMin: Math.max(15, durationMinutes),
      previewStartMin: startMinutes,
      previewDurationMin: Math.max(15, durationMinutes),
      startClientX: event.clientX,
      startClientY: event.clientY,
      didMove: false,
    });

    const onPointerMove = (moveEvent: PointerEvent) => {
      const current = this.gridDrag();
      if (!current) {
        return;
      }
      const dx = moveEvent.clientX - current.startClientX;
      const dy = moveEvent.clientY - current.startClientY;
      const movedEnough = current.didMove || Math.abs(dx) >= 4 || Math.abs(dy) >= 4;
      const deltaMin = Math.round(((dy / GRID_HOUR_HEIGHT) * 60) / 15) * 15;

      if (current.mode === 'move') {
        const nextStart = Math.max(
          minStartMin,
          Math.min(
            GRID_MINUTES_PER_DAY - current.originDurationMin,
            current.originStartMin + deltaMin,
          ),
        );
        const hoveredDay = this.findGridDayAtClientX(moveEvent.clientX) ?? current.previewLocalDate;
        this.gridDrag.set({
          ...current,
          previewLocalDate: hoveredDay,
          previewStartMin: nextStart,
          didMove: movedEnough,
        });
      } else {
        const nextDuration = Math.max(
          15,
          Math.min(
            GRID_MINUTES_PER_DAY - current.originStartMin,
            current.originDurationMin + deltaMin,
          ),
        );
        this.gridDrag.set({
          ...current,
          previewDurationMin: nextDuration,
          didMove: movedEnough,
        });
      }
    };

    const finishDrag = () => {
      cleanup();
      const finished = this.gridDrag();
      this.gridDrag.set(null);
      if (!finished) {
        return;
      }
      if (finished.didMove) {
        this.suppressNextSlotClick = true;
        setTimeout(() => {
          this.suppressNextSlotClick = false;
        }, 50);
      }

      const changed =
        finished.previewLocalDate !== finished.originLocalDate ||
        finished.previewStartMin !== finished.originStartMin ||
        finished.previewDurationMin !== finished.originDurationMin;

      if (!changed) {
        return;
      }

      this.persistGridBlockChange(
        finished.block,
        finished.previewLocalDate,
        finished.previewStartMin,
        finished.previewDurationMin,
      );
    };

    const cleanup = () => {
      if (typeof window !== 'undefined') {
        window.removeEventListener('pointermove', onPointerMove);
        window.removeEventListener('pointerup', finishDrag);
        window.removeEventListener('pointercancel', finishDrag);
      }
      if (this.activeDragCleanup === cleanup) {
        this.activeDragCleanup = null;
      }
    };

    this.activeDragCleanup = cleanup;
    if (typeof window !== 'undefined') {
      window.addEventListener('pointermove', onPointerMove);
      window.addEventListener('pointerup', finishDrag);
      window.addEventListener('pointercancel', finishDrag);
    }
  }

  private persistGridBlockChange(
    block: ScheduledBlockDto,
    targetLocalDate: string,
    startMin: number,
    durationMin: number,
  ): void {
    const tz = this.schedule()?.timeZoneId;
    const startUtc = this.zonedDateTimeToIso(targetLocalDate, startMin, tz);
    const endUtc = new Date(new Date(startUtc).getTime() + durationMin * 60_000).toISOString();

    this.isWorking.set(true);
    this.scheduleService
      .updateBlock(block.id, {
        title: block.title,
        startUtc,
        endUtc,
        habitId: block.habitId,
        routineStackId: block.routineStackId,
        goalMilestoneId: block.goalMilestoneId,
        bufferMinutes: block.bufferMinutes,
        notes: block.notes,
        isMinimumViable: block.isMinimumViable,
      })
      .subscribe({
        next: (updated) => {
          this.isWorking.set(false);
          this.loadSchedule(false);
          this.scheduleService.notifyScheduleChanged();
          this.snackBar.open(
            `Moved "${updated.title}" to ${updated.localDate} (${this.formatTimeRange(updated.startUtc, updated.endUtc)}).`,
            'Close',
            { duration: 3000 },
          );
        },
        error: (err) => {
          this.isWorking.set(false);
          this.snackBar.open(err?.error?.detail || 'Could not update scheduled block.', 'Close', {
            duration: 3500,
          });
        },
      });
  }

  private findGridDayAtClientX(clientX: number): string | null {
    const cols = this.hostElement.nativeElement.querySelectorAll(
      '.grid-day-col[data-day]',
    ) as NodeListOf<HTMLElement>;
    for (const col of cols) {
      const rect = col.getBoundingClientRect();
      if (clientX >= rect.left && clientX <= rect.right) {
        return col.getAttribute('data-day');
      }
    }
    return null;
  }

  private resolveExternalSourceKey(ev: ExternalCalendarEventDto): string {
    return (
      ev.calendarSourceKey || `${ev.sourceType}:${ev.externalCalendarId || ev.sourceLabel || ''}`
    );
  }

  private layoutDayGridItems(
    rawExternal: {
      event: ExternalCalendarEventDto;
      startMin: number;
      endMin: number;
      toneIndex: number;
      timeLabel: string;
    }[],
    rawBlocks: {
      block: ScheduledBlockDto;
      startMinutes: number;
      durationMinutes: number;
      isDragging: boolean;
      previewTimeLabel: string | null;
    }[],
    startHour: number,
  ): { timedEvents: GridTimedExternalItem[]; timedBlocks: GridTimedBlockItem[] } {
    const startOffsetMin = startHour * 60;

    type UnifiedItem =
      | {
          kind: 'external';
          key: string;
          start: number;
          end: number;
          ext: (typeof rawExternal)[number];
        }
      | {
          kind: 'block';
          key: string;
          start: number;
          end: number;
          blk: (typeof rawBlocks)[number];
        };

    const draggedBlocks = rawBlocks.filter((b) => b.isDragging);
    const staticItems: UnifiedItem[] = [
      ...rawExternal.map((ext) => ({
        kind: 'external' as const,
        key: `ext:${ext.event.id}`,
        start: ext.startMin,
        end: Math.max(ext.startMin + 15, ext.endMin),
        ext,
      })),
      ...rawBlocks
        .filter((b) => !b.isDragging)
        .map((blk) => ({
          kind: 'block' as const,
          key: `blk:${blk.block.id}`,
          start: blk.startMinutes,
          end: Math.max(blk.startMinutes + 15, blk.startMinutes + blk.durationMinutes),
          blk,
        })),
    ].sort((a, b) => {
      if (a.start !== b.start) {
        return a.start - b.start;
      }
      const durDiff = b.end - b.start - (a.end - a.start);
      if (durDiff !== 0) {
        return durDiff;
      }
      if (a.kind !== b.kind) {
        return a.kind === 'external' ? -1 : 1;
      }
      return a.key.localeCompare(b.key);
    });

    // Partition into transitively overlapping clusters
    const clusters: UnifiedItem[][] = [];
    let currentCluster: UnifiedItem[] = [];
    let clusterMaxEnd = -1;

    for (const item of staticItems) {
      if (currentCluster.length === 0 || item.start < clusterMaxEnd) {
        currentCluster.push(item);
        clusterMaxEnd = Math.max(clusterMaxEnd, item.end);
      } else {
        clusters.push(currentCluster);
        currentCluster = [item];
        clusterMaxEnd = item.end;
      }
    }
    if (currentCluster.length > 0) {
      clusters.push(currentCluster);
    }

    const timedEvents: GridTimedExternalItem[] = [];
    const timedBlocks: GridTimedBlockItem[] = [];

    for (const cluster of clusters) {
      const laneEnds: number[] = [];
      const placed = cluster.map((item) => {
        let lane = laneEnds.findIndex((endMin) => endMin <= item.start);
        if (lane === -1) {
          lane = laneEnds.length;
          laneEnds.push(item.end);
        } else {
          laneEnds[lane] = item.end;
        }
        return { item, lane };
      });

      const laneCount = Math.max(1, laneEnds.length);

      for (const entry of placed) {
        let colSpan = 1;
        for (let nextLane = entry.lane + 1; nextLane < laneCount; nextLane++) {
          const blocked = placed.some(
            (other) =>
              other.lane === nextLane &&
              other.item.start < entry.item.end &&
              other.item.end > entry.item.start,
          );
          if (blocked) {
            break;
          }
          colSpan++;
        }

        const leftPct = (entry.lane / laneCount) * 100;
        const widthPct = (colSpan / laneCount) * 100;
        const isCompact = widthPct <= 40;
        const topPx = (Math.max(0, entry.item.start - startOffsetMin) / 60) * GRID_HOUR_HEIGHT;

        if (entry.item.kind === 'external') {
          const ext = entry.item.ext;
          const heightPx = Math.max(24, ((ext.endMin - ext.startMin) / 60) * GRID_HOUR_HEIGHT);
          timedEvents.push({
            event: ext.event,
            startMinutes: ext.startMin,
            endMinutes: ext.endMin,
            topPx,
            heightPx,
            leftPct,
            widthPct,
            toneIndex: ext.toneIndex,
            isCompact,
            timeLabel: ext.timeLabel,
          });
        } else {
          const blk = entry.item.blk;
          const heightPx = Math.max(44, (blk.durationMinutes / 60) * GRID_HOUR_HEIGHT);
          timedBlocks.push({
            block: blk.block,
            startMinutes: blk.startMinutes,
            durationMinutes: blk.durationMinutes,
            topPx,
            heightPx,
            leftPct,
            widthPct,
            isCompact,
            isOverdue: this.isBlockOverdue(blk.block),
            isDragging: false,
            previewTimeLabel: blk.previewTimeLabel,
          });
        }
      }
    }

    for (const blk of draggedBlocks) {
      timedBlocks.push({
        block: blk.block,
        startMinutes: blk.startMinutes,
        durationMinutes: blk.durationMinutes,
        topPx: (Math.max(0, blk.startMinutes - startOffsetMin) / 60) * GRID_HOUR_HEIGHT,
        heightPx: Math.max(44, (blk.durationMinutes / 60) * GRID_HOUR_HEIGHT),
        leftPct: 0,
        widthPct: 100,
        isCompact: false,
        isOverdue: this.isBlockOverdue(blk.block),
        isDragging: true,
        previewTimeLabel: blk.previewTimeLabel,
      });
    }

    return { timedEvents, timedBlocks };
  }

  private getMinutesInTimeZone(date: Date, timeZoneId?: string | null): number {
    const safeTz = this.safeIntlTimeZone(timeZoneId);
    if (!safeTz) {
      return date.getHours() * 60 + date.getMinutes();
    }
    try {
      const parts = new Intl.DateTimeFormat('en-US', {
        timeZone: safeTz,
        hour: '2-digit',
        minute: '2-digit',
        hourCycle: 'h23',
      }).formatToParts(date);
      const h = Number(parts.find((p) => p.type === 'hour')?.value ?? '0') % 24;
      const m = Number(parts.find((p) => p.type === 'minute')?.value ?? '0');
      return h * 60 + m;
    } catch {
      return date.getHours() * 60 + date.getMinutes();
    }
  }

  private zonedDateTimeToIso(
    localDate: string,
    minutesFromMidnight: number,
    timeZoneId?: string | null,
  ): string {
    const [y, mo, d] = localDate.split('-').map(Number);
    const clampedMin = Math.max(
      0,
      Math.min(GRID_MINUTES_PER_DAY - 1, Math.round(minutesFromMidnight)),
    );
    const h = Math.floor(clampedMin / 60);
    const m = clampedMin % 60;
    const safeTz = this.safeIntlTimeZone(timeZoneId);
    if (!safeTz) {
      return new Date(y, mo - 1, d, h, m, 0, 0).toISOString();
    }

    const desiredWallMs = Date.UTC(y, mo - 1, d, h, m, 0, 0);
    let utcMs = desiredWallMs;
    const fmt = new Intl.DateTimeFormat('en-US', {
      timeZone: safeTz,
      year: 'numeric',
      month: '2-digit',
      day: '2-digit',
      hour: '2-digit',
      minute: '2-digit',
      hourCycle: 'h23',
    });

    for (let pass = 0; pass < 2; pass++) {
      const parts = fmt.formatToParts(new Date(utcMs));
      const wy = Number(parts.find((p) => p.type === 'year')?.value ?? y);
      const wmo = Number(parts.find((p) => p.type === 'month')?.value ?? mo);
      const wd = Number(parts.find((p) => p.type === 'day')?.value ?? d);
      const wh = Number(parts.find((p) => p.type === 'hour')?.value ?? h) % 24;
      const wm = Number(parts.find((p) => p.type === 'minute')?.value ?? m);
      const actualWallMs = Date.UTC(wy, wmo - 1, wd, wh, wm, 0, 0);
      utcMs += desiredWallMs - actualWallMs;
    }

    return new Date(utcMs).toISOString();
  }

  private formatMinutesHm(minutesFromMidnight: number): string {
    const h = Math.floor(minutesFromMidnight / 60);
    const m = minutesFromMidnight % 60;
    return `${String(h).padStart(2, '0')}:${String(m).padStart(2, '0')}`;
  }

  private formatMinutesLabel(minutesFromMidnight: number): string {
    const clamped = Math.max(0, Math.min(GRID_MINUTES_PER_DAY - 1, minutesFromMidnight));
    const h = Math.floor(clamped / 60);
    const m = clamped % 60;
    const dt = new Date(2026, 0, 1, h, m, 0, 0);
    return dt.toLocaleTimeString(undefined, { hour: 'numeric', minute: '2-digit' });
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
