import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { fromDateOnly } from '../../../core/api/iso-date';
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
      targetDate: fromDateOnly('2027-06-30'),
      targetValue: 12,
      targetUnit: 'books',
      whyStatement: 'Keep learning all year',
    });
    component['submit']();

    expect(mockDialogRef.close).toHaveBeenCalledWith(
      expect.objectContaining({
        title: 'Read 12 Nonfiction Books',
        targetDate: '2027-06-30',
        targetValue: 12,
        targetUnit: 'books',
        whyStatement: 'Keep learning all year',
      }),
    );
  });

  it('keeps field explanations hidden by default and toggles individually or all at once', () => {
    expect(fixture.nativeElement.querySelector('[data-testid="goal-help-box-title"]')).toBeNull();

    fixture.nativeElement.querySelector('[data-testid="goal-help-btn-title"]').click();
    fixture.detectChanges();
    expect(
      fixture.nativeElement.querySelector('[data-testid="goal-help-box-title"]'),
    ).not.toBeNull();
    expect(
      fixture.nativeElement.querySelector('[data-testid="goal-help-box-organization"]'),
    ).toBeNull();

    fixture.nativeElement.querySelector('[data-testid="goal-toggle-all-help-btn"]').click();
    fixture.detectChanges();
    expect(
      fixture.nativeElement.querySelector('[data-testid="goal-help-box-organization"]'),
    ).not.toBeNull();
    expect(component['showAllHelp']()).toBe(true);

    fixture.nativeElement.querySelector('[data-testid="goal-toggle-all-help-btn"]').click();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[data-testid="goal-help-box-title"]')).toBeNull();
  });

  it('blocks advancing from Basics without a title and advances once valid', () => {
    expect(component['activeStepIndex']()).toBe(0);
    component['nextStep']();
    fixture.detectChanges();
    expect(component['activeStepIndex']()).toBe(0);
    expect(component['form'].controls.title.touched).toBe(true);

    component['form'].controls.title.setValue('Run a 10K');
    component['nextStep']();
    fixture.detectChanges();
    expect(component['activeStepIndex']()).toBe(1);

    component['previousStep']();
    fixture.detectChanges();
    expect(component['activeStepIndex']()).toBe(0);
  });
});
