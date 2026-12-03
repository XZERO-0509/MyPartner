import { readFileSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { describe, expect, it } from 'vitest';
import {
  evaluateFloatExpression,
  evaluateProgrammerExpression,
  formatProgrammerRepresentations,
  isDigitAllowedForRadix,
  parseSingleProgrammerValue,
} from '../utils/calculatorEngine';

describe('calculatorEngine', () => {
  describe('Standard & Scientific evaluation', () => {
    it('evaluates arithmetic expressions with operator precedence and parentheses', () => {
      const res = evaluateFloatExpression('2 + 3 * (4 - 1)');
      expect(res.ok).toBe(true);
      if (res.ok) {
        expect(res.formatted).toBe('11');
      }
    });

    it('eliminates IEEE-754 floating point dust like 0.1 + 0.2', () => {
      const res = evaluateFloatExpression('0.1 + 0.2');
      expect(res.ok).toBe(true);
      if (res.ok) {
        expect(res.formatted).toBe('0.3');
      }
    });

    it('supports DEG and RAD modes, trig functions, powers, factorial, constants, and implicit multiplication', () => {
      const degSin = evaluateFloatExpression('sin(90)', 'deg');
      expect(degSin.ok && degSin.formatted).toBe('1');

      const degCos = evaluateFloatExpression('cos(90)', 'deg');
      expect(degCos.ok && degCos.formatted).toBe('0');

      const radSin = evaluateFloatExpression('sin(pi / 2)', 'rad');
      expect(radSin.ok && radSin.formatted).toBe('1');

      const fact = evaluateFloatExpression('5! + sqrt(16) + log(100) + 2π');
      expect(fact.ok).toBe(true);
      if (fact.ok) {
        expect(fact.value).toBeCloseTo(120 + 4 + 2 + 2 * Math.PI, 8);
      }

      const rightAssocPower = evaluateFloatExpression('2^3^2');
      expect(rightAssocPower.ok && rightAssocPower.formatted).toBe('512');
    });

    it('returns explicit error codes for division by zero, invalid syntax, and factorial overflow', () => {
      expect(evaluateFloatExpression('10 / 0')).toEqual({ ok: false, errorCode: 'DIV_ZERO' });
      expect(evaluateFloatExpression('10 / (2 - 2)')).toEqual({ ok: false, errorCode: 'DIV_ZERO' });
      expect(evaluateFloatExpression('sqrt(-1)')).toEqual({ ok: false, errorCode: 'INVALID' });
      expect(evaluateFloatExpression('200!')).toEqual({ ok: false, errorCode: 'OVERFLOW' });
      expect(evaluateFloatExpression('(2 + 3')).toEqual({ ok: false, errorCode: 'INVALID' });
    });
  });

  describe('Programmer (HEX / DEC / OCT / BIN) evaluation', () => {
    it('formats live HEX, DEC, OCT, and BIN representations with signed bit-width wrapping', () => {
      const reps8 = formatProgrammerRepresentations(255n, 8);
      expect(reps8.rawHex).toBe('FF');
      expect(reps8.rawDec).toBe('-1');
      expect(reps8.rawOct).toBe('377');
      expect(reps8.bin).toBe('1111 1111');

      const reps32 = formatProgrammerRepresentations(255n, 32);
      expect(reps32.rawDec).toBe('255');
    });

    it('evaluates bitwise AND, OR, XOR, NOT, shifts, MOD, and hex arithmetic', () => {
      const andRes = evaluateProgrammerExpression('FF AND 0F', 16, 64);
      expect(andRes.ok && andRes.representations.rawHex).toBe('F');
      expect(andRes.ok && andRes.representations.rawDec).toBe('15');
      expect(andRes.ok && andRes.representations.bin).toBe('1111');

      const shiftRes = evaluateProgrammerExpression('1010 << 10', 2, 16);
      expect(shiftRes.ok && shiftRes.representations.rawDec).toBe('40');
      expect(shiftRes.ok && shiftRes.representations.rawHex).toBe('28');

      const notByte = evaluateProgrammerExpression('NOT 0', 16, 8);
      expect(notByte.ok && notByte.representations.rawHex).toBe('FF');
      expect(notByte.ok && notByte.representations.rawDec).toBe('-1');

      const modRes = evaluateProgrammerExpression('17 MOD 5', 10, 64);
      expect(modRes.ok && modRes.representations.rawDec).toBe('2');
    });

    it('gates digits strictly by active radix and converts single values across bases', () => {
      expect(isDigitAllowedForRadix('1', 2)).toBe(true);
      expect(isDigitAllowedForRadix('2', 2)).toBe(false);
      expect(isDigitAllowedForRadix('7', 8)).toBe(true);
      expect(isDigitAllowedForRadix('8', 8)).toBe(false);
      expect(isDigitAllowedForRadix('F', 16)).toBe(true);

      expect(evaluateProgrammerExpression('102', 2, 64)).toEqual({
        ok: false,
        errorCode: 'INVALID',
      });
      expect(evaluateProgrammerExpression('78', 8, 64)).toEqual({
        ok: false,
        errorCode: 'INVALID',
      });
      expect(evaluateProgrammerExpression('10 / 0', 10, 64)).toEqual({
        ok: false,
        errorCode: 'DIV_ZERO',
      });

      expect(parseSingleProgrammerValue('377', 8, 64)).toBe(255n);
      expect(parseSingleProgrammerValue('1111 1111', 2, 64)).toBe(255n);
    });
  });

  describe('security', () => {
    it('contains zero eval, new Function, or HTML injection sinks in calculator files', () => {
      const currentDir = dirname(fileURLToPath(import.meta.url));
      const engineSource = readFileSync(resolve(currentDir, '../utils/calculatorEngine.ts'), 'utf8');
      const panelSource = readFileSync(
        resolve(currentDir, '../components/CalculatorPanel.tsx'),
        'utf8',
      );
      for (const src of [engineSource, panelSource]) {
        expect(src).not.toContain('eval(');
        expect(src).not.toContain('new Function');
        expect(src).not.toContain('dangerouslySetInnerHTML');
      }
    });
  });
});
