import { DecimalPipe } from '@angular/common';
import { Component, computed, input, output } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatIconModule } from '@angular/material/icon';
import { MatMenuModule } from '@angular/material/menu';
import { MatTooltipModule } from '@angular/material/tooltip';
import { HabitDto } from '../../../core/models/coach.models';

@Component({
  selector: 'app-anytime-habit-row',
  imports: [
    DecimalPipe,
    MatButtonModule,
    MatCheckboxModule,
    MatIconModule,
    MatMenuModule,
    MatTooltipModule,
  ],
  templateUrl: './anytime-habit-row.component.html',
  styleUrl: './anytime-habit-row.component.scss',
})
export class AnytimeHabitRowComponent {
  readonly habit = input.required<HabitDto>();
  readonly busy = input<boolean>(false);

  readonly toggleDone = output<{ habit: HabitDto; checked: boolean }>();
  readonly incrementValue = output<{ habit: HabitDto; delta: number }>();
  readonly openTimer = output<HabitDto>();
  readonly editHabit = output<HabitDto>();
  readonly shareHabit = output<HabitDto>();

  protected readonly isViewer = computed(() => (this.habit().accessRole ?? 'Owner') === 'Viewer');
  protected readonly todayLog = computed(() => this.habit().adherence.todayLog);
  protected readonly isDoneToday = computed(
    () => this.todayLog()?.status === 'Full' || this.todayLog()?.status === 'MinimumViable',
  );
  protected readonly loggedValue = computed(() => this.todayLog()?.loggedValue ?? 0);
  protected readonly totalCompleted = computed(
    () => this.habit().adherence.totalFullCount + this.habit().adherence.totalMinimumViableCount,
  );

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

  protected onCheckboxChange(checked: boolean): void {
    this.toggleDone.emit({ habit: this.habit(), checked });
  }
}
