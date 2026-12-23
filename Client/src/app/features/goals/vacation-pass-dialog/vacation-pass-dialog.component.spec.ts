import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { fromDateOnly } from '../../../core/api/iso-date';
import { VacationPassDialogComponent } from './vacation-pass-dialog.component';

describe('VacationPassDialogComponent', () => {
  let fixture: ComponentFixture<VacationPassDialogComponent>;
  let component: VacationPassDialogComponent;
  let mockDialogRef: { close: ReturnType<typeof vi.fn> };

  beforeEach(async () => {
    mockDialogRef = { close: vi.fn() };
    await TestBed.configureTestingModule({
      imports: [VacationPassDialogComponent],
      providers: [
        { provide: MatDialogRef, useValue: mockDialogRef },
        { provide: MAT_DIALOG_DATA, useValue: { habits: [] } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(VacationPassDialogComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('submits vacation pass date range', () => {
    component['form'].patchValue({
      title: 'Holiday Trip',
      startDate: fromDateOnly('2026-12-24'),
      endDate: fromDateOnly('2026-12-27'),
      appliesToAllHabits: true,
    });
    component['submit']();

    expect(mockDialogRef.close).toHaveBeenCalledWith(
      expect.objectContaining({
        title: 'Holiday Trip',
        startDate: '2026-12-24',
        endDate: '2026-12-27',
        appliesToAllHabits: true,
      }),
    );
  });
});
