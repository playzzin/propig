'use client';

import { useState, type FormEvent } from 'react';
import { Layers, Lock, Palette, X } from 'lucide-react';
import manifest from '@/styles/geuttun/manifest.json';
import {
  ANDROID_WIDGET_ITEM_LABELS,
  WIDGET_OPACITY_RANGE,
  androidWidgetItems,
  canRequestWidgetTheme,
  type ChangeRequestRecord,
  type WidgetChanges,
} from '@/lib/geuttunChangeRequests';
import type { DeviceRecord, DeviceWidgetRecord } from '@/lib/geuttunDevices';
import {
  GEUTTUN_THEME_IDS,
  accentsForTheme,
  resolveGeuttunTheme,
  type GeuttunThemeChoice,
  type GeuttunThemeId,
} from '@/lib/geuttunTheme';
import { overrideAfterChange } from '@/lib/geuttunControl';
import { RequestStatus, isOpen, sendWidgetRequest, submitErrorText } from '../../controlUi';
import { widgetLabels } from '../deviceUi';
import { WidgetIcon } from './widgetUi';
import { windowsParts } from './windowsParts';
import styles from '../../Control.module.css';

export const themeLabels = Object.fromEntries(manifest.themes.map(theme => [theme.id, theme.label])) as Record<GeuttunThemeId, string>;
export const accentLabels = Object.fromEntries(Object.entries(manifest.accents).map(([id, accent]) => [id, accent.label])) as Record<string, string>;

const ITEM = /^[a-z0-9][a-z0-9._-]{0,63}$/;

type Field = 'opacity' | 'layer' | 'locked' | 'items' | 'theme' | 'accent';

/** Whether a field's value equals the value the form started from. */
function sameAsStart(field: Field, value: unknown, start: ReturnType<typeof startValues>): boolean {
  switch (field) {
    case 'opacity': return value === start.opacity;
    case 'layer': return value === start.topmost;
    case 'locked': return value === start.locked;
    case 'items': return Array.isArray(value) && value.join('\n') === start.items.join('\n');
    case 'theme': return value === start.theme;
    case 'accent': return value === start.accent;
  }
}

interface Props {
  uid: string;
  device: DeviceRecord;
  widget: DeviceWidgetRecord;
  request: ChangeRequestRecord | null;
  accountTheme: GeuttunThemeChoice | null;
  now: number;
}

/**
 * What the form starts from: the pending request's values over the copy. The theme override is
 * computed the way devices apply a change (a partial change keeps the copy's other key).
 */
function startValues(widget: DeviceWidgetRecord, open: ChangeRequestRecord | null, android: boolean) {
  const changes = (open?.changes ?? {}) as WidgetChanges;
  const override = overrideAfterChange(widget.themeOverride, changes.themeOverride);
  const items = changes.items ?? widget.items;
  // Android widgets show sections from a fixed vocabulary per kind; older copies also reported
  // size and theme tokens, which are not choices.
  const vocabulary = androidWidgetItems(widget.kind);
  return {
    opacity: changes.opacity ?? widget.opacity,
    topmost: (changes.layer ?? widget.layer) === 'topmost',
    locked: changes.locked ?? widget.locked,
    items: android ? vocabulary.filter(item => items.includes(item)) : items,
    theme: override.theme ?? '',
    accent: override.accent ?? '',
  };
}

/**
 * Widget options as change requests: opacity, always on top, lock, shown items and the widget
 * theme override. Android takes only items, theme and opacity (the launcher places its widgets);
 * the theme override goes only to devices that report the `widget-theme` capability.
 */
export default function WidgetOptions({ uid, device, widget, request, accountTheme, now }: Props) {
  const open = isOpen(request, now) ? request : null;
  // Snapshot of what the form showed when editing started, and the fields the user touched since.
  // Only touched fields that differ from the snapshot are sent; values that arrive meanwhile from
  // another tab are left to the merge in the transaction.
  const android = device.kind === 'android';
  const [initial, setInitial] = useState(() => startValues(widget, open, android));
  const [touched, setTouched] = useState<ReadonlySet<string>>(() => new Set());
  const [opacity, setOpacity] = useState(initial.opacity);
  const [topmost, setTopmost] = useState(initial.topmost);
  const [locked, setLocked] = useState(initial.locked);
  const [items, setItems] = useState<string[]>(initial.items);
  const [newItem, setNewItem] = useState('');
  const [theme, setTheme] = useState<string>(initial.theme);
  const [accent, setAccent] = useState<string>(initial.accent);
  const [sending, setSending] = useState(false);
  const [message, setMessage] = useState<{ text: string; error: boolean } | null>(null);

  /**
   * A field counts as edited only while it differs from what the form started from. Setting it back
   * (90 → 55 → 90) makes it untouched again, so it follows the copy and pending request once more.
   */
  const current: Record<Field, unknown> = { opacity, layer: topmost, locked, items, theme, accent };
  const mark = (field: Field, value: unknown) => setTouched(previous => {
    const next = new Set(previous);
    if (sameAsStart(field, value, initial)) next.delete(field);
    else next.add(field);
    return next;
  });

  // The form follows the copy and the pending request (a quick action on the card, another tab, the
  // device applying) without starting over: fields the user has not touched take the new values, and
  // touched fields keep the user's unsent edits. A new copy version clears the last send message.
  const sourceKey = `${widget.version}|${open?.id ?? ''}|${JSON.stringify(open?.changes ?? null)}`;
  const [seenSource, setSeenSource] = useState(sourceKey);
  if (seenSource !== sourceKey) {
    const next = startValues(widget, open, android);
    if (seenSource.split('|')[0] !== String(widget.version)) setMessage(null);
    setSeenSource(sourceKey);
    setInitial(next);
    // An edit that now matches the new values is no longer an edit.
    setTouched(new Set([...touched].filter(field => !sameAsStart(field as Field, current[field as Field], next))));
    if (!touched.has('opacity')) setOpacity(next.opacity);
    if (!touched.has('layer')) setTopmost(next.topmost);
    if (!touched.has('locked')) setLocked(next.locked);
    if (!touched.has('items')) setItems(next.items);
    if (!touched.has('theme')) setTheme(next.theme);
    if (!touched.has('accent')) setAccent(next.accent);
  }

  const opacityRange = WIDGET_OPACITY_RANGE[android ? 'android' : 'windows'];
  const vocabulary = androidWidgetItems(widget.kind);
  const parts = android ? [] : windowsParts(widget.kind);
  const unknownItems = items.filter(item => !parts.some(part => part.key === item));
  const themeAllowed = canRequestWidgetTheme(device.capabilities);
  const busy = open?.status === 'applying';
  const name = widgetLabels[widget.kind] ?? widget.kind;
  const effective = resolveGeuttunTheme({
    widget: theme || accent ? { theme: (theme || null) as GeuttunThemeId | null, accent: accent || null } : null, device: device.theme, account: accountTheme,
  });
  const effectiveTheme = effective.theme;
  const inherited = resolveGeuttunTheme({ device: device.theme, account: accountTheme });
  const inheritedFrom = inherited.themeSource === 'device' ? '기기 테마' : inherited.themeSource === 'account' ? '계정 기본값' : '그뚠 기본';
  const allowedAccents = accentsForTheme(effectiveTheme);
  const itemProblem = newItem && !ITEM.test(newItem.trim()) ? '영문 소문자·숫자·.-_만 쓸 수 있습니다.' : null;

  /**
   * Only what the user changed from the values the form started with (the pending request over
   * the copy). The transaction merges these with the real pending request and drops fields that
   * end up equal to the copy.
   */
  function buildEdits(): WidgetChanges {
    const edits: WidgetChanges = {};
    const changed = (field: string, same: boolean) => touched.has(field) && !same;
    if (changed('opacity', opacity === initial.opacity)) edits.opacity = opacity;
    if (!android) {
      if (changed('layer', topmost === initial.topmost)) edits.layer = topmost ? 'topmost' : 'desktop';
      if (changed('locked', locked === initial.locked)) edits.locked = locked;
    }
    if (changed('items', items.join('\n') === initial.items.join('\n'))) edits.items = items;
    if (themeAllowed) {
      const override: { theme?: GeuttunThemeId | null; accent?: string | null } = {};
      if (changed('theme', theme === initial.theme)) override.theme = (theme || null) as GeuttunThemeId | null;
      const nextAccent = accent && allowedAccents.includes(accent) ? accent : '';
      // Only an explicit choice: an allowed accent, or 상속 picked by the user.
      const accentChoice = accent === '' || allowedAccents.includes(accent);
      if (accentChoice && changed('accent', nextAccent === initial.accent)) override.accent = nextAccent || null;
      if (Object.keys(override).length) edits.themeOverride = override;
    }
    return edits;
  }

  async function submit(event: FormEvent) {
    event.preventDefault();
    const edits = buildEdits();
    if (Object.keys(edits).length === 0) {
      setMessage({ text: '기기 사본이나 대기 중인 요청과 달라진 옵션이 없습니다.', error: false });
      return;
    }
    setSending(true);
    setMessage(null);
    try {
      const result = await sendWidgetRequest(uid, device.id, widget, edits);
      // Show and edit from what the transaction actually stored (other tabs' fields included).
      const stored = startValues(widget, { changes: result.changes } as ChangeRequestRecord, android);
      setInitial(stored);
      setOpacity(stored.opacity);
      setTopmost(stored.topmost);
      setLocked(stored.locked);
      setItems(stored.items);
      setTheme(stored.theme);
      setAccent(stored.accent);
      setTouched(new Set());
      setMessage({ text: `${name} 옵션 요청을 보냈습니다. 기기가 적용하면 '적용됨'으로 바뀝니다.`, error: false });
    } catch (error) {
      setMessage({ text: submitErrorText(error), error: true });
    } finally {
      setSending(false);
    }
  }

  /**
   * Changing the theme only changes the theme. An accent the new theme does not allow is hidden in
   * the select but not sent; the transaction checks the latest accent and returns it to inherit
   * only when the new theme does not allow it.
   */
  function chooseTheme(next: string) {
    setTheme(next);
    mark('theme', next);
  }

  function toggleAndroidItem(item: string, shown: boolean) {
    const next = new Set(items);
    if (shown) next.add(item);
    else next.delete(item);
    const chosen = vocabulary.filter(entry => next.has(entry));
    setItems(chosen);
    mark('items', chosen);
  }

  /** Windows: switch one of the widget's named parts, keeping the order 그뚠뎃 lists them in. */
  function toggleWindowsPart(key: string, on: boolean) {
    const known = parts.map(part => part.key);
    const chosen = [...known.filter(entry => (entry === key ? on : items.includes(entry))), ...items.filter(entry => !known.includes(entry))];
    setItems(chosen);
    mark('items', chosen);
  }

  function addItem() {
    const value = newItem.trim();
    if (!value || !ITEM.test(value) || items.includes(value) || items.length >= 32) return;
    const chosen = [...items, value];
    setItems(chosen);
    mark('items', chosen);
    setNewItem('');
  }

  return (
    <form className={styles.optionsForm} onSubmit={submit} aria-labelledby={`options-${widget.id}`}>
      <div className={styles.optionsHead}>
        <span className={styles.widgetIcon}><WidgetIcon kind={widget.kind} /></span>
        <h4 id={`options-${widget.id}`} className={styles.subTitle}>{name} 옵션</h4>
        {request ? <RequestStatus request={request} now={now} /> : null}
      </div>
      {android ? <p className={styles.note}>Android 위젯의 위치·크기·층은 홈 화면(런처)이 정합니다. 여기서는 표시 항목·테마·불투명도만 바꿀 수 있습니다.</p> : null}
      {widget.locked && !android ? <p className={styles.note}>이 위젯은 위치가 잠겨 있습니다. 잠금 해제를 요청하면 기기가 받아들인 뒤 미니맵에서 옮길 수 있습니다.</p> : null}

      <fieldset className={styles.fieldset}>
        <legend>보이는 모습</legend>
        <label className={styles.rangeField}>
          <span>불투명도 <output>{opacity}%</output></span>
          <input type="range" min={opacityRange.min} max={opacityRange.max} step={5} value={opacity} onChange={event => { setOpacity(Number(event.target.value)); mark('opacity', Number(event.target.value)); }} />
          <span className={styles.rangeEnds} aria-hidden="true"><span>{opacityRange.min}% 흐리게</span><span>{opacityRange.max}% 또렷하게</span></span>
        </label>
        {!android ? (
          <div className={styles.checkRow}>
            <label><input type="checkbox" checked={topmost} onChange={event => { setTopmost(event.target.checked); mark('layer', event.target.checked); }} /> <Layers size={15} aria-hidden="true" /> 다른 창보다 항상 위에 표시</label>
            <label><input type="checkbox" checked={locked} onChange={event => { setLocked(event.target.checked); mark('locked', event.target.checked); }} /> <Lock size={15} aria-hidden="true" /> 위치 잠금 (실수로 옮기지 않게)</label>
          </div>
        ) : null}
      </fieldset>

      {android ? (
        <fieldset className={styles.fieldset}>
          <legend>표시 항목</legend>
          {vocabulary.length ? (
            <ul className={styles.switchList}>
              {vocabulary.map(item => (
                <li key={item}>
                  <label className={styles.switchRow}>
                    <span>{ANDROID_WIDGET_ITEM_LABELS[item] ?? item}</span>
                    <input type="checkbox" className={styles.switch} checked={items.includes(item)} onChange={event => toggleAndroidItem(item, event.target.checked)} />
                  </label>
                </li>
              ))}
            </ul>
          ) : <p className={styles.note}>이 Android 위젯에는 고를 표시 항목이 없습니다.</p>}
        </fieldset>
      ) : (
      <fieldset className={styles.fieldset}>
        <legend>표시 항목</legend>
        {parts.length ? (
          <ul className={styles.switchList}>
            {parts.map(part => (
              <li key={part.key}>
                <label className={styles.switchRow}>
                  <span>{part.label}</span>
                  <input type="checkbox" className={styles.switch} checked={items.includes(part.key)}
                    onChange={event => toggleWindowsPart(part.key, event.target.checked)} />
                </label>
              </li>
            ))}
          </ul>
        ) : <p className={styles.note}>이 위젯에는 켜고 끌 표시 항목이 없습니다.</p>}
        <details className={styles.advanced}>
          <summary>고급: 항목 키 직접 입력</summary>
          {unknownItems.length ? (
            <ul className={styles.itemChips} aria-label="목록에 없는 항목 키">
              {unknownItems.map(item => (
                <li key={item}>
                  {item}
                  <button type="button" aria-label={`${item} 빼기`} onClick={() => { const chosen = items.filter(entry => entry !== item); setItems(chosen); mark('items', chosen); }}><X size={14} aria-hidden="true" /></button>
                </li>
              ))}
            </ul>
          ) : null}
          <p className={styles.note}>그뚠뎃이 아는 항목은 위 목록에서 켜고 끕니다. 새 버전의 항목처럼 목록에 없는 키만 여기에 넣습니다. 그뚠뎃이 모르는 키는 적용하지 않습니다.</p>
          <div className={styles.inlineField}>
            <label className="sr-only" htmlFor={`item-${widget.id}`}>추가할 항목 키</label>
            <input id={`item-${widget.id}`} className={styles.input} value={newItem} placeholder="항목 키" maxLength={64}
              onChange={event => setNewItem(event.target.value)} aria-invalid={itemProblem ? true : undefined}
              onKeyDown={event => { if (event.key === 'Enter') { event.preventDefault(); addItem(); } }} />
            <button type="button" className={styles.button} onClick={addItem} disabled={!newItem.trim() || Boolean(itemProblem)}>추가</button>
          </div>
          {itemProblem ? <p className={`${styles.message} ${styles.error}`}>{itemProblem}</p> : null}
        </details>
      </fieldset>
      )}

      <fieldset className={styles.fieldset} disabled={!themeAllowed}>
        <legend><Palette size={15} aria-hidden="true" /> 이 위젯만 다른 테마 쓰기</legend>
        {!themeAllowed ? (
          <p className={styles.note}>이 기기는 위젯별 테마를 아직 지원하지 않습니다(기기 업데이트 필요). 기기 전체 테마는 아래 ‘기기 테마’에서 바꿀 수 있습니다.</p>
        ) : null}
        <div className={styles.selectRow}>
          <label className={styles.field}>
            위젯 테마
            <select className={styles.input} value={theme} onChange={event => chooseTheme(event.target.value)}>
              <option value="">기기 설정 따르기 (지금 {themeLabels[inherited.theme]})</option>
              {GEUTTUN_THEME_IDS.map(id => <option key={id} value={id}>{themeLabels[id]}</option>)}
            </select>
          </label>
          <label className={styles.field}>
            강조색
            <select className={styles.input} value={allowedAccents.includes(accent) ? accent : ''} onChange={event => { setAccent(event.target.value); mark('accent', event.target.value); }}>
              <option value="">기기 설정 따르기</option>
              {allowedAccents.map(id => <option key={id} value={id}>{accentLabels[id] ?? id}</option>)}
            </select>
          </label>
        </div>
        <p className={styles.themeResult}>
          <span>적용될 모습</span>
          <strong>{themeLabels[effectiveTheme]}{effective.accent ? ` · ${accentLabels[effective.accent] ?? effective.accent}` : ''}</strong>
          <span className={styles.themeSource}>{theme ? '이 위젯 설정' : `${inheritedFrom}에서 가져옴`}</span>
        </p>
        <p className={styles.note}>강조색은 고른 테마에서 글자가 잘 보이는 색만 고를 수 있습니다.</p>
      </fieldset>

      <div className={styles.actions}>
        <button type="submit" className={`${styles.button} ${styles.primary}`} disabled={sending || busy}>{sending ? '보내는 중…' : '옵션 요청 보내기'}</button>
        {busy ? <span className={styles.note}>기기가 이전 요청을 적용하는 중입니다.</span> : null}
      </div>
      <p className={`${styles.message} ${message?.error ? styles.error : ''}`} role={message?.error ? 'alert' : 'status'}>{message?.text ?? ''}</p>
    </form>
  );
}
