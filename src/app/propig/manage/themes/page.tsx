import type { Metadata } from 'next';
import type { ReactNode } from 'react';
import manifest from '@/styles/geuttun/manifest.json';
import '@/styles/geuttun/base.css';
import '@/styles/geuttun/theme-neon-glass.css';
import '@/styles/geuttun/theme-calm.css';
import '@/styles/geuttun/theme-paper.css';
import '@/styles/geuttun/theme-minimal.css';
import styles from './ThemePreview.module.css';

export const metadata: Metadata = {
  title: '그뚠 테마 미리보기',
  description: '그뚠웹·그뚠앱·그뚠뎃이 함께 쓰는 디자인 토큰 테마 4종을 위젯 카드로 비교합니다.',
  robots: { index: false, follow: false },
};

type ThemeEntry = (typeof manifest.themes)[number];
type AccentId = keyof typeof manifest.accents;

const todos = [
  { title: '주간 회의 자료 정리', done: true },
  { title: '세금계산서 발행', done: false },
  { title: '그뚠뎃 위젯 배치 점검', done: false },
];
const habitDays = ['월', '화', '수', '목', '금', '토', '일'];
const habitDone = [true, true, false, true, true, false, false];
const systemRows = [
  { label: 'CPU', value: 34, detail: '34% · 52℃' },
  { label: 'GPU', value: 12, detail: '12% · 41℃' },
  { label: 'RAM', value: 58, detail: '58% · 18.4 GB' },
];
const networkBars = [3, 5, 4, 7, 6, 9, 5, 8, 6, 4, 7, 10];

function Widget({ title, footer, children }: { title: string; footer: ReactNode; children: ReactNode }) {
  return (
    <article className={styles.widget} aria-label={`${title} 위젯 예시`}>
      <header className={styles.widgetHeader}>
        <span className={styles.widgetMark} aria-hidden="true" />
        <h3 className={styles.widgetTitle}>{title}</h3>
        <span className={styles.widgetCaption} aria-hidden="true">
          <span />
          <span />
        </span>
      </header>
      <div className={styles.widgetBody}>{children}</div>
      <footer className={styles.widgetFooter}>{footer}</footer>
    </article>
  );
}

function Meter({ label, value }: { label: string; value: number }) {
  return (
    <span className={styles.meter} role="progressbar" aria-label={label} aria-valuemin={0} aria-valuemax={100} aria-valuenow={value}>
      <span className={styles.meterFill} style={{ width: `${value}%` }} />
    </span>
  );
}

function WidgetSet() {
  const done = todos.filter((todo) => todo.done).length;
  const habitCount = habitDone.filter(Boolean).length;
  return (
    <div className={styles.widgets}>
      <Widget title="할 일" footer={<span>{done} / {todos.length} 완료</span>}>
        <ul className={styles.todoList}>
          {todos.map((todo) => (
            <li key={todo.title} className={styles.todo} data-done={todo.done || undefined}>
              <span className={styles.check} aria-hidden="true" />
              <span>{todo.title}</span>
              {todo.done ? <span className={styles.srOnly}>(완료)</span> : null}
            </li>
          ))}
        </ul>
      </Widget>

      <Widget title="습관" footer={<span>이번 주 {habitCount} / 7일</span>}>
        <p className={styles.habitName}>물 2L 마시기</p>
        <ol className={styles.habitWeek} aria-label="이번 주 기록">
          {habitDays.map((day, index) => (
            <li key={day} className={styles.habitDay} data-done={habitDone[index] || undefined}>
              <span aria-hidden="true">{habitDone[index] ? '✓' : ''}</span>
              <span className={styles.habitDayLabel}>
                {day}
                <span className={styles.srOnly}>{habitDone[index] ? ' 완료' : ' 미완료'}</span>
              </span>
            </li>
          ))}
        </ol>
        <Meter label="이번 주 달성률" value={Math.round((habitCount / 7) * 100)} />
      </Widget>

      <Widget title="시계·날씨" footer={<span>서울 · 10분 전 갱신</span>}>
        <p className={styles.clockTime}>09:41</p>
        <p className={styles.clockDate}>12월 2일 수요일</p>
        <p className={styles.weather}>
          <span className={styles.weatherTemp}>3°</span>
          <span>맑음 · 최고 7° 최저 -2°</span>
        </p>
      </Widget>

      <Widget title="시스템 정보" footer={<span>↓ 12.4 MB/s · ↑ 1.1 MB/s</span>}>
        <dl className={styles.systemList}>
          {systemRows.map((row) => (
            <div key={row.label} className={styles.systemRow}>
              <dt>{row.label}</dt>
              <dd>
                <Meter label={`${row.label} 사용률`} value={row.value} />
                <span className={styles.systemDetail}>{row.detail}</span>
              </dd>
            </div>
          ))}
        </dl>
        <div className={styles.spark} aria-hidden="true">
          {networkBars.map((height, index) => (
            <span key={index} style={{ height: `${height * 10}%`, background: `var(--gt-chart-${(index % 6) + 1})` }} />
          ))}
        </div>
      </Widget>
    </div>
  );
}

function Swatches() {
  const names: Array<[string, string]> = [
    ['배경', '--gt-color-background'],
    ['표면', '--gt-color-surface'],
    ['테두리', '--gt-color-border'],
    ['글자', '--gt-color-text'],
    ['보조', '--gt-color-text-secondary'],
    ['강조', '--gt-color-accent'],
    ['성공', '--gt-color-success'],
    ['경고', '--gt-color-warning'],
    ['위험', '--gt-color-danger'],
  ];
  return (
    <ul className={styles.swatches} aria-label="주요 색">
      {names.map(([label, variable]) => (
        <li key={variable} className={styles.swatch}>
          <span className={styles.swatchChip} style={{ background: `var(${variable})` }} aria-hidden="true" />
          <span>{label}</span>
        </li>
      ))}
    </ul>
  );
}

function ThemeSection({ theme }: { theme: ThemeEntry }) {
  // 테마 기본 강조색과 다른 첫 프리셋으로 덮어쓰기를 보여 준다.
  const accentId = (theme.accents as AccentId[]).find((id) => manifest.accents[id].accent.toLowerCase() !== theme.accent.toLowerCase());
  const accent = accentId ? manifest.accents[accentId] : undefined;
  return (
    <section className={styles.theme} data-geuttun-theme={theme.id} aria-labelledby={`theme-${theme.id}`}>
      <div className={styles.themeHead}>
        <div>
          <h2 id={`theme-${theme.id}`} className={styles.themeTitle}>
            {theme.label} <code className={styles.themeId}>{theme.id}</code>
          </h2>
          <p className={styles.themeDescription}>{theme.description}</p>
        </div>
        <Swatches />
      </div>
      <WidgetSet />
      {accent ? (
        <div className={styles.accentDemo} data-geuttun-theme={theme.id} data-geuttun-accent={accentId}>
          <p className={styles.accentLabel}>
            강조색 덮어쓰기 예시: <strong>{accent.label}</strong>
            <span className={styles.accentNote}> · 이 테마에서 대비 기준을 통과한 프리셋 {theme.accents.map((id) => manifest.accents[id as AccentId].label).join(', ')}</span>
          </p>
          <div className={styles.accentRow}>
            <span className={styles.accentButton}>주 버튼</span>
            <span className={styles.accentChip}>선택됨</span>
            <Meter label="강조색 진행률" value={72} />
          </div>
        </div>
      ) : null}
    </section>
  );
}

export default function GeuttunThemePreviewPage() {
  return (
    <main className={styles.page}>
      <header className={styles.pageHead}>
        <p className={styles.eyebrow}>그뚠 디자인 토큰 · 읽기 전용</p>
        <h1 className={styles.pageTitle}>테마 미리보기</h1>
        <p className={styles.pageLead}>
          그뚠웹·그뚠앱·그뚠뎃이 같은 토큰 원본에서 만든 값을 씁니다. 기본 테마는 <code>{manifest.defaultTheme}</code>입니다.
          이 화면은 비교용이며 설정을 저장하지 않습니다.
        </p>
      </header>
      {manifest.themes.map((theme) => (
        <ThemeSection key={theme.id} theme={theme} />
      ))}
    </main>
  );
}
