import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { Subject, of } from 'rxjs';
import { CoachAiService } from '../../../core/services/coach/coach-ai.service';
import { CoachChatComponent } from './coach-chat.component';

describe('CoachChatComponent', () => {
  let fixture: ComponentFixture<CoachChatComponent>;
  let component: CoachChatComponent;

  beforeEach(async () => {
    const changed = new Subject<void>();
    await TestBed.configureTestingModule({
      imports: [CoachChatComponent],
      providers: [
        {
          provide: CoachAiService,
          useValue: {
            coachAiChanged$: changed.asObservable(),
            getConversations: vi.fn().mockReturnValue(of([])),
            createConversation: vi.fn().mockReturnValue(
              of({
                id: 'c-1',
                title: 'Session',
                createdAt: '2026-12-22T00:00:00Z',
                modifiedAt: '2026-12-22T00:00:00Z',
                messageCount: 0,
              }),
            ),
            getMessages: vi.fn().mockReturnValue(of([])),
            sendMessage: vi.fn(),
            deleteConversation: vi.fn(),
            respondToProposal: vi.fn(),
          },
        },
        {
          provide: MatDialog,
          useValue: { open: vi.fn().mockReturnValue({ afterClosed: () => of(false) }) },
        },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(CoachChatComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('creates and starts new conversation', () => {
    expect(component).toBeTruthy();
  });

  it('renders starter prompt chips when a thread has no messages', () => {
    component['conversations'].set([
      {
        id: 'c-1',
        title: 'Session',
        createdAt: '2026-12-22T00:00:00Z',
        modifiedAt: '2026-12-22T00:00:00Z',
        messageCount: 0,
      },
    ]);
    component['activeConversationId'].set('c-1');
    fixture.detectChanges();

    const chips = fixture.nativeElement.querySelectorAll('[data-testid="chat-starter-chip"]');
    expect(chips.length).toBeGreaterThanOrEqual(3);
  });

  it('requires confirmation before deleting a coaching session', () => {
    const coachService = TestBed.inject(CoachAiService) as unknown as {
      deleteConversation: ReturnType<typeof vi.fn>;
    };
    coachService.deleteConversation.mockReturnValue(of(void 0));
    const conv = {
      id: 'c-1',
      title: 'Session',
      createdAt: '2026-12-22T00:00:00Z',
      modifiedAt: '2026-12-22T00:00:00Z',
      messageCount: 0,
    };
    component['conversations'].set([conv]);
    component['activeConversationId'].set('c-1');

    const dialog = TestBed.inject(MatDialog) as unknown as { open: ReturnType<typeof vi.fn> };
    dialog.open.mockReturnValue({ afterClosed: () => of(false) });
    component['deleteConversation'](conv, new Event('click'));
    expect(coachService.deleteConversation).not.toHaveBeenCalled();

    dialog.open.mockReturnValue({ afterClosed: () => of(true) });
    component['deleteConversation'](conv, new Event('click'));
    expect(coachService.deleteConversation).toHaveBeenCalledWith('c-1');
  });
});
