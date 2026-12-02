'use client';

import Link from 'next/link';
import { useState } from 'react';
import { useAuth } from '@/contexts/AuthContext';
import { db } from '@/firebase/config';
import manifest from '@/styles/geuttun/manifest.json';
import {
  DEFAULT_GEUTTUN_THEME,
  accentsForTheme,
  saveAccountTheme,
  type GeuttunThemeChoice,
  type GeuttunThemeId,
} from '@/lib/geuttunTheme';
import { submitErrorText } from '../controlUi';
import { useAccountTheme } from '../useManageData';
import { ThemeSection } from './ThemePreview';
import control from '../Control.module.css';
import styles from './ThemePreview.module.css';

type AccentId = keyof typeof manifest.accents;

function Picker({ uid, saved }: { uid: string; saved: GeuttunThemeChoice | null }) {
  const [theme, setTheme] = useState<GeuttunThemeId>(saved?.theme ?? DEFAULT_GEUTTUN_THEME);
  const [accent, setAccent] = useState<string>(saved?.accent ?? '');
  const [saving, setSaving] = useState(false);
  const [message, setMessage] = useState<{ text: string; error: boolean } | null>(null);
  const allowed = accentsForTheme(theme);
  const accentValue = allowed.includes(accent) ? accent : '';
  const entry = manifest.themes.find(item => item.id === theme)!;
  const unchanged = saved != null && saved.theme === theme && (saved.accent ?? '') === accentValue;

  async function save() {
    setSaving(true);
    setMessage(null);
    try {
      await saveAccountTheme(db, uid, { theme, accent: accentValue || null });
      setMessage({ text: '계정 기본 테마를 저장했습니다. 덮어쓰기가 없는 기기는 다음 연결 때 이 테마를 씁니다.', error: false });
    } catch (error) {
      setMessage({ text: submitErrorText(error), error: true });
    } finally {
      setSaving(false);
    }
  }

  return (
    <div className={control.optionsForm}>
      <p className={control.note}>
        {saved?.theme
          ? <>저장된 계정 기본값: <strong>{manifest.themes.find(item => item.id === saved.theme)?.label}</strong>{saved.accent ? ` · ${manifest.accents[saved.accent as AccentId]?.label ?? saved.accent}` : ''}</>
          : <>계정 기본값이 없어 그뚠 기본 테마(<strong>{manifest.themes.find(item => item.id === DEFAULT_GEUTTUN_THEME)?.label}</strong>)를 씁니다.</>}
        {' '}기기별 덮어쓰기는 ‘내 기기’ 상세에서 요청합니다.
      </p>
      <fieldset className={control.themeChoices}>
        <legend className="sr-only">계정 기본 테마</legend>
        {manifest.themes.map(item => (
          <label key={item.id} className={control.themeChoice}>
            <input type="radio" name="account-theme" value={item.id} checked={theme === item.id}
              onChange={() => { setTheme(item.id as GeuttunThemeId); setMessage(null); }} />
            <span className={control.themeSwatch} data-geuttun-theme={item.id} aria-hidden="true">
              <span style={{ background: 'var(--gt-color-background)' }} />
              <span style={{ background: 'var(--gt-color-surface)' }} />
              <span style={{ background: 'var(--gt-color-accent)' }} />
            </span>
            <strong>{item.label}</strong>
            <span className={control.note}>{item.description}</span>
          </label>
        ))}
      </fieldset>
      <fieldset className={control.accentChoices}>
        <legend className={control.subTitle} style={{ marginBottom: 8 }}>강조색 <span className={control.note}>(이 테마에서 대비 기준을 통과한 색만)</span></legend>
        <label className={control.accentChoice}>
          <input type="radio" name="account-accent" value="" checked={accentValue === ''} onChange={() => setAccent('')} />
          <span className={control.accentDot} style={{ background: entry.accent }} aria-hidden="true" />
          테마 기본
        </label>
        {allowed.map(id => (
          <label key={id} className={control.accentChoice}>
            <input type="radio" name="account-accent" value={id} checked={accentValue === id} onChange={() => setAccent(id)} />
            <span className={control.accentDot} style={{ background: manifest.accents[id as AccentId]?.accent }} aria-hidden="true" />
            {manifest.accents[id as AccentId]?.label ?? id}
          </label>
        ))}
      </fieldset>
      <div className={control.actions}>
        <button type="button" className={`${control.button} ${control.primary}`} onClick={() => void save()} disabled={saving || unchanged}>
          {saving ? '저장 중…' : unchanged ? '저장됨' : '계정 기본 테마로 저장'}
        </button>
      </div>
      <p className={`${control.message} ${message?.error ? control.error : ''}`} role={message?.error ? 'alert' : 'status'}>{message?.text ?? ''}</p>
      <div className={control.previewBox} aria-label="고른 테마 미리보기">
        <ThemeSection theme={entry} accentId={accentValue || null} headingLevel={3} />
      </div>
    </div>
  );
}

/** Account default theme (users/{uid}/geuttunSettings/theme), previewed with the stage-1 widget cards. */
export default function AccountThemePicker() {
  const { currentUser, loading } = useAuth();
  const uid = currentUser?.uid ?? null;
  const [attempt, setAttempt] = useState(0);
  const saved = useAccountTheme(uid, attempt);

  let body;
  if (loading || (uid && saved.state === 'loading')) body = <div className={control.optionsForm} aria-busy="true"><p className={control.note}>계정 테마를 불러오는 중…</p></div>;
  else if (!uid) {
    body = (
      <div className={control.optionsForm}>
        <p className={control.note}>계정 기본 테마를 고르려면 로그인해 주세요. 아래 비교 화면은 로그인 없이 볼 수 있습니다.</p>
        <div><Link className={`${control.button} ${control.primary}`} href="/propig" prefetch={false}>대시보드에서 로그인</Link></div>
      </div>
    );
  } else if (saved.state === 'error') {
    body = (
      <div className={control.optionsForm} role="alert">
        <p className={`${control.note} ${control.error}`}>계정 테마를 불러오지 못했습니다. {/permission/i.test(saved.error.message) ? '권한이 없습니다. 다시 로그인해 주세요.' : '네트워크를 확인해 주세요.'}</p>
        <div><button type="button" className={control.button} onClick={() => setAttempt(value => value + 1)}>다시 시도</button></div>
      </div>
    );
  } else if (saved.state === 'ready') {
    body = <Picker key={uid} uid={uid} saved={saved.value} />;
  }

  return (
    <section className={styles.picker} aria-labelledby="account-theme-title">
      <h2 id="account-theme-title" className={styles.compareTitle} style={{ marginTop: 0 }}>계정 기본 테마</h2>
      {body}
    </section>
  );
}
