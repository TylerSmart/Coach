import { DatePipe } from '@angular/common';
import { Component, DestroyRef, OnInit, inject, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar } from '@angular/material/snack-bar';
import { forkJoin } from 'rxjs';
import {
  CoachAiJobDto,
  CoachProposalDto,
  WeeklyCoachingBriefDto,
} from '../../../core/models/coach.models';
import { CoachAiService } from '../../../core/services/coach/coach-ai.service';

@Component({
  selector: 'app-weekly-briefs',
  imports: [DatePipe, MatButtonModule, MatCardModule, MatIconModule, MatProgressSpinnerModule],
  templateUrl: './weekly-briefs.component.html',
  styleUrl: './weekly-briefs.component.scss',
})
export class WeeklyBriefsComponent implements OnInit {
  private readonly coachAiService = inject(CoachAiService);
  private readonly snackBar = inject(MatSnackBar);
  private readonly destroyRef = inject(DestroyRef);

  readonly proposalResponded = output<void>();

  protected readonly briefs = signal<WeeklyCoachingBriefDto[]>([]);
  protected readonly pendingJobs = signal<CoachAiJobDto[]>([]);
  protected readonly isLoading = signal<boolean>(true);
  protected readonly isGenerating = signal<boolean>(false);
  protected readonly busyProposalId = signal<string | null>(null);

  ngOnInit(): void {
    this.loadData();

    this.coachAiService.coachAiChanged$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.loadData(false));
  }

  protected loadData(showSpinner = true): void {
    if (showSpinner) {
      this.isLoading.set(true);
    }

    forkJoin({
      briefs: this.coachAiService.getWeeklyBriefs(),
      jobs: this.coachAiService.listJobs(10),
    }).subscribe({
      next: ({ briefs, jobs }) => {
        this.briefs.set(briefs);
        this.pendingJobs.set(
          jobs.filter(
            (j) =>
              j.jobType === 'WeeklyBrief' &&
              (j.status === 'Queued' ||
                j.status === 'WaitingForLlmHost' ||
                j.status === 'Processing'),
          ),
        );
        this.isLoading.set(false);
      },
      error: () => {
        this.isLoading.set(false);
      },
    });
  }

  protected generateBrief(): void {
    this.isGenerating.set(true);
    this.coachAiService.generateWeeklyBrief().subscribe({
      next: (job) => {
        this.isGenerating.set(false);
        this.loadData(false);
        if (job.status === 'WaitingForLlmHost') {
          this.snackBar.open(
            'Local LLM host offline — brief queued and will retry automatically.',
            'Close',
            { duration: 4000 },
          );
        } else {
          this.snackBar.open('Weekly coaching brief generated.', 'Close', { duration: 2500 });
        }
      },
      error: (err) => {
        this.isGenerating.set(false);
        this.snackBar.open(err?.error?.detail || 'Failed to generate brief.', 'Close', {
          duration: 3500,
        });
      },
    });
  }

  protected respondProposal(proposal: CoachProposalDto, accept: boolean): void {
    this.busyProposalId.set(proposal.id);
    this.coachAiService.respondToProposal(proposal.id, accept).subscribe({
      next: (res) => {
        this.busyProposalId.set(null);
        this.briefs.update((curr) =>
          curr.map((b) => ({
            ...b,
            proposals: b.proposals.map((p) => (p.id === proposal.id ? res.proposal : p)),
          })),
        );
        this.snackBar.open(res.summary, 'Close', { duration: 3000 });
        this.proposalResponded.emit();
      },
      error: (err) => {
        this.busyProposalId.set(null);
        this.snackBar.open(err?.error?.detail || 'Could not apply proposal.', 'Close', {
          duration: 3500,
        });
      },
    });
  }
}
