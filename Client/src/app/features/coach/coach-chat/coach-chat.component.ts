import { BreakpointObserver } from '@angular/cdk/layout';
import { DatePipe } from '@angular/common';
import {
  Component,
  DestroyRef,
  OnInit,
  inject,
  input,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatChipsModule } from '@angular/material/chips';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatListModule } from '@angular/material/list';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatDrawer, MatSidenavModule } from '@angular/material/sidenav';
import { MatSnackBar } from '@angular/material/snack-bar';
import { map } from 'rxjs';
import {
  ConfirmDialogComponent,
  ConfirmDialogData,
} from '../../../shared/components/confirm-dialog/confirm-dialog.component';
import {
  CoachConversationDto,
  CoachMessageDto,
  CoachProposalDto,
} from '../../../core/models/coach.models';
import { CoachAiService } from '../../../core/services/coach/coach-ai.service';

@Component({
  selector: 'app-coach-chat',
  imports: [
    DatePipe,
    FormsModule,
    MatButtonModule,
    MatCardModule,
    MatChipsModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatListModule,
    MatProgressSpinnerModule,
    MatSidenavModule,
  ],
  templateUrl: './coach-chat.component.html',
  styleUrl: './coach-chat.component.scss',
})
export class CoachChatComponent implements OnInit {
  private readonly coachAiService = inject(CoachAiService);
  private readonly breakpointObserver = inject(BreakpointObserver);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);
  private readonly destroyRef = inject(DestroyRef);
  private readonly sessionsDrawer = viewChild<MatDrawer>('sessionsDrawer');

  readonly aiReady = input<boolean>(false);
  readonly proposalResponded = output<void>();

  protected readonly isCompactLayout = toSignal(
    this.breakpointObserver.observe('(max-width: 820px)').pipe(map((r) => r.matches)),
    { initialValue: false },
  );

  protected readonly conversations = signal<CoachConversationDto[]>([]);
  protected readonly activeConversationId = signal<string | null>(null);
  protected readonly messages = signal<CoachMessageDto[]>([]);
  protected readonly isLoading = signal<boolean>(true);
  protected readonly isSending = signal<boolean>(false);
  protected readonly busyProposalId = signal<string | null>(null);
  protected draftMessage = '';
  protected readonly starterPrompts: readonly string[] = [
    'Scale my week to Minimum Viable',
    'Analyze my top slip triggers',
    "Plan around today's meetings",
    'Which habit needs my focus most today?',
  ];

  ngOnInit(): void {
    this.loadConversations();

    this.coachAiService.coachAiChanged$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => {
      const activeId = this.activeConversationId();
      if (activeId) {
        this.loadMessages(activeId);
      }
    });
  }

  protected loadConversations(selectFirstIfNone = true): void {
    this.isLoading.set(true);
    this.coachAiService.getConversations().subscribe({
      next: (list) => {
        this.conversations.set(list);
        this.isLoading.set(false);
        if (selectFirstIfNone && !this.activeConversationId() && list.length > 0) {
          this.selectConversation(list[0].id);
        }
      },
      error: () => {
        this.isLoading.set(false);
      },
    });
  }

  protected selectConversation(id: string): void {
    this.activeConversationId.set(id);
    this.loadMessages(id);
    if (this.isCompactLayout()) {
      void this.sessionsDrawer()?.close();
    }
  }

  protected startNewConversation(): void {
    this.coachAiService.createConversation().subscribe({
      next: (conv) => {
        this.conversations.update((curr) => [conv, ...curr]);
        this.activeConversationId.set(conv.id);
        this.messages.set([]);
        if (this.isCompactLayout()) {
          void this.sessionsDrawer()?.close();
        }
      },
      error: () => {
        this.snackBar.open('Could not create coaching session.', 'Close', { duration: 3000 });
      },
    });
  }

  protected deleteConversation(conv: CoachConversationDto, event: Event): void {
    event.stopPropagation();
    const ref = this.dialog.open<ConfirmDialogComponent, ConfirmDialogData, boolean>(
      ConfirmDialogComponent,
      {
        width: '400px',
        maxWidth: '95vw',
        data: {
          title: 'Delete Coaching Session',
          message: `Delete session "${conv.title}" and its message history?`,
          confirmText: 'Delete',
          isDestructive: true,
        },
      },
    );
    ref.afterClosed().subscribe((confirmed) => {
      if (!confirmed) {
        return;
      }
      this.coachAiService.deleteConversation(conv.id).subscribe({
        next: () => {
          const remaining = this.conversations().filter((c) => c.id !== conv.id);
          this.conversations.set(remaining);
          if (this.activeConversationId() === conv.id) {
            this.activeConversationId.set(remaining[0]?.id ?? null);
            if (remaining[0]) {
              this.loadMessages(remaining[0].id);
            } else {
              this.messages.set([]);
            }
          }
        },
        error: () => undefined,
      });
    });
  }

  protected sendStarterPrompt(prompt: string): void {
    if (this.isSending()) {
      return;
    }
    this.draftMessage = prompt;
    this.sendMessage();
  }

  protected sendMessage(): void {
    const text = this.draftMessage.trim();
    if (!text || this.isSending()) {
      return;
    }

    const existingId = this.activeConversationId();
    if (!existingId) {
      this.isSending.set(true);
      this.coachAiService.createConversation().subscribe({
        next: (conv) => {
          this.conversations.update((curr) => [conv, ...curr]);
          this.activeConversationId.set(conv.id);
          this.dispatchMessage(conv.id, text);
        },
        error: () => {
          this.isSending.set(false);
        },
      });
      return;
    }

    this.dispatchMessage(existingId, text);
  }

  private dispatchMessage(conversationId: string, content: string): void {
    this.isSending.set(true);
    this.coachAiService.sendMessage(conversationId, content).subscribe({
      next: (res) => {
        this.draftMessage = '';
        this.isSending.set(false);
        this.messages.update((curr) => [...curr, res.userMessage, res.assistantMessage]);
        this.loadConversations(false);
      },
      error: (err) => {
        this.isSending.set(false);
        this.snackBar.open(err?.error?.detail || 'Could not send message.', 'Close', {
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
        this.messages.update((msgs) =>
          msgs.map((m) => ({
            ...m,
            proposals: m.proposals.map((p) => (p.id === proposal.id ? res.proposal : p)),
          })),
        );
        this.snackBar.open(res.summary, 'Close', { duration: 3000 });
        this.proposalResponded.emit();
      },
      error: (err) => {
        this.busyProposalId.set(null);
        this.snackBar.open(err?.error?.detail || 'Could not update proposal.', 'Close', {
          duration: 3500,
        });
      },
    });
  }

  private loadMessages(conversationId: string): void {
    this.coachAiService.getMessages(conversationId).subscribe({
      next: (list) => this.messages.set(list),
      error: () => undefined,
    });
  }
}
