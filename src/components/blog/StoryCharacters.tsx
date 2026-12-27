'use client';

import Link from 'next/link';
import { ArrowUpRight } from 'lucide-react';
import { useState } from 'react';
import { SITE_MODE_NAMES } from '@/constants/siteHome';
import { CEO_ROLES } from '@/components/corp/ceoShowScript';
import { Emo, GEUTTUN_EMOTICONS } from '@/components/corp/GeuttunStoryMotion';
import { useNearbyArt, useScene } from '@/components/corp/motion/Motion';
import { MoreStories, SectionHead, StoryHero, StoryPage, type StoryStyle } from './StoryShell';
import { GEUTTUN_PROFILE, STORY_CAST } from './storyData';
import base from './Story.module.css';
import styles from './StoryPages.module.css';

/** 직업만 바꿔 입는 그뚠이. 그림과 직함은 그뚠엔터 대표소개와 같은 자료를 쓴다 */
function Wardrobe() {
  const { ref, near } = useNearbyArt<HTMLElement>();
  const [picked, setPicked] = useState(0);
  const role = CEO_ROLES[picked];
  return (
    <section ref={ref} aria-labelledby="wardrobe-title">
      <SectionHead id="wardrobe-title" eyebrow="WARDROBE" title="갈아입으면 직업이 바뀝니다">직원을 못 뽑아서 혼자 다 합니다. 옷을 골라 보세요.</SectionHead>
      <div className={styles.wardrobe} style={{ '--tone': role.tone } as StoryStyle}>
        <figure className={styles.mirror}>
          {near ? <img key={role.image} src={role.image} width={1024} height={1024} alt={`${role.title} 복장을 한 그뚠이`} decoding="async" /> : null}
          <figcaption aria-live="polite"><b>{role.title}</b><small>{role.business}</small></figcaption>
        </figure>
        <div className={styles.hangers} role="group" aria-label="복장 고르기">
          {CEO_ROLES.map((item, index) => (
            <button key={item.title} type="button" aria-pressed={index === picked} style={{ '--tone': item.tone } as StoryStyle} onClick={() => setPicked(index)}>
              {near ? <img src={item.image} width={1024} height={1024} alt="" loading="lazy" decoding="async" /> : <i aria-hidden="true" />}
              <span>{item.title}</span>
            </button>
          ))}
        </div>
      </div>
    </section>
  );
}

function Emoticons() {
  const { ref, visible } = useScene<HTMLElement>();
  const [picked, setPicked] = useState(0);
  const emoticon = GEUTTUN_EMOTICONS[picked];
  return (
    <section ref={ref} id="emoticons" className={styles.anchor} aria-labelledby="emoticons-title">
      <SectionHead id="emoticons-title" eyebrow="EMOTICONS" title={`움직이는 이모티콘 ${GEUTTUN_EMOTICONS.length}종`}>눌러 보면 움직입니다. 메신저 이모티콘으로는 아직 출시 준비 중입니다.</SectionHead>
      <div className={styles.emoticons}>
        <div className={styles.emoticonStage} style={{ '--c': emoticon.color } as StoryStyle}>
          <div key={emoticon.id}><Emo id={emoticon.id} play={visible} fx word className={base.emoticon} /></div>
          <p aria-live="polite">{emoticon.label}</p>
        </div>
        <div className={styles.emoticonGrid} role="group" aria-label="이모티콘 고르기">
          {GEUTTUN_EMOTICONS.map((item, index) => (
            <button key={item.id} type="button" aria-pressed={index === picked} style={{ '--c': item.color } as StoryStyle} onClick={() => setPicked(index)}>
              <Emo id={item.id} play={false} className={base.emoticon} />
              <span>{item.label}</span>
            </button>
          ))}
        </div>
      </div>
    </section>
  );
}

export function StoryCharacters() {
  const { ref, visible } = useScene<HTMLDivElement>();
  return (
    <StoryPage trail="storyCharacters">
      <StoryHero
        kicker={`${SITE_MODE_NAMES.blog} · 캐릭터소개`}
        title={<>…뭐. 내가 <em>그뚠이</em>다.</>}
        art={<div ref={ref} className={styles.portrait}><Emo id="base" play={visible} fx className={base.emoticon} /></div>}
      >
        <p>시큰둥한 얼굴, 볼록한 배, 흰 런닝. {SITE_MODE_NAMES.blog}의 웹툰과 영상, 이모티콘은 전부 이 사람이 주인공입니다.</p>
        <dl className={styles.profile}>
          {GEUTTUN_PROFILE.map(([term, value]) => <div key={term}><dt>{term}</dt><dd>{value}</dd></div>)}
        </dl>
      </StoryHero>

      <Wardrobe />
      <Emoticons />

      <section aria-labelledby="cast-title">
        <SectionHead id="cast-title" eyebrow="CAST" title="함께 나오는 얼굴들">그뚠이의 하루를 조금 더 힘들게 만드는 이들입니다.</SectionHead>
        <ul className={styles.cast}>
          {STORY_CAST.map((member) => (
            <li key={member.id} style={{ '--accent': member.accent } as StoryStyle}>
              <figure data-kind={member.kind}>
                <img src={member.image} alt="" loading="lazy" decoding="async" style={{ objectPosition: member.focus, '--ms': `${member.ms ?? 1000}ms`, '--zoom': member.zoom ?? 1 } as StoryStyle} />
              </figure>
              <div>
                <h3>{member.name} <small>{member.role}</small></h3>
                <p>{member.line}</p>
                <Link href={member.href} prefetch={false}>{member.where} <ArrowUpRight size={15} aria-hidden="true" /></Link>
              </div>
            </li>
          ))}
        </ul>
      </section>

      <MoreStories current="characters" />
    </StoryPage>
  );
}
