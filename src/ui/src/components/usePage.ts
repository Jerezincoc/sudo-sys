import { useCallback, useEffect, useState } from 'react';
import type { Session } from '../api/client';
import type { Page } from '../api/types';
import { errorMessage } from '../lib/errors';

export function usePage<T>(session: Session, path: string) {
  const [page, setPage] = useState(1);
  const [data, setData] = useState<Page<T> | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [version, setVersion] = useState(0);
  const reload = useCallback(() => setVersion((current) => current + 1), []);

  useEffect(() => {
    let current = true;
    const separator = path.includes('?') ? '&' : '?';
    session.request<Page<T>>('GET', `${path}${separator}page=${page}`).then(
      (result) => {
        if (current) {
          setData(result);
          setError(null);
        }
      },
      (failure) => current && setError(errorMessage(failure)),
    );
    return () => {
      current = false;
    };
  }, [session, path, page, version]);

  return {
    data,
    error,
    reload,
    page,
    setPage,
    pages: data ? Math.max(1, Math.ceil(data.total / data.pageSize)) : 1,
  };
}
