import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatSnackBar } from '@angular/material/snack-bar';
import { of } from 'rxjs';
import { AdminLlmService } from '../../../core/services/coach/admin-llm.service';
import { AdminLlmPanelComponent } from './admin-llm-panel.component';

describe('AdminLlmPanelComponent', () => {
  let fixture: ComponentFixture<AdminLlmPanelComponent>;
  let component: AdminLlmPanelComponent;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [AdminLlmPanelComponent],
      providers: [
        {
          provide: AdminLlmService,
          useValue: {
            getOverview: vi.fn().mockReturnValue(
              of({
                connections: [],
                models: [],
                profiles: [],
                workflows: { fastProfileId: null, reasoningProfileId: null },
              }),
            ),
          },
        },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(AdminLlmPanelComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('renders admin local LLM settings panel', () => {
    expect(component).toBeTruthy();
  });
});
