import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { GoalDialogComponent } from './goal-dialog.component';

describe('GoalDialogComponent', () => {
  let fixture: ComponentFixture<GoalDialogComponent>;
  let component: GoalDialogComponent;
  let mockDialogRef: { close: ReturnType<typeof vi.fn> };

  beforeEach(async () => {
    mockDialogRef = { close: vi.fn() };
    await TestBed.configureTestingModule({
      imports: [GoalDialogComponent],
      providers: [
        { provide: MatDialogRef, useValue: mockDialogRef },
        { provide: MAT_DIALOG_DATA, useValue: { lifeAreas: [] } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(GoalDialogComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('submits valid goal form payload', () => {
    component['form'].patchValue({
      title: 'Read 12 Nonfiction Books',
      targetValue: 12,
      targetUnit: 'books',
      whyStatement: 'Keep learning all year',
    });
    component['submit']();

    expect(mockDialogRef.close).toHaveBeenCalledWith(
      expect.objectContaining({
        title: 'Read 12 Nonfiction Books',
        targetValue: 12,
        targetUnit: 'books',
      }),
    );
  });
});
