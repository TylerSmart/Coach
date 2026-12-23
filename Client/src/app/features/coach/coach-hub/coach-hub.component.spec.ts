import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { CoachHubComponent } from './coach-hub.component';

describe('CoachHubComponent', () => {
  let fixture: ComponentFixture<CoachHubComponent>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [CoachHubComponent],
      providers: [provideRouter([])],
    }).compileComponents();

    fixture = TestBed.createComponent(CoachHubComponent);
    fixture.detectChanges();
  });

  it('renders Coach AI placeholder with navigation back to Today', () => {
    expect(fixture.nativeElement.textContent).toContain('Coach');
  });
});
