import { Component, DestroyRef, OnInit, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatTabsModule } from '@angular/material/tabs';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { CoachAiStatusDto } from '../../../core/models/coach.models';
import { CoachRealtimeService } from '../../../core/services/coach-realtime/coach-realtime.service';
import { CoachAiService } from '../../../core/services/coach/coach-ai.service';
import { CoachChatComponent } from '../coach-chat/coach-chat.component';
import { GoalArchitectComponent } from '../goal-architect/goal-architect.component';
import { WeeklyBriefsComponent } from '../weekly-briefs/weekly-briefs.component';

@Component({
  selector: 'app-coach-hub',
  imports: [
    RouterLink,
    MatButtonModule,
    MatIconModule,
    MatTabsModule,
    CoachChatComponent,
    WeeklyBriefsComponent,
    GoalArchitectComponent,
  ],
  templateUrl: './coach-hub.component.html',
  styleUrl: './coach-hub.component.scss',
})
export class CoachHubComponent implements OnInit {
  private readonly coachAiService = inject(CoachAiService);
  private readonly realtimeService = inject(CoachRealtimeService);
  private readonly route = inject(ActivatedRoute);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly status = signal<CoachAiStatusDto | null>(null);
  protected readonly selectedTab = signal<number>(0);

  ngOnInit(): void {
    this.route.queryParamMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => {
      const tab = params.get('tab');
      if (tab === 'briefs') {
        this.selectedTab.set(1);
      } else if (tab === 'architect') {
        this.selectedTab.set(2);
      }
    });
    this.loadStatus();

    this.realtimeService.events$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((evt) => {
      if (evt.eventType.startsWith('ai.')) {
        this.coachAiService.notifyChanged();
      }
    });
  }

  protected loadStatus(): void {
    this.coachAiService.getStatus().subscribe({
      next: (s) => this.status.set(s),
      error: () => undefined,
    });
  }

  protected formatPersonaLabel(preset: string): string {
    switch (preset) {
      case 'SupportivePragmatic':
        return 'Supportive & Pragmatic';
      case 'DirectToughLove':
        return 'Direct & Tough-Love';
      case 'AnalyticalDataDriven':
        return 'Analytical & Data-Driven';
      case 'WarmAccountability':
        return 'Warm Accountability';
      default:
        return preset;
    }
  }
}
