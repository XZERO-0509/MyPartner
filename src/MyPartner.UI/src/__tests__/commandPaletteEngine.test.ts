import { describe, expect, it } from 'vitest';
import { evaluateQuickConversion, filterCommandItems } from '../utils/commandPaletteEngine';

describe('commandPaletteEngine', () => {
  it('evaluates unit, currency, and world-clock timezone expressions', () => {
    const kmToMi = evaluateQuickConversion('10 km to mi');
    expect(kmToMi).toMatchObject({
      kind: 'unit',
      inputLabel: '10 km',
      outputLabel: '6.2137 mi',
    });

    const cToF = evaluateQuickConversion('32 c in f');
    expect(cToF).toMatchObject({
      kind: 'unit',
      inputLabel: '32 °C',
      outputLabel: '89.6 °F',
    });

    const dataConv = evaluateQuickConversion('2 gb -> mb');
    expect(dataConv).toMatchObject({
      kind: 'unit',
      outputLabel: '2,048 MB',
    });

    const curConv = evaluateQuickConversion('100 usd to idr');
    expect(curConv?.kind).toBe('currency');
    expect(curConv?.outputLabel).toContain('IDR');

    const fixedNow = new Date('2026-12-18T03:00:00Z');
    const tzConv = evaluateQuickConversion('time tokyo', fixedNow);
    expect(tzConv).toMatchObject({
      kind: 'timezone',
      inputLabel: 'Tokyo',
    });
    expect(tzConv?.outputLabel).toContain('12:00:00');
  });

  it('ranks prefix matches before substring and keyword matches', () => {
    const items = [
      { id: '1', title: 'Toggle Dark Mode', subtitle: 'Windows', keywords: 'appearance' },
      { id: '2', title: 'Lock PC', subtitle: 'Security', keywords: 'dark lock' },
      { id: '3', title: 'Dark Notes Review', subtitle: 'Notes' },
    ];
    const matched = filterCommandItems(items, 'dark');
    expect(matched.map((i) => i.id)).toEqual(['3', '1', '2']);
  });
});
