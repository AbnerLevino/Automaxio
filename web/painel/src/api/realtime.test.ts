import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { arrivalMessage, createBatcher } from './realtime';

describe('createBatcher', () => {
  beforeEach(() => vi.useFakeTimers());
  afterEach(() => vi.useRealTimers());

  it('junta uma rajada numa entrega só, depois do tempo sem novidade', () => {
    const flush = vi.fn();
    const batch = createBatcher<number>(1000, flush);

    batch.add(1);
    vi.advanceTimersByTime(600);
    batch.add(2);
    vi.advanceTimersByTime(600);
    expect(flush).not.toHaveBeenCalled();   // o segundo aviso reiniciou a espera

    vi.advanceTimersByTime(400);
    expect(flush).toHaveBeenCalledTimes(1);
    expect(flush).toHaveBeenCalledWith([1, 2]);
  });

  it('entrega de novo só com o que chegou depois', () => {
    const flush = vi.fn();
    const batch = createBatcher<number>(1000, flush);

    batch.add(1);
    vi.advanceTimersByTime(1000);
    batch.add(2);
    vi.advanceTimersByTime(1000);

    expect(flush).toHaveBeenNthCalledWith(1, [1]);
    expect(flush).toHaveBeenNthCalledWith(2, [2]);
  });

  it('cancelar descarta o que estava esperando', () => {
    const flush = vi.fn();
    const batch = createBatcher<number>(1000, flush);

    batch.add(1);
    batch.cancel();
    vi.advanceTimersByTime(5000);

    expect(flush).not.toHaveBeenCalled();
  });
});

describe('arrivalMessage', () => {
  it('cita o número quando chegou um só', () => {
    expect(arrivalMessage([7])).toBe('O atendimento #7 acabou de chegar.');
  });

  it('conta e dá a faixa quando chegaram vários', () => {
    expect(arrivalMessage([12, 10, 11])).toBe('Chegaram 3 atendimentos novos (do #10 ao #12).');
  });
});
