import { Component } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { RouterLink } from '@angular/router';

@Component({
  selector: 'app-coach-hub',
  imports: [RouterLink, MatButtonModule, MatIconModule],
  templateUrl: './coach-hub.component.html',
  styleUrl: './coach-hub.component.scss',
})
export class CoachHubComponent {}
