import { DecimalPipe } from '@angular/common';
import { Component, input, output, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { RouterLink } from '@angular/router';
import { GoalDto, GoalMilestoneDto } from '../../../core/models/coach.models';

@Component({
  selector: 'app-today-goals-card',
  imports: [
    DecimalPipe,
    RouterLink,
    MatButtonModule,
    MatCardModule,
    MatCheckboxModule,
    MatIconModule,
    MatProgressBarModule,
    MatTooltipModule,
  ],
  templateUrl: './today-goals-card.component.html',
  styleUrl: './today-goals-card.component.scss',
})
export class TodayGoalsCardComponent {
  readonly goals = input.required<GoalDto[]>();
  readonly busyGoalIds = input<ReadonlySet<string>>(new Set());

  readonly createGoal = output<void>();
  readonly editGoal = output<GoalDto>();
  readonly incrementGoalValue = output<{ goal: GoalDto; delta: number }>();
  readonly toggleMilestone = output<GoalMilestoneDto>();

  protected readonly expandedGoalIds = signal<ReadonlySet<string>>(new Set());

  protected isExpanded(goalId: string): boolean {
    return this.expandedGoalIds().has(goalId);
  }

  protected toggleExpanded(goalId: string): void {
    this.expandedGoalIds.update((curr) => {
      const next = new Set(curr);
      if (next.has(goalId)) {
        next.delete(goalId);
      } else {
        next.add(goalId);
      }
      return next;
    });
  }

  protected shareBadge(goal: GoalDto): string | null {
    if (!goal.isShared) {
      return null;
    }
    const role = goal.accessRole ?? 'Owner';
    if (role === 'Owner') {
      return 'Shared';
    }
    if (role === 'Viewer') {
      return `Following · ${goal.ownerUsername ?? 'Owner'}`;
    }
    return `Shared by ${goal.ownerUsername ?? 'Owner'}`;
  }
}
