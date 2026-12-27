'use client';

import dynamic from 'next/dynamic';
import Link from 'next/link';
import { useState, type ReactNode } from 'react';
import { ArrowRight, ArrowUpRight, BookOpen, BriefcaseBusiness, LayoutDashboard, UserRound, Sparkle } from 'lucide-react';
import { useAuth } from '@/contexts/AuthContext';
import styles from './ServiceHome.module.css';

const LoginModal = dynamic(() => import('../LoginModal').then(module => module.LoginModal), { ssr: false });
const ProfileButton = dynamic(() => import('../ProfileButton').then(module => module.ProfileButton), { ssr: false });

export const services = [
  {
    id: 'corp', name: '그뚠엔터', path: '/corp', icon: BriefcaseBusiness, pose: 'sales',
    caption: '회사와 제품을 소개해요', line: '명함부터 드릴게요!',
    links: [['회사소개', '/corp/company/introduction'], ['제품소개', '/corp/company/product-introduction'], ['제휴', '/corp/partnership/business'], ['채용', '/corp/careers/jobs']],
  },
  {
    id: 'blog', name: '그뚠스토리', path: '/blog', icon: BookOpen, pose: 'designer',
    caption: '웹툰과 영상으로 만나요', line: '거의 다 실화예요.',
    links: [['웹툰', '/blog/webtoon'], ['영상', '/blog/video'], ['캐릭터', '/blog/characters']],
  },
  {
    id: 'shop', name: '그뚠웹', path: '/propig', icon: LayoutDashboard, pose: 'dev',
    caption: '메모와 할 일을 한곳에', line: '오늘 뭐 하더라?',
    links: [['메모장', '/propig/memos'], ['할 일', '/todo-list'], ['앱 상점', '/propig/store']],
  },
] as const;

export function ServiceHome({ search }: { search: ReactNode }) {
  const { currentUser } = useAuth();
  const [showLogin, setShowLogin] = useState(false);

  return (
    <div className={styles.home}>
      <header className={styles.bar}>
        <Link href="/" className={styles.brand} aria-label="그뚠 홈">
          <img width="46" height="46" src="/images/corp/story/emoticons/thumb/hello.webp" alt="" />
          그뚠
        </Link>
        <div className={styles.actions}>
          {search}
          {currentUser ? (
            <ProfileButton siteName="그뚠" onOpenSiteSelection={() => setShowLogin(true)} />
          ) : (
            <button className={styles.login} type="button" onClick={() => setShowLogin(true)}>
              <UserRound size={17} aria-hidden="true" /> 로그인
            </button>
          )}
        </div>
      </header>
      <div className={styles.inner}>
        <h1><Sparkle aria-hidden="true" />오늘은 <span>어디로</span> 갈까요?<Sparkle aria-hidden="true" /></h1>
        <div className={styles.grid}>
          {services.map(({ id, name, path, caption, icon: Icon, pose, line, links }) => (
            <section key={id} className={styles.card} data-service={id} aria-label={name}>
              <Link href={path} className={styles.entry} aria-label={name + ' 홈'}>
                <div className={styles.stage}>
                  <span className={styles.line}>{line}</span>
                  <Icon className={styles.symbol} aria-hidden="true" />
                  <img src={'/images/corp/ceo-show/ceo-' + pose + '.webp'} width="360" height="360" alt="" />
                </div>
                <div className={styles.copy}>
                  <h2>{name}</h2><p>{caption}</p>
                  <span className={styles.arrow}><ArrowUpRight aria-hidden="true" /></span>
                </div>
              </Link>
              <nav aria-label={name + ' 바로가기'}>
                {links.map(([label, href]) => <Link key={href} href={href}>{label}</Link>)}
              </nav>
            </section>
          ))}
        </div>
        <footer className={styles.foot}>
          <Link href="/propig/about">그뚠앱 · 그뚠뎃 이용 안내 <ArrowUpRight size={16} /></Link>
          <Link href="/workspace">ERP 업무 홈 <ArrowRight size={16} /></Link>
        </footer>
      </div>
      {showLogin && <LoginModal isOpen onClose={() => setShowLogin(false)} />}
    </div>
  );
}
