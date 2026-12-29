import { DecimalPipe } from '@angular/common';
import { Component, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatExpansionModule } from '@angular/material/expansion';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { RouterLink } from '@angular/router';
import { GoalDto, GoalMilestoneDto } from '../../../core/models/coach.models';

@Component({
  selector: 'app-today-goals-card',
  imports: [
    DecimalPipe,
    FormsModule,
    RouterLink,
    MatButtonModule,
    MatCardModule,
    MatCheckboxModule,
    MatExpansionModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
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
  readonly setGoalValue = output<{ goal: GoalDto; value: number }>();
  readonly toggleMilestone = output<GoalMilestoneDto>();

  protected readonly expandedGoalIds = signal<ReadonlySet<string>>(new Set());
  protected readonly editingGoalId = signal<string | null>(null);
  protected customGoalValue = 0;

  protected toggleCustomEditor(goal: GoalDto): void {
    if (this.editingGoalId() === goal.id) {
      this.editingGoalId.set(null);
      return;
    }
    this.customGoalValue = goal.currentValue ?? 0;
    this.editingGoalId.set(goal.id);
  }

  protected submitGoalValue(goal: GoalDto): void {
    const parsed = Number(this.customGoalValue);
    if (!Number.isFinite(parsed) || parsed < 0) {
      return;
    }
    this.editingGoalId.set(null);
    this.setGoalValue.emit({ goal, value: parsed });
  }

  protected isExpanded(goalId: string): boolean {
    return this.expandedGoalIds().has(goalId);
  }

  protected setExpanded(goalId: string, expanded: boolean): void {
    this.expandedGoalIds.update((curr) => {
      const next = new Set(curr);
      if (expanded) {
        next.add(goalId);
      } else {
        next.delete(goalId);
      }
      return next;
    });
  }

  protected toggleExpanded(goalId: string): void {
    this.setExpanded(goalId, !this.isExpanded(goalId));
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
