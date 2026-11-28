import '@angular/compiler';
import { describe, it, expect, beforeEach, afterEach } from 'vitest';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { VoyageService } from './voyage.service';

describe('VoyageService', () => {
  let service: VoyageService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), VoyageService]
    });
    service = TestBed.inject(VoyageService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('calls my-policy and available policy departments endpoints', () => {
    service.getMyPolicy().subscribe();
    const r1 = httpMock.expectOne((req) => req.url.endsWith('/policies/my-policy'));
    expect(r1.request.method).toBe('GET');
    r1.flush({ id: '1' });

    service.getAvailablePolicyDepartments().subscribe();
    const r2 = httpMock.expectOne((req) => req.url.endsWith('/policies/departments'));
    expect(r2.request.method).toBe('GET');
    r2.flush(['IT']);
  });

  it('calls expense review and my-expenses endpoints with query params', () => {
    service.getPendingExpenses('Meals', true, 'Reimbursed').subscribe();
    const r1 = httpMock.expectOne((req) => req.url.endsWith('/expenses/pending'));
    expect(r1.request.params.get('category')).toBe('Meals');
    expect(r1.request.params.get('highPriorityOnly')).toBe('true');
    expect(r1.request.params.get('status')).toBe('Reimbursed');
    r1.flush({ totalPendingAmount: 0, pendingClaims: [] });

    service.getMyExpenses().subscribe();
    const r2 = httpMock.expectOne((req) => req.url.endsWith('/expenses/my-expenses'));
    expect(r2.request.method).toBe('GET');
    r2.flush([]);
  });

  it('calls createRequest, addSegment, addStay, submitExpense, and closeRequest', () => {
    service.createRequest({ destination: 'Pune', isInternational: false }).subscribe();
    const r1 = httpMock.expectOne((req) => req.url.endsWith('/travelrequests'));
    expect(r1.request.method).toBe('POST');
    r1.flush({ id: 'req-1' });

    service.addSegment('req-1', { mode: 'Flight' }).subscribe();
    const r2 = httpMock.expectOne((req) => req.url.endsWith('/travelrequests/req-1/segments'));
    expect(r2.request.method).toBe('POST');
    r2.flush({});

    service.addStay('req-1', { hotelName: 'Taj' }).subscribe();
    const r3 = httpMock.expectOne((req) => req.url.endsWith('/travelrequests/req-1/stays'));
    expect(r3.request.method).toBe('POST');
    r3.flush({});

    service.submitExpense({ requestId: 'req-1', category: 'Meals', amount: 500 }).subscribe();
    const r4 = httpMock.expectOne((req) => req.url.endsWith('/expenses'));
    expect(r4.request.method).toBe('POST');
    r4.flush({});

    service.closeRequest('req-1').subscribe();
    const r5 = httpMock.expectOne((req) => req.url.endsWith('/travelrequests/req-1/close'));
    expect(r5.request.method).toBe('POST');
    r5.flush({});
  });

  it('should call employee credential resend, batch CSV upload, and template download endpoints', () => {
    service.resendEmployeeCredentials('emp-1').subscribe((res) => {
      expect(res.id).toBe('emp-1');
    });
    const r1 = httpMock.expectOne((req) => req.url.endsWith('/employees/emp-1/resend-credentials'));
    expect(r1.request.method).toBe('POST');
    r1.flush({ id: 'emp-1', name: 'Rohan', email: 'rohan@voyagehub.in', role: 'Employee', createdAt: '2026-01-01' });

    const csvFile = new File(['Name,Email,Role\nA,a@voyagehub.in,Employee'], 'employees.csv', { type: 'text/csv' });
    service.batchUploadEmployees(csvFile).subscribe((res) => {
      expect(res.successCount).toBe(1);
    });
    const r2 = httpMock.expectOne((req) => req.url.endsWith('/employees/batch-upload'));
    expect(r2.request.method).toBe('POST');
    expect(r2.request.body instanceof FormData).toBe(true);
    r2.flush({ totalRows: 1, successCount: 1, failureCount: 0, errors: [] });

    service.downloadEmployeeCsvTemplate().subscribe((blob) => {
      expect(blob.size).toBeGreaterThan(0);
    });
    const r3 = httpMock.expectOne((req) => req.url.endsWith('/employees/csv-template'));
    expect(r3.request.method).toBe('GET');
    expect(r3.request.responseType).toBe('blob');
    r3.flush(new Blob(['Name,Email,Role\n'], { type: 'text/csv' }));
  });
});
