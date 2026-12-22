import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthService } from '../../auth/auth.service';
import { Collections } from './collections';

describe('Collections', () => {
  let httpMock: HttpTestingController;
  const mockAuth = {
    isAuthenticated: signal(true),
    currentUser: signal({ id: 'user-1', email: 'u1@example.test', roles: ['User'], fullName: 'User 1' }),
    initialized: signal(true),
  };

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [Collections],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: AuthService, useValue: mockAuth },
      ],
    }).compileComponents();
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
    TestBed.resetTestingModule();
  });

  it('shows loading, empty state, and creates a new collection', async () => {
    const fixture = TestBed.createComponent(Collections);
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Loading your collections');
    httpMock.expectOne('/api/collections').flush([]);
    await Promise.resolve();
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('No collections yet');

    const toggleBtn = fixture.nativeElement.querySelector('header button') as HTMLButtonElement;
    toggleBtn.click();
    fixture.detectChanges();

    const nameInput = fixture.nativeElement.querySelector('#create-collection-name') as HTMLInputElement;
    nameInput.value = 'My Stack';
    nameInput.dispatchEvent(new Event('input'));
    fixture.detectChanges();

    const form = fixture.nativeElement.querySelector('form.collection-form') as HTMLFormElement;
    form.dispatchEvent(new Event('submit'));
    fixture.detectChanges();

    const createReq = httpMock.expectOne('/api/collections');
    expect(createReq.request.method).toBe('POST');
    expect(createReq.request.body).toEqual({ name: 'My Stack', description: null });
    createReq.flush({
      id: 42,
      name: 'My Stack',
      description: null,
      itemCount: 0,
      createdAt: '2026-12-22T00:00:00Z',
      updatedAt: '2026-12-22T00:00:00Z',
      items: [],
    });
    await Promise.resolve();
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('My Stack');
    expect(fixture.nativeElement.textContent).toContain('0 tools');
  });

  it('shows error state and retries loading collections', async () => {
    const fixture = TestBed.createComponent(Collections);
    fixture.detectChanges();

    httpMock.expectOne('/api/collections').flush('Error', { status: 500, statusText: 'Server Error' });
    await Promise.resolve();
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Collections could not be loaded right now.');
    const retryBtn = fixture.nativeElement.querySelector('.state-panel button') as HTMLButtonElement;
    retryBtn.click();
    fixture.detectChanges();

    httpMock.expectOne('/api/collections').flush([
      {
        id: 7,
        name: 'Recovered',
        description: 'Back online',
        itemCount: 2,
        toolSlugs: ['a', 'b'],
        createdAt: '2026-12-22T00:00:00Z',
        updatedAt: '2026-12-22T00:00:00Z',
      },
    ]);
    await Promise.resolve();
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Recovered');
    expect(fixture.nativeElement.textContent).toContain('2 tools');
  });
});
