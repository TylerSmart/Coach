import { Component, inject } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import {
  MAT_DIALOG_DATA,
  MatDialogActions,
  MatDialogContent,
  MatDialogRef,
  MatDialogTitle,
} from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import { ExternalCalendarEventDto, ScheduledBlockDto } from '../../../core/models/coach.models';

export interface OverlappingExternalItem {
  event: ExternalCalendarEventDto;
  timeLabel: string;
  toneIndex: number;
}

export interface OverlappingBlockItem {
  block: ScheduledBlockDto;
  timeLabel: string;
}

export interface ExternalEventDetailDialogData {
  event: ExternalCalendarEventDto;
  localDateLabel: string;
  timeRangeLabel: string;
  sourceToneIndex: number;
  overlappingEvents: OverlappingExternalItem[];
  overlappingBlocks: OverlappingBlockItem[];
}

export interface ExternalEventDetailDialogResult {
  editBlock?: ScheduledBlockDto;
}

@Component({
  selector: 'app-external-event-detail-dialog',
  imports: [MatDialogTitle, MatDialogContent, MatDialogActions, MatButtonModule, MatIconModule],
  templateUrl: './external-event-detail-dialog.component.html',
  styleUrl: './external-event-detail-dialog.component.scss',
})
export class ExternalEventDetailDialogComponent {
  private readonly dialogRef = inject(
    MatDialogRef<ExternalEventDetailDialogComponent, ExternalEventDetailDialogResult>,
  );
  protected readonly data = inject<ExternalEventDetailDialogData>(MAT_DIALOG_DATA);

  protected editOverlappingBlock(block: ScheduledBlockDto): void {
    this.dialogRef.close({ editBlock: block });
  }

  protected close(): void {
    this.dialogRef.close();
  }
}
