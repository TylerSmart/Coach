import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { HabitDialogComponent } from './habit-dialog.component';

describe('HabitDialogComponent', () => {
  let fixture: ComponentFixture<HabitDialogComponent>;
  let component: HabitDialogComponent;
  let mockDialogRef: { close: ReturnType<typeof vi.fn> };

  beforeEach(async () => {
    mockDialogRef = { close: vi.fn() };
    await TestBed.configureTestingModule({
      imports: [HabitDialogComponent],
      providers: [
        { provide: MatDialogRef, useValue: mockDialogRef },
        { provide: MAT_DIALOG_DATA, useValue: {} },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(HabitDialogComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('submits QuitAvoid habit with daily cap and autoCleanMode', () => {
    component['form'].patchValue({
      title: 'Cap Caffeine After Noon',
      kind: 'QuitAvoid',
      maxAllowedValue: 2,
      targetUnit: 'cups',
      autoCleanMode: true,
    });
    component['submit']();

    expect(mockDialogRef.close).toHaveBeenCalledWith(
      expect.objectContaining({
        title: 'Cap Caffeine After Noon',
        kind: 'QuitAvoid',
        maxAllowedValue: 2,
        targetUnit: 'cups',
        autoCleanMode: true,
      }),
    );
  });

  it('supports SpecificWeekdays bitmask toggling', () => {
    component['form'].controls.cadenceType.setValue('SpecificWeekdays');
    const initial = component['weekdaysMask']();
    component['toggleWeekday'](1);
    expect(component['weekdaysMask']()).not.toBe(initial);
  });
});
