import { DatePipe } from '@angular/common';
import { Component, DestroyRef, OnInit, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar } from '@angular/material/snack-bar';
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
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatProgressSpinnerModule,
  ],
  templateUrl: './coach-chat.component.html',
  styleUrl: './coach-chat.component.scss',
})
export class CoachChatComponent implements OnInit {
  private readonly coachAiService = inject(CoachAiService);
  private readonly snackBar = inject(MatSnackBar);
  private readonly destroyRef = inject(DestroyRef);

  readonly aiReady = input<boolean>(false);
  readonly proposalResponded = output<void>();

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
  }

  protected startNewConversation(): void {
    this.coachAiService.createConversation().subscribe({
      next: (conv) => {
        this.conversations.update((curr) => [conv, ...curr]);
        this.activeConversationId.set(conv.id);
        this.messages.set([]);
      },
      error: () => {
        this.snackBar.open('Could not create coaching session.', 'Close', { duration: 3000 });
      },
    });
  }

  protected deleteConversation(conv: CoachConversationDto, event: Event): void {
    event.stopPropagation();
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
