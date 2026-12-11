'use client';

import Image from 'next/image';
import Link from 'next/link';
import { useState, type CSSProperties } from 'react';
import CompanyGlobalIntroduction from './CompanyGlobalIntroduction';
import CyengMotion from './CyengMotion';
import GeuttunAppMotion from './GeuttunAppMotion';
import JeongukMotion from './JeongukMotion';
import styles from './CompanyIntroductionExperience.module.css';

const artwork = '/images/corp/introduction-day';

type Brand = {
  id: string;
  name: string;
  category: string;
  image: string;
  status: string;
  tone: 'live' | 'dev' | 'free' | 'solo';
  chips: readonly string[];
  plan: string;
  planDone?: boolean;
  reality: string;
  invest: string;
  meta: readonly (readonly [string, string])[];
  href: string;
  link: string;
};

const brands: readonly Brand[] = [
  {
    id: 'cyeng',
    name: 'CYENG 청연 ERP',
    category: '현장 ERP',
    image: `${artwork}/cyeng.webp`,
    status: '상용화 중',
    tone: 'live',
    chips: ['상용화 중', '효자 브랜드'],
    plan: '현장 ERP로 진짜 돈을 번다',
    planDone: true,
    reality: '네 브랜드 중 유일하게 돈을 법니다. 나머지 셋의 서버비도 사실 얘가 내고 있습니다.',
    invest: '전국 현장으로 확장합니다.',
    meta: [['상태', '상용화 중'], ['역할', '집안의 가장'], ['서버비', '본인이 벌어서 냄']],
    href: '/corp/company/product-introduction#product-catalog',
    link: '제품 카탈로그 보기',
  },
  {
    id: 'jeonguk',
    name: '전국시스템',
    category: '전국시스템 플랫폼',
    image: `${artwork}/jeonguk.webp`,
    status: '투자 모집 중',
    tone: 'dev',
    chips: ['투자 모집 중', '건설 협업 플랫폼'],
    plan: '건설사 3 · 임대사 5 · 시공사 5부터, 한 플랫폼에서 견적 · 인력 · 자재를 연결한다',
    reality: '견적 의뢰 · 임대/시공 견적 · 반장/기공/준기공/용역 상호 지원 · 자재 수급 공유 · ERP 3종 납품까지 설계 완료. 전국시스템(주) 법인을 세우고, 건설사 · 임대사 · 시공사(청연ENG) 각 1곳이 1억 원을 투자해 지분을 30%씩 나눠 갖는 구조로 투자를 모집하고 있습니다.',
    invest: '개발 1년 → 무료 운영 1년 → 3년차부터 수수료 + 구독료 수익을 지분대로(각 30%) 배당합니다.',
    meta: [['법인', '전국시스템(주) 설립'], ['투자금', '1억 원'], ['지분', '건설사 · 임대사 · 청연ENG 각 30%'], ['수익화', '3년차부터 지분대로 배당']],
    href: '/corp/partnership/business',
    link: '투자 · 제휴 문의',
  },
  {
    id: 'geuttun',
    name: '그뚠앱',
    category: 'PC 위젯 · AI 비서',
    image: `${artwork}/geuttun-app.webp`,
    status: '서버비 절약 중',
    tone: 'solo',
    chips: ['매출 ₩0', '사용자 1 (나)'],
    plan: '컴퓨터 앞 모든 걸 앱 하나로 — 대시보드 · 시계 · 달력 · 시스템 정보 · 메모 · 할 일 · IoT · 음성 비서까지',
    reality: '수익화가 안 돼서… 서버비 아끼려고 그냥 나 혼자 쓰고 있습니다. 할 일 목록엔 "그뚠앱 업데이트"뿐.',
    invest: '앱스토어 정식 출시로 바로 상용화합니다.',
    meta: [['기능', '위젯 8종 + 음성 비서'], ['월 매출', '₩0'], ['사용자', '1명 (나)'], ['서버비', '최소 유지 (혼자라서)']],
    href: '/propig/about',
    link: '그뚠앱 열기',
  },
  {
    id: 'geuttun-story',
    name: '그뚠스토리',
    category: '창업 웹툰',
    image: `${artwork}/geuttun-story.webp`,
    status: '무료 공개',
    tone: 'free',
    chips: ['무료', '매출 ₩0 (의도함)'],
    plan: '창업 웹툰으로 유료 연재',
    reality: '돈 대신 웃음을 받기로 했습니다. 전 편 무료 공개, 서버비는 그뚠이가 웃으며 냅니다.',
    invest: '더 자주, 더 길게 연재합니다.',
    meta: [['가격', '무료'], ['독자 부담', '₩0'], ['작가 부담', '서버비 전액']],
    href: '/corp/company/ceo-intro',
    link: '대표소개 보기',
  },
];

const workSteps = [
  { title: '현장을 먼저 봅니다', description: '누가 언제 기록을 남기고, 어디서 같은 일을 반복하는지 살핍니다.' },
  { title: '작게 만들고 확인합니다', description: '작업일지와 위젯처럼 매일 쓰는 화면부터 만들어 사용 흐름을 확인합니다.' },
  { title: '운영에 맞춰 다듬습니다', description: '실제로 쓰면서 발견한 불편을 반영해 기록과 확인에 드는 수고를 줄입니다.' },
] as const;

export default function CompanyIntroductionExperience() {
  const [selectedBrand, setSelectedBrand] = useState<Brand | null>(brands[0] ?? null);

  return (
    <main id="content-area" aria-label="회사소개" className={styles.page}>
      <CompanyGlobalIntroduction />

      <section id="company-brands" aria-labelledby="company-brands-title" className={styles.brands}>
        <div className={styles.brandsHead}>
          <div>
            <h2 id="company-brands-title">네 브랜드</h2>
            <p className={styles.brandsLead}>
              사정은 제각각입니다. 하나는 돈을 벌고, 하나는 투자자를 찾는 중, 하나는 공짜로 풀었고,
              <br /><b>하나는 수익화가 안 돼서 서버비 아끼려고 나 혼자 씁니다.</b> 투자 받으면 전부 상용화합니다.
            </p>
          </div>
          <dl className={styles.brandsStats} aria-label="네 브랜드 합산 성적">
            <div data-tone="live"><dt>상용화</dt><dd>1</dd></div>
            <div data-tone="dev"><dt>투자 모집</dt><dd>1</dd></div>
            <div data-tone="free"><dt>무료</dt><dd>1</dd></div>
            <div data-tone="solo"><dt>나 혼자 씀</dt><dd>1</dd></div>
          </dl>
        </div>
        <div className={styles.brandGrid}>
          {brands.map((brand, index) => (
            <button
              className={styles.brandCard}
              type="button"
              key={brand.id}
              style={{ '--i': index } as CSSProperties}
              aria-expanded={selectedBrand?.id === brand.id}
              aria-controls="company-brand-detail"
              onClick={() => setSelectedBrand(selectedBrand?.id === brand.id ? null : brand)}
            >
              <span className={styles.selfSticker} data-tone={brand.tone}>{brand.status}</span>
              <Image src={brand.image} alt="" width={256} height={256} sizes="(max-width: 640px) 62px, 90px" />
              <strong>{brand.name}</strong>
              <span>{brand.category}</span>
              <span className={styles.brandChips} data-tone={brand.tone}>
                {brand.chips.map((chip) => <i key={chip}>{chip}</i>)}
              </span>
            </button>
          ))}
        </div>
        <div id="company-brand-detail" hidden={!selectedBrand} className={styles.brandDetail} aria-live="polite">
          {selectedBrand && (
            <div key={selectedBrand.id} className={styles.brandStory}>
              <h3>{selectedBrand.name}</h3>
              {selectedBrand.id === 'cyeng' ? <CyengMotion /> : null}
              {selectedBrand.id === 'jeonguk' ? <JeongukMotion /> : null}
              {selectedBrand.id === 'geuttun' ? <GeuttunAppMotion /> : null}
              <dl className={styles.planReality}>
                <div className={styles.plan} data-done={selectedBrand.planDone || undefined}><dt>원래 계획</dt><dd>{selectedBrand.plan}</dd></div>
                <div className={styles.reality}><dt>지금</dt><dd>{selectedBrand.reality}</dd></div>
                <div className={styles.invest}><dt>투자 받으면</dt><dd>{selectedBrand.invest}</dd></div>
              </dl>
              <p className={styles.brandMeta}>
                {selectedBrand.meta.map(([label, value]) => <span key={label}>{label} <b>{value}</b></span>)}
              </p>
              <div className={styles.brandLinks}>
                <Link href="/corp/partnership/business" className={styles.investLink}>{selectedBrand.tone === 'live' ? '투자하고 확장시키기' : '투자하고 상용화시키기'} <span aria-hidden="true">↗</span></Link>
                <Link href={selectedBrand.href} className={styles.textLink}>{selectedBrand.link} <span aria-hidden="true">↗</span></Link>
              </div>
            </div>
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
