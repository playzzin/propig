'use client';

import Link from 'next/link';
import { useRouter } from 'next/navigation';
import { useEffect, useSyncExternalStore } from 'react';
import styles from './GeuttunLostPage.module.css';

const SIGNS = [
  { href: '/corp/company/introduction', label: '회사소개', dir: 'right' },
  { href: '/corp/company/product-introduction', label: '제품소개', dir: 'left' },
  { href: '/corp/careers/jobs', label: '채용정보', dir: 'right' },
] as const;

// A static 404 is built once for every missing URL. Resolve the requested path after hydration.
function subscribePath(notify: () => void) {
  window.addEventListener('popstate', notify);
  return () => window.removeEventListener('popstate', notify);
}

const readPath = () => window.location.pathname;
const initialPath = () => '…';

/** 없는 주소로 들어왔을 때: 그뚠이가 길을 잃고 두리번거리는 안내 화면 */
export default function GeuttunLostPage() {
  const pathname = useSyncExternalStore(subscribePath, readPath, initialPath);
  const router = useRouter();
  let path = pathname;
  try {
    path = decodeURIComponent(pathname);
  } catch {
    path = pathname;
  }

  useEffect(() => {
    document.title = '길을 잃었어요 | 그뚠';
  }, []);

  const goBack = () => {
    if (window.history.length > 1) router.back();
    else router.push('/corp/company/introduction');
  };

  return (
    <main className={styles.lost} aria-labelledby="geuttun-lost-title">
      <section className={styles.copy}>
        <p className={styles.code}>
          <strong>404</strong>
          <em>길 잃음</em>
        </p>
        <h1 id="geuttun-lost-title" className={styles.title}>
          어… 여기가 어디지?
        </h1>
        <p className={styles.lead}>
          그뚠이도 처음 와 보는 곳이에요.
          <br />
          주소가 바뀌었거나 없는 페이지예요.
        </p>
        {path ? (
          <p className={styles.path}>
            <small>찾으신 주소</small>
            <code>{path}</code>
          </p>
        ) : null}
        <nav className={styles.actions} aria-label="다른 곳으로 이동">
          <Link className={styles.primary} href="/corp/company/introduction">
            회사소개로 가기
          </Link>
          <button type="button" className={styles.secondary} onClick={goBack}>
            ← 뒤로 가기
          </button>
        </nav>
        <Link className={styles.staff} href="/">
          업무용 ERP 홈으로
        </Link>
      </section>

      <section className={styles.scene} aria-hidden="true">
        <p className={styles.moon} />
        <p className={styles.question} data-n="1">?</p>
        <p className={styles.question} data-n="2">?</p>
        <p className={styles.question} data-n="3">?</p>
        <figure className={styles.hero}>
          <img src="/images/corp/ceo-show/ceo-sigh.webp" alt="" width={1024} height={1024} />
        </figure>
        <p className={styles.bubble}>여긴 지도에도 없는데…</p>
        <p className={styles.ground} />
      </section>

      <nav className={styles.signpost} aria-label="그뚠이 이정표">
        <p className={styles.post} aria-hidden="true" />
        {SIGNS.map((sign, index) => (
          <Link
            key={sign.href}
            href={sign.href}
            className={styles.sign}
            data-dir={sign.dir}
            style={{ ['--i' as string]: index }}
          >
            <span>
              {sign.dir === 'left' ? '← ' : ''}
              {sign.label}
              {sign.dir === 'right' ? ' →' : ''}
            </span>
          </Link>
        ))}
      </nav>
    </main>
  );
}
