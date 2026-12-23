import { useEffect, useRef, useState } from 'react';
import styles from './StaffChapters.module.css';

const chapters = [
  ['staff-hero', '직원소개', '소개'],
  ['staff-roll', '아침 점호', '점호'],
  ['staff-game', '사람 찾기 게임', '게임'],
  ['staff-day', '하루 일과', '하루'],
  ['staff-orbit', '결재선', '결재'],
  ['staff-div', '10개 부서', '부서'],
  ['staff-award', '시상식', '시상'],
  ['staff-support', '지원 조직', '조직'],
  ['staff-closing', '채용 안내', '채용'],
] as const;

export function StaffChapters() {
  const ref = useRef<HTMLElement>(null);
  const [current, setCurrent] = useState(0);

  useEffect(() => {
    const nav = ref.current;
    const main = nav?.closest('main');
    if (!nav || !main) return;
    const sections = chapters.map(([id]) => document.getElementById(id));
    let frame = 0;
    const update = () => {
      frame = 0;
      const line = nav.getBoundingClientRect().bottom + 52;
      const atBottom = main.scrollTop + main.clientHeight >= main.scrollHeight - 2;
      const index = atBottom ? sections.length - 1 : sections.findLastIndex(section =>
        section && section.getBoundingClientRect().top <= line);
      setCurrent(Math.max(0, index));
    };
    const schedule = () => {
      if (!frame) frame = requestAnimationFrame(update);
    };

    // The directory filter changes the height above later chapters.
    let initial = sections.find(section => section && '#' + section.id === window.location.hash);
    const resize = new ResizeObserver(() => {
      if (initial?.clientWidth) {
        if ('#' + initial.id === window.location.hash) {
          initial.focus({ preventScroll: true });
          initial.scrollIntoView({ block: 'start', behavior: 'instant' });
        }
        initial = null;
      }
      schedule();
    });
    resize.observe(main);
    if (nav.nextElementSibling) resize.observe(nav.nextElementSibling);
    main.addEventListener('scroll', schedule, { passive: true });
    schedule();
    return () => {
      main.removeEventListener('scroll', schedule);
      resize.disconnect();
      cancelAnimationFrame(frame);
    };
  }, []);

  return (
    <nav ref={ref} className={styles.chapters} aria-label="직원소개 장 바로가기">
      <ol>
        {chapters.map(([id, name, short], index) => (
          <li key={id}>
            <a href={'#' + id} aria-current={current === index ? 'location' : undefined} aria-label={name}>
              <span>{name}</span><span>{short}</span>
            </a>
          </li>
        ))}
      </ol>
    </nav>
  );
}
