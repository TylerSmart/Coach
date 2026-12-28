import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import {
  ExternalEventDetailDialogComponent,
  ExternalEventDetailDialogData,
} from './external-event-detail-dialog.component';

describe('ExternalEventDetailDialogComponent', () => {
  let fixture: ComponentFixture<ExternalEventDetailDialogComponent>;
  let dialogRefSpy: { close: ReturnType<typeof vi.fn> };

  const sampleData: ExternalEventDetailDialogData = {
    event: {
      id: 'ext-1',
      sourceType: 'Ics',
      sourceLabel: 'Work Calendar',
      externalCalendarId: 'work',
      title: 'Architecture Sync',
      startUtc: '2026-12-28T16:00:00Z',
      endUtc: '2026-12-28T17:00:00Z',
      isAllDay: false,
      busyState: 'Busy',
      isCoachOwned: false,
      calendarSourceKey: 'ics:work',
    },
    localDateLabel: 'Mon, Dec 28',
    timeRangeLabel: '9:00 AM – 10:00 AM',
    sourceToneIndex: 1,
    overlappingEvents: [
      {
        event: {
          id: 'ext-2',
          sourceType: 'Ics',
          sourceLabel: 'Wife Calendar',
          externalCalendarId: 'wife',
          title: 'School Dropoff',
          startUtc: '2026-12-28T16:15:00Z',
          endUtc: '2026-12-28T16:45:00Z',
          isAllDay: false,
          busyState: 'Busy',
          isCoachOwned: false,
          calendarSourceKey: 'ics:wife',
        },
        timeLabel: '9:15 AM – 9:45 AM',
        toneIndex: 2,
      },
    ],
    overlappingBlocks: [
      {
        block: {
          id: 'blk-1',
          habitId: 'h-1',
          habitTitle: 'Morning Walk',
          routineStackId: null,
          routineStackName: null,
          goalMilestoneId: null,
          goalMilestoneTitle: null,
          title: 'Morning Walk',
          notes: null,
          localDate: '2026-12-28',
          startUtc: '2026-12-28T16:30:00Z',
          endUtc: '2026-12-28T17:00:00Z',
          durationMinutes: 30,
          bufferMinutes: 5,
          status: 'Confirmed',
          hasConflict: true,
          conflictReason: 'Overlaps',
          externalGoogleEventId: null,
          isMinimumViable: false,
          aiRationale: null,
        },
        timeLabel: '9:30 AM – 10:00 AM',
      },
    ],
  };

  beforeEach(async () => {
    dialogRefSpy = { close: vi.fn() };

    await TestBed.configureTestingModule({
      imports: [ExternalEventDetailDialogComponent],
      providers: [
        { provide: MatDialogRef, useValue: dialogRefSpy },
        { provide: MAT_DIALOG_DATA, useValue: sampleData },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(ExternalEventDetailDialogComponent);
    fixture.detectChanges();
  });

  it('renders event metadata, overlapping events, and triggers edit block close result', () => {
    const el: HTMLElement = fixture.nativeElement;
    expect(el.textContent).toContain('Architecture Sync');
    expect(el.textContent).toContain('Work Calendar');
    expect(el.textContent).toContain('School Dropoff');
    expect(el.textContent).toContain('Morning Walk');

    const editBtn = el.querySelector(
      '[data-testid="detail-edit-block-blk-1"]',
    ) as HTMLButtonElement;
    expect(editBtn).toBeTruthy();
    editBtn.click();

    expect(dialogRefSpy.close).toHaveBeenCalledWith({
      editBlock: sampleData.overlappingBlocks[0].block,
    });
  });
});
