import { provideHttpClient } from '@angular/common/http';
import { HttpErrorResponse } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { API_BASE_URL } from '../config/api.config';
import type { Category } from '../models/category';
import { CategoryService } from './category.service';

describe('CategoryService', () => {
  let service: CategoryService;
  let httpTestingController: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
      ],
    });

    service = TestBed.inject(CategoryService);
    httpTestingController = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpTestingController.verify();
  });

  it('requests categories from the centralized API endpoint', () => {
    let result: Category[] | undefined;

    service.getCategories().subscribe((categories) => {
      result = categories;
    });

    const request = httpTestingController.expectOne(`${API_BASE_URL}/categories`);
    expect(request.request.method).toBe('GET');
    request.flush([]);
    expect(result).toEqual([]);
  });

  it('returns the category data from the API', () => {
    const categories: Category[] = [
      { id: 3, name: 'Coding', slug: 'coding', description: null },
      { id: 8, name: 'Writing', slug: 'writing', description: 'Writing assistants' },
    ];
    let result: Category[] | undefined;

    service.getCategories().subscribe((response) => {
      result = response;
    });

    httpTestingController.expectOne(`${API_BASE_URL}/categories`).flush(categories);
    expect(result).toEqual(categories);
  });

  it('propagates HTTP errors to the caller', () => {
    let resultError: HttpErrorResponse | undefined;

    service.getCategories().subscribe({
      error: (error: HttpErrorResponse) => {
        resultError = error;
      },
    });

    httpTestingController.expectOne(`${API_BASE_URL}/categories`).flush(
      { message: 'Unavailable' },
      { status: 503, statusText: 'Service Unavailable' },
    );

    expect(resultError?.status).toBe(503);
  });
});
