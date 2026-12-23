import { Component } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { RouterLink } from '@angular/router';

@Component({
  selector: 'app-schedule-planner',
  imports: [RouterLink, MatButtonModule, MatIconModule],
  templateUrl: './schedule-planner.component.html',
  styleUrl: './schedule-planner.component.scss',
})
export class SchedulePlannerComponent {}
