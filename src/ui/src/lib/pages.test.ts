import { describe, expect, it } from 'vitest';
import { allPages } from './pages';

describe('allPages', () => {
  it('lê até a última página', async () => {
    const all = Array.from({ length: 230 }, (_, index) => index);
    const asked: number[] = [];

    const items = await allPages(async (page) => {
      asked.push(page);
      return { items: all.slice((page - 1) * 100, page * 100), total: all.length, page, pageSize: 100 };
    });

    expect(items).toEqual(all);
    expect(asked).toEqual([1, 2, 3]);
  });

  it('para numa lista vazia', async () => {
    expect(await allPages(async (page) => ({ items: [], total: 0, page, pageSize: 100 }))).toEqual([]);
  });
});
