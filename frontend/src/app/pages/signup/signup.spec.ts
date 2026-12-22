import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Signup } from './signup';
import { AuthService } from '../../auth/auth.service';

describe('Signup', () => {
  let component: Signup;
  let fixture: ComponentFixture<Signup>;
  const auth = { register: vi.fn() };

  beforeEach(async () => {
    auth.register.mockReset();
    await TestBed.configureTestingModule({
      imports: [Signup],
      providers: [provideRouter([]), { provide: AuthService, useValue: auth }],
    }).compileComponents();

    fixture = TestBed.createComponent(Signup);
    component = fixture.componentInstance;
    await fixture.whenStable();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('shows the generic accepted response without logging the user in', async () => {
    auth.register.mockResolvedValue('If the address can receive email, confirmation instructions will be sent.');
    component.form.setValue({
      fullName: 'Compass User', email: 'user@example.test', password: 'Aa1!validPass', confirmPassword: 'Aa1!validPass',
    });
    await component.submit();

    expect(auth.register).toHaveBeenCalledWith({
      fullName: 'Compass User', email: 'user@example.test', password: 'Aa1!validPass',
    });
    expect(component.successMessage()).toContain('confirmation instructions');
    expect(component.loading()).toBe(false);
  });

  it('enforces the backend password policy before submission', async () => {
    component.form.setValue({
      fullName: 'Compass User', email: 'user@example.test', password: 'Aa1!', confirmPassword: 'Aa1!',
    });
    await component.submit();

    expect(component.form.controls.password.hasError('identityPassword')).toBe(true);
    expect(auth.register).not.toHaveBeenCalled();
  });
});
