'use client';

import Image from 'next/image';
import Link from 'next/link';
import { useRef, useState } from 'react';
import styles from './CompanyIntroductionExperience.module.css';

const artwork = '/images/corp/introduction-day';
const film = '/videos/corp/geuttuni-day';

const brands = [
  {
    id: 'cyeng',
    name: 'CYENG 청연 ERP',
    category: '현장 ERP',
    description: '작업일지와 인력 현황을 한 화면에 모아 현장과 사무실이 같은 기록을 볼 수 있게 합니다.',
    href: '/corp/company/product-introduction#product-catalog',
    link: '제품 카탈로그 보기',
  },
  {
    id: 'jeonguk',
    name: '전국시스템인력',
    category: '인력 연결',
    description: '현장에 필요한 인력을 연결하고 작업 시작부터 출근과 배치까지 조율합니다.',
    href: '/corp/partnership/business',
    link: '인력 제휴 문의',
  },
  {
    id: 'geuttun',
    name: '그뚠',
    category: '대시보드 위젯',
    description: '그뚠웹·그뚠앱·그뚠뎃에서 메모, 일정, 할 일을 위젯으로 모아 확인합니다.',
    href: '/propig/about',
    link: '그뚠 열기',
  },
  {
    id: 'geuttun-story',
    name: '그뚠스토리',
    category: '창업 웹툰',
    description: '현장과 개발을 오가며 겪은 시행착오를 그뚠이의 창업 이야기로 풀어냅니다.',
    href: '/corp/company/ceo-intro',
    link: '대표소개 보기',
  },
] as const;

const scenes = [
  { file: 'morning', brand: '전국시스템인력', caption: '아침에 안전모를 쓴 그뚠이가 현장 팀과 인사합니다.' },
  { file: 'work-log', brand: 'CYENG 청연 ERP', caption: '그뚠이가 현장 작업일지를 ERP 화면에 정리합니다.' },
  { file: 'widget', brand: '그뚠', caption: '할 일 하나를 체크하자 새 메모 두 장이 튀어나옵니다.' },
  { file: 'story', brand: '그뚠스토리', caption: '하루의 소동을 웹툰 한 컷에 담으며 웃습니다.' },
] as const;

const workSteps = [
  { title: '현장을 먼저 봅니다', description: '누가 언제 기록을 남기고, 어디서 같은 일을 반복하는지 살핍니다.' },
  { title: '작게 만들고 확인합니다', description: '작업일지와 위젯처럼 매일 쓰는 화면부터 만들어 사용 흐름을 확인합니다.' },
  { title: '운영에 맞춰 다듬습니다', description: '실제로 쓰면서 발견한 불편을 반영해 기록과 확인에 드는 수고를 줄입니다.' },
] as const;

export default function CompanyIntroductionExperience() {
  const player = useRef<HTMLVideoElement>(null);
  const [filmOpen, setFilmOpen] = useState(false);
  const [filmError, setFilmError] = useState(false);
  const [selectedBrand, setSelectedBrand] = useState<(typeof brands)[number] | null>(null);

  function playFilm() {
    const video = player.current;
    if (!video) return;

    setFilmOpen(true);
    setFilmError(false);
    if (video.error) video.load();
    if (video.currentTime > 0) video.currentTime = 0;
    void video.play().catch(() => {
      if (video.error) setFilmError(true);
    });
  }

  return (
    <main id="content-area" aria-label="회사소개" className={styles.page}>
      <section id="company-introduction-hero" aria-labelledby="company-introduction-title" className={styles.hero}>
        <div className={styles.heroGrid}>
          <div className={styles.heroCopy}>
            <p className={styles.companyName}>SIMPLYPIG 회사소개</p>
            <h1 id="company-introduction-title">그뚠이의 하루</h1>
            <p className={styles.tagline}>현장에서 시작해,<br />일상에 쓰이는 기술을 만듭니다.</p>
            <p className={styles.heroDescription}>아침 현장부터 저녁 웹툰까지, 그뚠이와 네 브랜드를 만나보세요.</p>
            <div className={styles.heroActions}>
              <button type="button" className={styles.playButton} onClick={playFilm} aria-controls="company-introduction-film">
                <span aria-hidden="true" className={styles.playIcon} />
                {filmOpen ? '처음부터 재생' : '15초 소개 보기'}
              </button>
              <a href="#company-brands" className={styles.textLink}>브랜드 보기 <span aria-hidden="true">↓</span></a>
            </div>
            {filmError && <p className={styles.filmError} role="status">영상을 불러오지 못했습니다. 다시 재생하거나 아래 장면 소개를 펼쳐보세요.</p>}
          </div>
          <div className={styles.screen}>
            <video
              id="company-introduction-film"
              ref={player}
              aria-label="그뚠이의 하루 15초 웹툰 모션"
              controls={filmOpen}
              playsInline
              muted
              preload="none"
              poster={`${artwork}/morning.webp`}
              width={1080}
              height={720}
              onError={() => setFilmError(true)}
            >
              <source src={`${film}.mp4`} type="video/mp4" />
              <track kind="captions" src={`${film}.vtt`} srcLang="ko" label="한국어" />
              <a href={`${film}.mp4`}>그뚠이의 하루 영상 열기</a>
            </video>
            {!filmOpen && <span className={styles.screenLabel}>15초 웹툰 모션</span>}
          </div>
        </div>
        <details className={styles.storyboard}>
          <summary>장면으로 보기</summary>
          <ol>
            {scenes.map(({ file, brand, caption }) => (
              <li key={file}>
                <Image src={`${artwork}/${file}.webp`} alt="" width={768} height={512} sizes="(max-width: 640px) 42vw, 260px" />
                <strong>{brand}</strong>
                <p>{caption}</p>
              </li>
            ))}
          </ol>
        </details>
      </section>

      <section id="company-brands" aria-labelledby="company-brands-title" className={styles.brands}>
        <h2 id="company-brands-title">네 브랜드</h2>
        <div className={styles.brandGrid}>
          {brands.map((brand) => (
            <button
              className={styles.brandCard}
              type="button"
              key={brand.id}
              aria-expanded={selectedBrand?.id === brand.id}
              aria-controls="company-brand-detail"
              onClick={() => setSelectedBrand(selectedBrand?.id === brand.id ? null : brand)}
            >
              <Image src={`${artwork}/${brand.id}.webp`} alt="" width={256} height={256} sizes="(max-width: 640px) 62px, 90px" />
              <strong>{brand.name}</strong>
              <span>{brand.category}</span>
            </button>
          ))}
        </div>
        <div id="company-brand-detail" hidden={!selectedBrand} className={styles.brandDetail} aria-live="polite">
          {selectedBrand && (
            <>
              <div>
                <h3>{selectedBrand.name}</h3>
                <p>{selectedBrand.description}</p>
              </div>
              <Link href={selectedBrand.href} className={styles.textLink}>{selectedBrand.link} <span aria-hidden="true">↗</span></Link>
            </>
          )}
        </div>
      </section>

      <section id="dashboard2-operating" aria-labelledby="company-work-title" className={styles.work}>
        <h2 id="company-work-title">일하는 방식</h2>
        <ol>
          {workSteps.map(({ title, description }) => (
            <li key={title}>
              <h3>{title}</h3>
              <p>{description}</p>
            </li>
          ))}
        </ol>
        <Link href="/corp/partnership/business" className={styles.textLink}>사업 제휴 문의 <span aria-hidden="true">↗</span></Link>
      </section>
    </main>
  );
}
