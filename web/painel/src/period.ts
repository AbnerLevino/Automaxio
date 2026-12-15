import { format, subDays } from 'date-fns';
import { useSearchParams } from 'react-router';
import type { PeriodFilter } from './api/hooks';

/** Os recortes de período oferecidos no topo. "tudo" = sem datas. */
export const presets = [
  { value: '7', label: '7 dias' },
  { value: '14', label: '14 dias' },
  { value: '30', label: '30 dias' },
  { value: 'tudo', label: 'Tudo' },
] as const;

const day = (date: Date) => format(date, 'yyyy-MM-dd');

/**
 * O período e o real/demonstração, guardados na barra de endereço (de, ate, demo): valem para todas as telas e um link
 * leva o mesmo recorte a quem o receber. Sem datas = tudo.
 */
export function usePeriod() {
  const [params, setParams] = useSearchParams();
  const de = params.get('de') ?? undefined;
  const ate = params.get('ate') ?? undefined;
  const demoParam = params.get('demo');
  const demo = demoParam === null ? undefined : demoParam === 'true';
  const period: PeriodFilter = { de, ate, demo };

  const today = day(new Date());
  const preset = !de && !ate
    ? 'tudo'
    : ate === today && de && presets.some((p) => p.value !== 'tudo' && day(subDays(new Date(), Number(p.value) - 1)) === de)
      ? String(Math.round((new Date(`${today}T12:00:00`).getTime() - new Date(`${de}T12:00:00`).getTime()) / 86_400_000) + 1)
      : 'custom';

  const change = (changes: Record<string, string | undefined>) =>
    setParams((current) => {
      const next = new URLSearchParams(current);
      for (const [k, v] of Object.entries(changes)) {
        if (v === undefined) next.delete(k);
        else next.set(k, v);
      }
      next.delete('pagina');
      return next;
    });

  return {
    period,
    preset,
    setPreset: (value: string) =>
      change(value === 'tudo' ? { de: undefined, ate: undefined } : { de: day(subDays(new Date(), Number(value) - 1)), ate: today }),
    setDemo: (value: string) => change({ demo: value === 'todos' ? undefined : value }),
    /** Um endereço dentro do painel que leva junto o período e o real/demonstração (mais os filtros de `extra`). */
    withPeriod: (path: string, extra: string | Record<string, string> = {}) => {
      const next = new URLSearchParams(typeof extra === 'string' ? extra : extra);
      if (de) next.set('de', de);
      if (ate) next.set('ate', ate);
      if (demoParam !== null) next.set('demo', demoParam);
      const query = next.toString();
      return query ? `${path}?${query}` : path;
    },
  };
}
