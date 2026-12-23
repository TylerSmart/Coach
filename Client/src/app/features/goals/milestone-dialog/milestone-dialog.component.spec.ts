import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { MilestoneDialogComponent } from './milestone-dialog.component';

describe('MilestoneDialogComponent', () => {
  let fixture: ComponentFixture<MilestoneDialogComponent>;
  let component: MilestoneDialogComponent;
  let mockDialogRef: { close: ReturnType<typeof vi.fn> };

  beforeEach(async () => {
    mockDialogRef = { close: vi.fn() };
    await TestBed.configureTestingModule({
      imports: [MilestoneDialogComponent],
      providers: [
        { provide: MatDialogRef, useValue: mockDialogRef },
        { provide: MAT_DIALOG_DATA, useValue: { goalTitle: 'Run Half Marathon' } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(MilestoneDialogComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('validates title and emits milestone payload', () => {
    component['submit']();
    expect(mockDialogRef.close).not.toHaveBeenCalled();

    component['form'].patchValue({ title: 'Run 10K test race', estimatedMinutes: 60 });
    component['submit']();
    expect(mockDialogRef.close).toHaveBeenCalledWith(
      expect.objectContaining({
        title: 'Run 10K test race',
        estimatedMinutes: 60,
      }),
    );
  });
});
