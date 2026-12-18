export interface QuickConversionResult {
  kind: 'unit' | 'currency' | 'timezone';
  inputLabel: string;
  outputLabel: string;
  copyValue: string;
}

const LENGTH_TO_METERS: Record<string, { factor: number; label: string }> = {
  km: { factor: 1000, label: 'km' },
  kilometer: { factor: 1000, label: 'km' },
  kilometers: { factor: 1000, label: 'km' },
  m: { factor: 1, label: 'm' },
  meter: { factor: 1, label: 'm' },
  meters: { factor: 1, label: 'm' },
  cm: { factor: 0.01, label: 'cm' },
  mm: { factor: 0.001, label: 'mm' },
  mi: { factor: 1609.344, label: 'mi' },
  mile: { factor: 1609.344, label: 'mi' },
  miles: { factor: 1609.344, label: 'mi' },
  ft: { factor: 0.3048, label: 'ft' },
  feet: { factor: 0.3048, label: 'ft' },
  in: { factor: 0.0254, label: 'in' },
  inch: { factor: 0.0254, label: 'in' },
  inches: { factor: 0.0254, label: 'in' },
};

const MASS_TO_GRAMS: Record<string, { factor: number; label: string }> = {
  kg: { factor: 1000, label: 'kg' },
  g: { factor: 1, label: 'g' },
  gram: { factor: 1, label: 'g' },
  grams: { factor: 1, label: 'g' },
  lb: { factor: 453.59237, label: 'lb' },
  lbs: { factor: 453.59237, label: 'lb' },
  oz: { factor: 28.349523125, label: 'oz' },
};

const DATA_TO_MB: Record<string, { factor: number; label: string }> = {
  tb: { factor: 1024 * 1024, label: 'TB' },
  gb: { factor: 1024, label: 'GB' },
  mb: { factor: 1, label: 'MB' },
  kb: { factor: 1 / 1024, label: 'KB' },
};

const TIME_TO_SECONDS: Record<string, { factor: number; label: string }> = {
  d: { factor: 86400, label: 'd' },
  day: { factor: 86400, label: 'd' },
  days: { factor: 86400, label: 'd' },
  h: { factor: 3600, label: 'h' },
  hr: { factor: 3600, label: 'h' },
  hrs: { factor: 3600, label: 'h' },
  hour: { factor: 3600, label: 'h' },
  hours: { factor: 3600, label: 'h' },
  min: { factor: 60, label: 'min' },
  mins: { factor: 60, label: 'min' },
  minute: { factor: 60, label: 'min' },
  minutes: { factor: 60, label: 'min' },
  s: { factor: 1, label: 's' },
  sec: { factor: 1, label: 's' },
  secs: { factor: 1, label: 's' },
  second: { factor: 1, label: 's' },
  seconds: { factor: 1, label: 's' },
};

const TEMP_MAP: Record<string, 'c' | 'f' | 'k'> = {
  c: 'c',
  celsius: 'c',
  f: 'f',
  fahrenheit: 'f',
  k: 'k',
  kelvin: 'k',
};

// Approximate USD reference rates for offline instant conversions.
const CURRENCY_PER_USD: Record<string, number> = {
  USD: 1,
  IDR: 16200,
  JPY: 154,
  EUR: 0.92,
  GBP: 0.79,
  SGD: 1.34,
  KRW: 1385,
  AUD: 1.53,
  MYR: 4.45,
};

const CITY_TIMEZONES: ReadonlyArray<{ aliases: string[]; city: string; zone: string }> = [
  { aliases: ['tokyo', 'jp', 'japan', 'jst'], city: 'Tokyo', zone: 'Asia/Tokyo' },
  { aliases: ['jakarta', 'wib', 'indonesia', 'id'], city: 'Jakarta', zone: 'Asia/Jakarta' },
  { aliases: ['seoul', 'korea', 'kr', 'kst'], city: 'Seoul', zone: 'Asia/Seoul' },
  { aliases: ['singapore', 'sg', 'sgt'], city: 'Singapore', zone: 'Asia/Singapore' },
  { aliases: ['london', 'uk', 'gmt', 'bst'], city: 'London', zone: 'Europe/London' },
  { aliases: ['paris', 'berlin', 'cet'], city: 'Paris', zone: 'Europe/Paris' },
  { aliases: ['new york', 'nyc', 'est', 'edt'], city: 'New York', zone: 'America/New_York' },
  { aliases: ['los angeles', 'la', 'pst', 'pdt'], city: 'Los Angeles', zone: 'America/Los_Angeles' },
  { aliases: ['sydney', 'australia', 'aest'], city: 'Sydney', zone: 'Australia/Sydney' },
  { aliases: ['utc'], city: 'UTC', zone: 'UTC' },
];

function formatNumberCompact(value: number, fractionDigits = 4): string {
  if (!Number.isFinite(value)) {
    return '0';
  }
  if (Math.abs(value) >= 1000) {
    return value.toLocaleString('en-US', { maximumFractionDigits: 2 });
  }
  return Number(value.toFixed(fractionDigits)).toString();
}

function convertLinear(
  value: number,
  fromRaw: string,
  toRaw: string,
  table: Record<string, { factor: number; label: string }>,
): QuickConversionResult | null {
  const fromDef = table[fromRaw];
  const toDef = table[toRaw];
  if (!fromDef || !toDef) {
    return null;
  }
  const result = (value * fromDef.factor) / toDef.factor;
  const formatted = formatNumberCompact(result);
  return {
    kind: 'unit',
    inputLabel: `${formatNumberCompact(value)} ${fromDef.label}`,
    outputLabel: `${formatted} ${toDef.label}`,
    copyValue: formatted,
  };
}

function convertTemperature(value: number, fromRaw: string, toRaw: string): QuickConversionResult | null {
  const from = TEMP_MAP[fromRaw];
  const to = TEMP_MAP[toRaw];
  if (!from || !to) {
    return null;
  }

  let celsius = value;
  if (from === 'f') {
    celsius = ((value - 32) * 5) / 9;
  } else if (from === 'k') {
    celsius = value - 273.15;
  }

  let out = celsius;
  if (to === 'f') {
    out = (celsius * 9) / 5 + 32;
  } else if (to === 'k') {
    out = celsius + 273.15;
  }

  const label = (unit: 'c' | 'f' | 'k') => (unit === 'c' ? '°C' : unit === 'f' ? '°F' : 'K');
  const formatted = formatNumberCompact(out, 2);
  return {
    kind: 'unit',
    inputLabel: `${formatNumberCompact(value, 2)} ${label(from)}`,
    outputLabel: `${formatted} ${label(to)}`,
    copyValue: formatted,
  };
}

export function evaluateQuickConversion(rawQuery: string, now: Date = new Date()): QuickConversionResult | null {
  const trimmed = rawQuery.trim();
  if (!trimmed) {
    return null;
  }

  // Timezone lookup: "time in tokyo", "time jakarta", "jam london"
  const tzMatch = /^(?:time|jam)(?:\s+in)?\s+([a-z\s]{2,24})$/i.exec(trimmed);
  if (tzMatch) {
    const queryCity = tzMatch[1]!.trim().toLowerCase();
    const matchedZone = CITY_TIMEZONES.find(
      (z) => z.city.toLowerCase() === queryCity || z.aliases.some((a) => a === queryCity),
    );
    if (matchedZone) {
      const timeStr = new Intl.DateTimeFormat('en-GB', {
        timeZone: matchedZone.zone,
        hour: '2-digit',
        minute: '2-digit',
        second: '2-digit',
        hour12: false,
      }).format(now);
      const dayStr = new Intl.DateTimeFormat('en-US', {
        timeZone: matchedZone.zone,
        weekday: 'short',
        month: 'short',
        day: 'numeric',
      }).format(now);
      return {
        kind: 'timezone',
        inputLabel: matchedZone.city,
        outputLabel: `${timeStr} · ${dayStr}`,
        copyValue: `${matchedZone.city}: ${timeStr}`,
      };
    }
  }

  // Unit & Currency expressions: "100 usd to idr", "5 km in mi", "32 c -> f"
  const convMatch = /^(-?\d+(?:[.,]\d+)?)\s*([a-z°]+)\s*(?:to|in|ke|->|=)\s*([a-z°]+)$/i.exec(trimmed);
  if (!convMatch) {
    return null;
  }

  const numericValue = Number.parseFloat(convMatch[1]!.replace(',', '.'));
  if (!Number.isFinite(numericValue)) {
    return null;
  }

  const fromUnit = convMatch[2]!.replace('°', '').toLowerCase();
  const toUnit = convMatch[3]!.replace('°', '').toLowerCase();

  const fromCur = fromUnit.toUpperCase();
  const toCur = toUnit.toUpperCase();
  if (CURRENCY_PER_USD[fromCur] && CURRENCY_PER_USD[toCur]) {
    const usd = numericValue / CURRENCY_PER_USD[fromCur]!;
    const out = usd * CURRENCY_PER_USD[toCur]!;
    const formatted =
      toCur === 'IDR' || toCur === 'KRW' || toCur === 'JPY'
        ? Math.round(out).toLocaleString('en-US')
        : out.toLocaleString('en-US', { maximumFractionDigits: 2 });
    return {
      kind: 'currency',
      inputLabel: `${formatNumberCompact(numericValue, 2)} ${fromCur}`,
      outputLabel: `≈ ${formatted} ${toCur}`,
      copyValue: `${formatted} ${toCur}`,
    };
  }

  return (
    convertLinear(numericValue, fromUnit, toUnit, LENGTH_TO_METERS) ??
    convertLinear(numericValue, fromUnit, toUnit, MASS_TO_GRAMS) ??
    convertLinear(numericValue, fromUnit, toUnit, DATA_TO_MB) ??
    convertLinear(numericValue, fromUnit, toUnit, TIME_TO_SECONDS) ??
    convertTemperature(numericValue, fromUnit, toUnit)
  );
}

export interface SearchableCommandItem {
  id: string;
  title: string;
  subtitle?: string;
  keywords?: string;
}

export function filterCommandItems<T extends SearchableCommandItem>(
  items: readonly T[],
  rawQuery: string,
): T[] {
  const q = rawQuery.trim().toLowerCase();
  if (!q) {
    return [...items];
  }

  const scored: Array<{ item: T; score: number }> = [];
  for (const item of items) {
    const title = item.title.toLowerCase();
    const subtitle = (item.subtitle ?? '').toLowerCase();
    const keywords = (item.keywords ?? '').toLowerCase();

    let score = 0;
    if (title.startsWith(q)) {
      score = 100;
    } else if (title.includes(q)) {
      score = 75;
    } else if (subtitle.includes(q)) {
      score = 50;
    } else if (keywords.includes(q)) {
      score = 35;
    }

    if (score > 0) {
      scored.push({ item, score });
    }
  }

  scored.sort((a, b) => b.score - a.score);
  return scored.map((entry) => entry.item);
}
