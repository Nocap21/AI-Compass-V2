import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { AuthService } from '../../auth/auth.service';
import { CollectionDetails } from './collection-details';

describe('CollectionDetails', () => {
  let httpMock: HttpTestingController;
  const mockAuth = {
    isAuthenticated: signal(true),
    currentUser: signal({ id: 'user-1', email: 'u1@example.test', roles: ['User'], fullName: 'User 1' }),
    initialized: signal(true),
  };

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [CollectionDetails],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: AuthService, useValue: mockAuth },
        {
          provide: ActivatedRoute,
          useValue: { paramMap: of(convertToParamMap({ id: '5' })) },
        },
      ],
    }).compileComponents();
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
    TestBed.resetTestingModule();
  });

  it('loads collection tools and removes a tool from the collection', async () => {
    const fixture = TestBed.createComponent(CollectionDetails);
    fixture.detectChanges();

    // CollectionService effect also triggers GET /api/collections
    httpMock.expectOne('/api/collections').flush([]);
    const detailReq = httpMock.expectOne('/api/collections/5');
    detailReq.flush({
      id: 5,
      name: 'Design Stack',
      description: 'UI tools',
      itemCount: 1,
      createdAt: '2026-12-22T00:00:00Z',
      updatedAt: '2026-12-22T00:00:00Z',
      items: [
        {
          id: 9,
          name: 'PixelCraft',
          slug: 'pixelcraft',
          shortDescription: 'Design assistant',
          officialUrl: 'https://example.test/pixelcraft',
          logoUrl: null,
          category: null,
          createdAt: '2026-12-01T00:00:00Z',
          addedAt: '2026-12-22T01:00:00Z',
        },
      ],
    });
    await Promise.resolve();
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Design Stack');
    expect(fixture.nativeElement.textContent).toContain('PixelCraft');

    const removeBtn = fixture.nativeElement.querySelector('.remove-button') as HTMLButtonElement;
    removeBtn.click();
    fixture.detectChanges();

    const removeReq = httpMock.expectOne('/api/collections/5/tools/pixelcraft');
    expect(removeReq.request.method).toBe('DELETE');
    removeReq.flush(null, { status: 204, statusText: 'No Content' });
    await Promise.resolve();
    await Promise.resolve();
    await fixture.whenStable();
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('No tools in this collection yet');
  });

  it('shows not-found state when collection returns 404', async () => {
    const fixture = TestBed.createComponent(CollectionDetails);
    fixture.detectChanges();

    httpMock.expectOne('/api/collections').flush([]);
    httpMock.expectOne('/api/collections/5').flush('Not found', { status: 404, statusText: 'Not Found' });
    await Promise.resolve();
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Collection not found');
  });
});
