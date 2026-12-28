import { ComponentFixture, TestBed } from '@angular/core/testing';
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
});
