import { format, formatDistanceToNow } from 'date-fns';
import { ptBR } from 'date-fns/locale';

export const relative = (iso: string) => formatDistanceToNow(new Date(iso), { addSuffix: true, locale: ptBR });

export const dateTime = (iso: string) => format(new Date(iso), "dd/MM/yyyy 'às' HH:mm", { locale: ptBR });

export const time = (iso: string) => format(new Date(iso), 'HH:mm:ss');

export const shortDay = (isoDate: string) => format(new Date(`${isoDate}T12:00:00`), 'dd/MM');

/** "1min 48s", a partir de duas datas. */
export function duration(fromIso: string, toIso: string): string {
  const seconds = Math.max(0, Math.round((new Date(toIso).getTime() - new Date(fromIso).getTime()) / 1000));
  const m = Math.floor(seconds / 60);
  const s = seconds % 60;
  return m > 0 ? `${m}min ${s}s` : `${s}s`;
}

/** "45s" ou "2min 05s", para tempos de passos e de respostas. */
export function seconds(value: number): string {
  const total = Math.round(value);
  if (total < 60) return `${total}s`;
  return `${Math.floor(total / 60)}min ${String(total % 60).padStart(2, '0')}s`;
}
