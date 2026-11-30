import '@angular/compiler';
import { describe, it, expect, beforeEach, vi } from 'vitest';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';

import { EmployeeManagement } from './employee-management';
import { VoyageService, EmployeeItem } from '../../services/voyage.service';

describe('EmployeeManagement', () => {
  let component: EmployeeManagement;
  let fixture: ComponentFixture<EmployeeManagement>;

  const mockEmployees: EmployeeItem[] = [
    {
      id: 'emp-1',
      name: 'Rohan Sharma',
      email: 'rohan.sharma@voyagehub.in',
      role: 'Employee',
      departmentName: 'Sales & Business Dev',
      createdAt: '2026-01-01T00:00:00'
    },
    {
      id: 'emp-2',
      name: 'Priya Nair',
      email: 'priya.nair@voyagehub.in',
      role: 'Manager',
      departmentName: 'Engineering',
      createdAt: '2026-01-02T00:00:00'
    },
    {
      id: 'emp-3',
      name: 'Ananya Verma',
      email: 'ananya.verma@voyagehub.in',
      role: 'Admin',
      departmentName: 'Administration',
      createdAt: '2026-01-03T00:00:00'
    }
  ];

  const mockVoyageService = {
    getEmployees: vi.fn().mockReturnValue(of(mockEmployees)),
    createEmployee: vi.fn().mockReturnValue(of({
      id: 'emp-4',
      name: 'Meera Patel',
      email: 'meera.patel@voyagehub.in',
      role: 'Employee',
      temporaryPassword: 'Temp#Create123',
      createdAt: '2026-01-04T00:00:00Z'
    })),
    updateEmployee: vi.fn().mockReturnValue(of({ id: 'emp-1', name: 'Rohan Sharma', email: 'rohan.sharma@voyagehub.in', role: 'Employee', createdAt: '2026-01-01' })),
    deleteEmployee: vi.fn().mockReturnValue(of({ success: true, message: 'Deleted' })),
    resendEmployeeCredentials: vi.fn().mockReturnValue(of({
      id: 'emp-1',
      name: 'Rohan Sharma',
      email: 'rohan.sharma@voyagehub.in',
      role: 'Employee',
      credentialsEmailStatus: 'Sent',
      temporaryPassword: 'Temp#Pass12345',
      createdAt: '2026-01-01T00:00:00Z'
    })),
    batchUploadEmployees: vi.fn().mockReturnValue(of({
      totalRows: 2,
      successCount: 2,
      failureCount: 0,
      errors: []
    })),
    downloadEmployeeCsvTemplate: vi.fn().mockReturnValue(of(new Blob(['Name,Email,Role\n'], { type: 'text/csv' })))
  };

  beforeEach(async () => {
    vi.clearAllMocks();

    await TestBed.configureTestingModule({
      imports: [EmployeeManagement],
      providers: [
        { provide: VoyageService, useValue: mockVoyageService }
      ]
    }).compileComponents();

    fixture = TestBed.createComponent(EmployeeManagement);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('should load employees on init', () => {
    expect(component.employees().length).toBe(3);
    expect(mockVoyageService.getEmployees).toHaveBeenCalledTimes(1);
  });

  describe('departments computed signal', () => {
    it('should extract unique departments and sort alphabetically using localeCompare', () => {
      const depts = component.departments();
      expect(depts).toEqual(['Administration', 'Engineering', 'Sales & Business Dev']);
    });
  });

  describe('managerOptions computed signal', () => {
    it('should return only Manager and Admin users', () => {
      const managers = component.managerOptions();
      expect(managers.length).toBe(2);
      expect(managers.map(m => m.role)).toEqual(['Manager', 'Admin']);
    });

    it('should exclude the current editing user from manager options', () => {
      component.editingId.set('emp-2'); // Priya Nair
      const managers = component.managerOptions();
      expect(managers.length).toBe(1);
      expect(managers[0].id).toBe('emp-3'); // Ananya Verma
    });
  });

  describe('filteredEmployees computed signal', () => {
    it('should filter by search term matching name or email', () => {
      component.searchTerm.set('priya');
      expect(component.filteredEmployees().length).toBe(1);
      expect(component.filteredEmployees()[0].name).toBe('Priya Nair');
    });

    it('should filter by department', () => {
      component.selectedDepartment.set('Engineering');
      expect(component.filteredEmployees().length).toBe(1);
      expect(component.filteredEmployees()[0].departmentName).toBe('Engineering');
    });

    it('should filter by role', () => {
      component.selectedRole.set('Admin');
      expect(component.filteredEmployees().length).toBe(1);
      expect(component.filteredEmployees()[0].role).toBe('Admin');
    });

    it('should return all when filters are set to default All', () => {
      component.searchTerm.set('');
      component.selectedDepartment.set('All');
      component.selectedRole.set('All');
      expect(component.filteredEmployees().length).toBe(3);
    });
  });

  describe('modal interactions', () => {
    it('should open create modal with empty form', () => {
      component.openAddModal();
      expect(component.showAddEditModal()).toBe(true);
      expect(component.isEditMode()).toBe(false);
      expect(component.employeeForm.name).toBe('');
    });

    it('should open edit modal populated with selected employee data', () => {
      component.openEditModal(mockEmployees[0]);
      expect(component.showAddEditModal()).toBe(true);
      expect(component.isEditMode()).toBe(true);
      expect(component.editingId()).toBe('emp-1');
      expect(component.employeeForm.name).toBe('Rohan Sharma');
      expect(component.employeeForm.email).toBe('rohan.sharma@voyagehub.in');
    });

    it('should show one-time temporary password modal on resendCredentials', () => {
      component.resendCredentials(mockEmployees[0]);
      expect(mockVoyageService.resendEmployeeCredentials).toHaveBeenCalledWith('emp-1');
      expect(component.oneTimeCredentials()?.tempPassword).toBe('Temp#Pass12345');
      component.closeOneTimeModal();
      expect(component.oneTimeCredentials()).toBeNull();
    });

    it('should create employee and display one-time temporary password modal', () => {
      component.openAddModal();
      component.employeeForm.name = 'Meera Patel';
      component.employeeForm.email = 'meera.patel@voyagehub.in';
      component.employeeForm.role = 'Employee';
      component.saveEmployee();

      expect(mockVoyageService.createEmployee).toHaveBeenCalled();
      expect(component.showAddEditModal()).toBe(false);
      expect(component.oneTimeCredentials()?.tempPassword).toBe('Temp#Create123');
    });

    it('should validate name and email before saving employee', () => {
      component.openAddModal();
      component.employeeForm.name = '  ';
      component.saveEmployee();
      expect(component.toastMessage()).toBe('Please enter the employee full name.');

      component.employeeForm.name = 'Test User';
      component.employeeForm.email = 'invalid-email';
      component.saveEmployee();
      expect(component.toastMessage()).toBe('Please enter a valid corporate email address.');
    });

    it('should handle batch CSV modal, file selection, and uploadBatchCsv', () => {
      component.openBatchModal();
      expect(component.showBatchModal()).toBe(true);

      component.uploadBatchCsv();
      expect(component.toastMessage()).toBe('Please select a CSV file to upload.');

      const csvFile = new File(['Name,Email,Role\nA,a@voyagehub.in,Employee'], 'team.csv', { type: 'text/csv' });
      component.onFileSelected({ target: { files: [csvFile], value: '' } } as unknown as Event);
      expect(component.selectedCsvFile()).toBe(csvFile);

      component.uploadBatchCsv();
      expect(mockVoyageService.batchUploadEmployees).toHaveBeenCalledWith(csvFile);
      expect(component.batchResult()?.successCount).toBe(2);

      component.closeBatchModal();
      expect(component.showBatchModal()).toBe(false);
    });

    it('should handle edit save, delete flow, invalid CSV, and template download', () => {
      component.openEditModal(mockEmployees[0]);
      component.employeeForm.name = 'Rohan Updated';
      component.employeeForm.employeeCode = 'VH-EMP-1042';
      component.employeeForm.phoneNumber = '+91 98201 44521';
      component.employeeForm.homeCity = 'Mumbai (BOM)';
      component.saveEmployee();
      expect(mockVoyageService.updateEmployee).toHaveBeenCalledWith('emp-1', expect.objectContaining({
        name: 'Rohan Updated',
        employeeCode: 'VH-EMP-1042',
        phoneNumber: '+91 98201 44521',
        homeCity: 'Mumbai (BOM)'
      }));
      expect(component.showAddEditModal()).toBe(false);

      component.openDeleteModal(mockEmployees[0]);
      expect(component.showDeleteModal()).toBe(true);
      component.confirmDelete();
      expect(mockVoyageService.deleteEmployee).toHaveBeenCalledWith('emp-1');
      expect(component.showDeleteModal()).toBe(false);

      const badFile = new File(['abc'], 'notes.txt', { type: 'text/plain' });
      const inputMock = { files: [badFile], value: 'notes.txt' };
      component.onFileSelected({ target: inputMock } as unknown as Event);
      expect(component.toastMessage()).toBe('Please select a valid .csv file.');
      expect(inputMock.value).toBe('');

      const createObjUrl = vi.fn().mockReturnValue('blob:mock');
      const revokeObjUrl = vi.fn();
      vi.stubGlobal('URL', { createObjectURL: createObjUrl, revokeObjectURL: revokeObjUrl });
      component.downloadTemplate();
      expect(mockVoyageService.downloadEmployeeCsvTemplate).toHaveBeenCalled();
      vi.unstubAllGlobals();
    });

    it('should handle error branches for load, save, resend, delete, batch upload, and template fallback', () => {
      mockVoyageService.getEmployees.mockReturnValueOnce(throwError(() => new Error('Load err')));
      component.loadEmployees();
      expect(component.isLoading()).toBe(false);
      expect(component.toastMessage()).toBe('Failed to load employee directory.');

      component.openAddModal();
      component.employeeForm.name = 'Fail User';
      component.employeeForm.email = 'fail@voyagehub.in';
      mockVoyageService.createEmployee.mockReturnValueOnce(throwError(() => ({ error: { message: 'Create err' } })));
      component.saveEmployee();
      expect(component.toastMessage()).toBe('Create err');

      component.openEditModal(mockEmployees[0]);
      mockVoyageService.updateEmployee.mockReturnValueOnce(throwError(() => ({ error: { message: 'Update err' } })));
      component.saveEmployee();
      expect(component.toastMessage()).toBe('Update err');

      mockVoyageService.resendEmployeeCredentials.mockReturnValueOnce(throwError(() => ({ error: { message: 'Resend err' } })));
      component.resendCredentials(mockEmployees[0]);
      expect(component.toastMessage()).toBe('Resend err');

      component.openDeleteModal(mockEmployees[0]);
      mockVoyageService.deleteEmployee.mockReturnValueOnce(throwError(() => ({ error: { message: 'Delete err' } })));
      component.confirmDelete();
      expect(component.toastMessage()).toBe('Delete err');
      component.closeDeleteModal();
      expect(component.showDeleteModal()).toBe(false);

      const csvFile = new File(['a'], 'a.csv', { type: 'text/csv' });
      component.selectedCsvFile.set(csvFile);
      mockVoyageService.batchUploadEmployees.mockReturnValueOnce(throwError(() => ({ error: { message: 'Batch err' } })));
      component.uploadBatchCsv();
      expect(component.toastMessage()).toBe('Batch err');

      const createObjUrl = vi.fn().mockReturnValue('blob:fallback');
      vi.stubGlobal('URL', { createObjectURL: createObjUrl, revokeObjectURL: vi.fn() });
      mockVoyageService.downloadEmployeeCsvTemplate.mockReturnValueOnce(throwError(() => new Error('Download err')));
      component.downloadTemplate();
      expect(createObjUrl).toHaveBeenCalled();
      vi.unstubAllGlobals();
    });
  });
});
