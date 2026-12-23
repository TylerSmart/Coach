import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { LifeAreaDialogComponent } from './life-area-dialog.component';

describe('LifeAreaDialogComponent', () => {
  let fixture: ComponentFixture<LifeAreaDialogComponent>;
  let component: LifeAreaDialogComponent;
  let mockDialogRef: { close: ReturnType<typeof vi.fn> };

  beforeEach(async () => {
    mockDialogRef = { close: vi.fn() };
    await TestBed.configureTestingModule({
      imports: [LifeAreaDialogComponent],
      providers: [
        { provide: MatDialogRef, useValue: mockDialogRef },
        { provide: MAT_DIALOG_DATA, useValue: null },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(LifeAreaDialogComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('submits new life area payload', () => {
    component['form'].patchValue({
      name: 'Deep Craft',
      iconName: 'code',
      colorToken: 'secondary',
    });
    component['submit']();

    expect(mockDialogRef.close).toHaveBeenCalledWith(
      expect.objectContaining({
        name: 'Deep Craft',
        iconName: 'code',
        colorToken: 'secondary',
      }),
    );
  });
});
