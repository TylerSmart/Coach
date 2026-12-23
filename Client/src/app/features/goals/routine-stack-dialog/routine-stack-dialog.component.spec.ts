import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { RoutineStackDialogComponent } from './routine-stack-dialog.component';

describe('RoutineStackDialogComponent', () => {
  let fixture: ComponentFixture<RoutineStackDialogComponent>;
  let component: RoutineStackDialogComponent;
  let mockDialogRef: { close: ReturnType<typeof vi.fn> };

  beforeEach(async () => {
    mockDialogRef = { close: vi.fn() };
    await TestBed.configureTestingModule({
      imports: [RoutineStackDialogComponent],
      providers: [
        { provide: MatDialogRef, useValue: mockDialogRef },
        { provide: MAT_DIALOG_DATA, useValue: { habits: [] } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(RoutineStackDialogComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('toggles routine habits and submits routine payload', () => {
    component['toggleHabit']('h-1');
    component['form'].patchValue({ name: 'Morning Shutdown' });
    component['submit']();

    expect(mockDialogRef.close).toHaveBeenCalledWith(
      expect.objectContaining({
        name: 'Morning Shutdown',
        orderedHabitIds: ['h-1'],
      }),
    );
  });
});
