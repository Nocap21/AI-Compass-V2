import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Login } from './login';
import { AuthService } from '../../auth/auth.service';

describe('Login', () => {
  let component: Login;
  let fixture: ComponentFixture<Login>;
  const auth = { login: vi.fn() };

  beforeEach(async () => {
    auth.login.mockReset();
    await TestBed.configureTestingModule({
      imports: [Login],
      providers: [provideRouter([]), { provide: AuthService, useValue: auth }],
    }).compileComponents();

    fixture = TestBed.createComponent(Login);
    component = fixture.componentInstance;
    await fixture.whenStable();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('shows generic credential and verification guidance after a login failure', async () => {
    auth.login.mockRejectedValue(new Error('private backend detail'));
    component.form.setValue({ email: 'user@example.test', password: 'password' });
    await component.submit();

    expect(component.message()).toContain('If you recently registered, confirm your email first.');
    expect(component.message()).not.toContain('private backend detail');
  });
});
