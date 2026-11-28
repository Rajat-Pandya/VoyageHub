import { signal } from '@angular/core';
import { createPagination } from './pagination';

describe('createPagination', () => {
  it('computes pages, slices items, and navigates bounds safely', () => {
    const items = signal(Array.from({ length: 25 }, (_, i) => i + 1));
    const pager = createPagination(items, 10);

    expect(pager.totalItems()).toBe(25);
    expect(pager.totalPages()).toBe(3);
    expect(pager.pageNumbers()).toEqual([1, 2, 3]);
    expect(pager.pagedItems()).toEqual([1, 2, 3, 4, 5, 6, 7, 8, 9, 10]);
    expect(pager.startIndex()).toBe(1);
    expect(pager.endIndex()).toBe(10);

    pager.prevPage();
    expect(pager.currentPage()).toBe(1);

    pager.nextPage();
    expect(pager.currentPage()).toBe(2);
    expect(pager.startIndex()).toBe(11);
    expect(pager.endIndex()).toBe(20);

    pager.goToPage(3);
    expect(pager.pagedItems()).toEqual([21, 22, 23, 24, 25]);
    expect(pager.endIndex()).toBe(25);

    pager.nextPage();
    expect(pager.currentPage()).toBe(3);

    pager.goToPage(99);
    expect(pager.currentPage()).toBe(3);

    pager.prevPage();
    expect(pager.currentPage()).toBe(2);

    pager.reset();
    expect(pager.currentPage()).toBe(1);

    items.set([]);
    expect(pager.totalPages()).toBe(1);
    expect(pager.startIndex()).toBe(0);
    expect(pager.endIndex()).toBe(0);
  });
});
