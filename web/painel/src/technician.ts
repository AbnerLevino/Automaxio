import { useCallback, useSyncExternalStore } from 'react';

// Enquanto não existe login, o técnico informa o nome uma vez e ele fica guardado neste navegador.
// O servidor registra esse nome em cada ação (assumiu, anotou, encerrou, reabriu).
const KEY = 'automaxion.tecnico';
const listeners = new Set<() => void>();

function read(): string {
  try {
    return localStorage.getItem(KEY) ?? '';
  } catch {
    return '';
  }
}

export function useTechnician(): [string, (name: string) => void] {
  const name = useSyncExternalStore(
    (notify) => {
      listeners.add(notify);
      return () => listeners.delete(notify);
    },
    read,
    () => '',
  );

  const save = useCallback((value: string) => {
    try {
      localStorage.setItem(KEY, value.trim());
    } catch {
      /* navegador sem armazenamento: o nome vale só nesta aba */
    }
    listeners.forEach((l) => l());
  }, []);

  return [name, save];
}
