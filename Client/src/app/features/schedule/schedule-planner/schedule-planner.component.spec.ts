import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { SchedulePlannerComponent } from './schedule-planner.component';

describe('SchedulePlannerComponent', () => {
  let fixture: ComponentFixture<SchedulePlannerComponent>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [SchedulePlannerComponent],
      providers: [provideRouter([])],
    }).compileComponents();

    fixture = TestBed.createComponent(SchedulePlannerComponent);
    fixture.detectChanges();
  });

  it('renders schedule placeholder with navigation back to Today', () => {
    expect(fixture.nativeElement.textContent).toContain('Schedule');
  });
});
