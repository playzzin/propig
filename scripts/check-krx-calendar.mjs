#!/usr/bin/env node
// KRX closure list upkeep for the 관심 종목 widget (android/.../widget/KrxCalendar.kt, Q13).
//
//   --self-test           fixed-date checks of the rules below and of the parsed file. Never depends on today, so it
//                         is safe on every PR (habit-store-build.yml).
//   --schedule [--today]  the reminder (krx-calendar-reminder.yml, late June and December): fails when this year is
//                         missing or unconfirmed, when next year is missing, or in December when next year is unconfirmed.
//   --release [--today]   the release gate (manual habit-store build on main, checklist A8/A9/A10): fails unless this
//                         year is listed and confirmed.
// "Today" is the Seoul date unless --today YYYY-MM-DD is given. No network, no secrets.
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import path from 'node:path';

const FILE = path.join(path.dirname(fileURLToPath(import.meta.url)), '..',
  'android/app/src/main/java/com/propig/app/widget/KrxCalendar.kt');

/** Years with their dates, and the confirmed years, from the Kotlin source. */
export function parseCalendar(source) {
  const years = new Map();
  const block = /^\s*(\d{4}) to setOf\(([\s\S]*?)\n\s*\),/gm;
  for (const match of source.matchAll(block)) {
    years.set(Number(match[1]), [...match[2].matchAll(/"(\d{4}-\d{2}-\d{2})"/g)].map((m) => m[1]));
  }
  const confirmed = source.match(/^\s*val CONFIRMED: Set<Int> = setOf\(([^)]*)\)/m);
  if (!confirmed) throw new Error('KrxCalendar.kt: CONFIRMED not found');
  return { years, confirmed: new Set(confirmed[1].split(',').map((v) => v.trim()).filter(Boolean).map(Number)) };
}

/** What is wrong for [mode] on [today] (`YYYY-MM-DD`); empty when fine. */
export function problems(calendar, today, mode) {
  const year = Number(today.slice(0, 4));
  const month = Number(today.slice(5, 7));
  const out = [];
  if (!calendar.years.has(year)) out.push(`${year} is not listed: add it from the KRX annual closure notice`);
  else if (!calendar.confirmed.has(year)) out.push(`${year} is provisional: compare it with the KRX annual notice and add it to CONFIRMED`);
  if (mode === 'schedule') {
    if (!calendar.years.has(year + 1)) out.push(`${year + 1} is not listed: add it from the ${year + 1} 월력요항 (provisional)`);
    else if (month === 12 && !calendar.confirmed.has(year + 1)) {
      out.push(`${year + 1} is provisional: compare it with the KRX annual notice (published in December) and add it to CONFIRMED`);
    }
  }
  return out;
}

function seoulToday() {
  return new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Seoul', year: 'numeric', month: '2-digit', day: '2-digit' }).format(new Date());
}

function weekday(date) {
  return new Date(date + 'T00:00:00Z').getUTCDay();
}

function selfTest(calendar) {
  const failures = [];
  const expect = (label, actual, wanted) => {
    if (JSON.stringify(actual) !== JSON.stringify(wanted)) failures.push(`${label}: got ${JSON.stringify(actual)}, want ${JSON.stringify(wanted)}`);
  };
  // The rules, on a fixed calendar so the result never changes with today's date.
  const fixed = { years: new Map([[2026, ['2026-12-31']], [2027, ['2027-12-31']]]), confirmed: new Set([2026]) };
  expect('2026-06-25 schedule', problems(fixed, '2026-06-25', 'schedule').length, 0);
  expect('2026-12-15 schedule (2027 provisional)', problems(fixed, '2026-12-15', 'schedule').length, 1);
  expect('2026-12-15 release', problems(fixed, '2026-12-15', 'release').length, 0);
  expect('2027-01-02 release (2027 provisional)', problems(fixed, '2027-01-02', 'release').length, 1);
  expect('2027-06-25 schedule (2027 provisional, 2028 missing)', problems(fixed, '2027-06-25', 'schedule').length, 2);
  const done = { years: fixed.years, confirmed: new Set([2026, 2027]) };
  expect('2027-01-02 release (2027 confirmed)', problems(done, '2027-01-02', 'release').length, 0);
  expect('2027-06-25 schedule (2028 missing)', problems(done, '2027-06-25', 'schedule').length, 1);
  expect('2025-12-01 release (not listed)', problems(done, '2025-12-01', 'release').length, 1);
  // The parsed file: the same shapes the widget reads.
  expect('years parsed', calendar.years.size > 0, true);
  for (const [year, dates] of calendar.years) {
    for (const date of dates) {
      if (!date.startsWith(`${year}-`)) failures.push(`${date} is listed under ${year}`);
      if ([0, 6].includes(weekday(date))) failures.push(`${date} is a weekend day`);
    }
    if (new Set(dates).size !== dates.length) failures.push(`${year} has a duplicate date`);
  }
  for (const year of calendar.confirmed) if (!calendar.years.has(year)) failures.push(`CONFIRMED ${year} is not listed`);
  return failures;
}

function main(argv) {
  const calendar = parseCalendar(readFileSync(FILE, 'utf8'));
  const at = argv.indexOf('--today');
  const today = at >= 0 ? argv[at + 1] : seoulToday();
  if (!/^\d{4}-\d{2}-\d{2}$/.test(today ?? '')) throw new Error('--today must be YYYY-MM-DD');
  const mode = argv.includes('--self-test') ? 'self-test' : argv.includes('--release') ? 'release' : argv.includes('--schedule') ? 'schedule' : null;
  if (!mode) throw new Error('Usage: check-krx-calendar.mjs --self-test | --schedule | --release [--today YYYY-MM-DD]');
  const listed = [...calendar.years.keys()].map((y) => `${y}${calendar.confirmed.has(y) ? '' : ' (provisional)'}`).join(', ');
  const found = mode === 'self-test' ? selfTest(calendar) : problems(calendar, today, mode);
  if (found.length) {
    for (const line of found) console.error(`::error file=android/app/src/main/java/com/propig/app/widget/KrxCalendar.kt::${line}`);
    console.error(`KrxCalendar ${mode} failed (${mode === 'self-test' ? 'fixed dates' : today}); listed: ${listed}`);
    process.exitCode = 1;
    return;
  }
  console.log(`KrxCalendar ${mode} ok (${mode === 'self-test' ? 'fixed dates' : today}); listed: ${listed}`);
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  try {
    main(process.argv.slice(2));
  } catch (error) {
    console.error(error.message);
    process.exitCode = 2;
  }
}
