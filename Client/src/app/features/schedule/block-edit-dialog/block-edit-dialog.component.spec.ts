import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { fromDateOnly, fromLocalTime } from '../../../core/api/iso-date';
import { BlockEditDialogComponent } from './block-edit-dialog.component';

describe('BlockEditDialogComponent', () => {
  let fixture: ComponentFixture<BlockEditDialogComponent>;
  let component: BlockEditDialogComponent;
  let mockDialogRef: { close: ReturnType<typeof vi.fn> };

  beforeEach(async () => {
    mockDialogRef = { close: vi.fn() };
    await TestBed.configureTestingModule({
      imports: [BlockEditDialogComponent],
      providers: [
        { provide: MatDialogRef, useValue: mockDialogRef },
        {
          provide: MAT_DIALOG_DATA,
          useValue: { defaultDate: '2026-12-22', defaultDurationMinutes: 30 },
        },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(BlockEditDialogComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('validates end time after start time and emits CreateOrUpdateBlockRequest', () => {
    component['form'].patchValue({
      title: 'Evening Walk',
      localDate: fromDateOnly('2026-12-22'),
      startTime: fromLocalTime('18:00'),
      endTime: fromLocalTime('17:00'),
    });
    component['submit']();
    expect(component['timeRangeError']()).toContain('after start');
    expect(mockDialogRef.close).not.toHaveBeenCalled();

    component['form'].patchValue({ endTime: fromLocalTime('18:30') });
    component['submit']();
    expect(mockDialogRef.close).toHaveBeenCalledWith(
      expect.objectContaining({
        title: 'Evening Walk',
        bufferMinutes: 5,
      }),
    );
  });
});
