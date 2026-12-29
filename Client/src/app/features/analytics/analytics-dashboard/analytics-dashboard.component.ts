import { DecimalPipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatCardModule } from '@angular/material/card';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { Router } from '@angular/router';
import { toDateOnly } from '../../../core/api/iso-date';
import {
  CoachProposalDto,
  GoalDto,
  HabitAnalyticsOverviewDto,
  HabitDto,
} from '../../../core/models/coach.models';
import {
  AnalyticsService,
  parseAnalyticsScope,
} from '../../../core/services/analytics/analytics.service';
import { CoachAiService } from '../../../core/services/coach/coach-ai.service';
import { GoalsService } from '../../../core/services/goals/goals.service';
import { HabitsService } from '../../../core/services/habits/habits.service';
import { ConsistencyHeatmapComponent } from '../consistency-heatmap/consistency-heatmap.component';
import { TrendChartComponent } from '../trend-chart/trend-chart.component';

@Component({
  selector: 'app-analytics-dashboard',
  imports: [
    DecimalPipe,
    MatButtonModule,
    MatButtonToggleModule,
    MatCardModule,
    MatFormFieldModule,
    MatIconModule,
    MatProgressBarModule,
    MatProgressSpinnerModule,
    MatSelectModule,
    ConsistencyHeatmapComponent,
    TrendChartComponent,
  ],
  templateUrl: './analytics-dashboard.component.html',
  styleUrl: './analytics-dashboard.component.scss',
})
export class AnalyticsDashboardComponent implements OnInit {
  private readonly analyticsService = inject(AnalyticsService);
  private readonly habitsService = inject(HabitsService);
  private readonly goalsService = inject(GoalsService);
  private readonly coachAiService = inject(CoachAiService);
  private readonly router = inject(Router);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly overview = signal<HabitAnalyticsOverviewDto | null>(null);
  protected readonly habits = signal<HabitDto[]>([]);
  protected readonly goals = signal<GoalDto[]>([]);
  protected readonly selectedScope = signal<string>('all');
  protected readonly selectedDays = signal<30 | 90 | 365>(90);
  protected readonly rampProposals = signal<CoachProposalDto[]>([]);
  protected readonly rampEvaluationMessage = signal<string | null>(null);
  protected readonly isLoading = signal<boolean>(true);
  protected readonly isWorking = signal<boolean>(false);

  ngOnInit(): void {
    this.habitsService.getHabits().subscribe({
      next: (list) => this.habits.set(list),
      error: () => undefined,
    });
    this.goalsService.getGoals().subscribe({
      next: (list) => this.goals.set(list),
      error: () => undefined,
    });
    this.loadOverview();
  }

  protected loadOverview(showSpinner = true): void {
    if (showSpinner) {
      this.isLoading.set(true);
    }

    const { habitId, goalId } = parseAnalyticsScope(this.selectedScope());
    this.analyticsService.getOverview(this.selectedDays(), habitId, goalId, null).subscribe({
      next: (dto) => {
        this.overview.set(dto);
        this.isLoading.set(false);
      },
      error: () => {
        this.isLoading.set(false);
      },
    });
  }

  protected setDays(days: 30 | 90 | 365): void {
    if (this.selectedDays() === days) {
      return;
    }
    this.selectedDays.set(days);
    this.loadOverview();
  }

  protected onScopeChange(scope: string): void {
    if (this.selectedScope() === scope) {
      return;
    }
    this.selectedScope.set(scope || 'all');
    this.loadOverview();
  }

  protected onHeatmapDateSelected(localDate: string): void {
    if (!localDate) {
      return;
    }
    void this.router.navigate(['/today'], { queryParams: { date: localDate } });
  }

  protected checkRampUps(): void {
    this.isWorking.set(true);
    this.analyticsService.evaluateRampUps().subscribe({
      next: (res) => {
        this.isWorking.set(false);
        this.rampProposals.set(res.proposals);
        const msg =
          res.proposalsCreated > 0
            ? `Generated ${res.proposalsCreated} progressive ramp-up proposal(s) for review.`
            : 'No ramp-up adjustments triggered right now — keep logging ramp-enabled habits.';
        this.rampEvaluationMessage.set(msg);
        this.snackBar.open(msg, 'Close', { duration: 3500 });
      },
      error: () => {
        this.isWorking.set(false);
        this.snackBar.open('Could not evaluate ramp-ups right now.', 'Close', { duration: 3000 });
      },
    });
  }

  protected respondRampProposal(proposal: CoachProposalDto, accept: boolean): void {
    this.isWorking.set(true);
    this.coachAiService.respondToProposal(proposal.id, accept).subscribe({
      next: (res) => {
        this.isWorking.set(false);
        this.rampProposals.update((curr) =>
          curr.map((p) => (p.id === proposal.id ? res.proposal : p)),
        );
        this.loadOverview(false);
        this.snackBar.open(res.summary, 'Close', { duration: 3000 });
      },
      error: () => {
        this.isWorking.set(false);
      },
    });
  }

  protected downloadJson(): void {
    this.analyticsService.exportJson().subscribe({
      next: (blob) => this.saveBlob(blob, `coach-export-${toDateOnly(new Date())}.json`),
      error: () => this.snackBar.open('Could not export JSON.', 'Close', { duration: 3000 }),
    });
  }

  protected downloadCsv(): void {
    this.analyticsService.exportCsv().subscribe({
      next: (blob) => this.saveBlob(blob, `coach-logs-${toDateOnly(new Date())}.csv`),
      error: () => this.snackBar.open('Could not export CSV.', 'Close', { duration: 3000 }),
    });
  }

  protected onImportFileSelected(event: Event): void {
    const input = event.target as HTMLInputElement | null;
    const file = input?.files?.[0];
    if (!file) {
      return;
    }

    const reader = new FileReader();
    reader.onload = () => {
      const content = typeof reader.result === 'string' ? reader.result : '';
      if (!content.trim()) {
        this.snackBar.open('Selected file is empty.', 'Close', { duration: 3000 });
        return;
      }

      this.isWorking.set(true);
      this.analyticsService.importJson(content).subscribe({
        next: (res) => {
          this.isWorking.set(false);
          const total =
            res.lifeAreasImported +
            res.goalsImported +
            res.milestonesImported +
            res.routineStacksImported +
            res.habitsImported +
            res.habitLogsImported +
            res.vacationPassesImported;
          const summary =
            total > 0
              ? `Imported ${res.habitsImported} habit(s), ${res.habitLogsImported} log(s), ${res.goalsImported} goal(s). (${res.skippedDuplicates} duplicate(s) skipped)`
              : `No new records imported (${res.skippedDuplicates} duplicate(s) skipped).`;
          this.snackBar.open(summary, 'Close', { duration: 4500 });
          this.habitsService.getHabits().subscribe({
            next: (list) => this.habits.set(list),
            error: () => undefined,
          });
          this.goalsService.getGoals().subscribe({
            next: (list) => this.goals.set(list),
            error: () => undefined,
          });
          this.loadOverview(false);
        },
        error: (err) => {
          this.isWorking.set(false);
          this.snackBar.open(err?.error?.detail || 'Could not import JSON archive.', 'Close', {
            duration: 4000,
          });
        },
      });
    };
    reader.readAsText(file);
    if (input) {
      input.value = '';
    }
  }

  private saveBlob(blob: Blob, fileName: string): void {
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = fileName;
    a.click();
    URL.revokeObjectURL(url);
  }
}
