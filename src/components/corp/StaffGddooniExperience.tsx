'use client';

import { CorpGuide } from '@/components/corp/CorpGuide';
import { PageTrail, useMotionPage } from './motion/Motion';
import { ApprovalFlow } from './staff/ApprovalFlow';
import { AwardCeremony } from './staff/AwardCeremony';
import { DivisionScenes } from './staff/DivisionScenes';
import { FindHumanGame } from './staff/FindHumanGame';
import { StaffChapters } from './staff/StaffChapters';
import { StaffOfficeDay } from './staff/StaffOfficeDay';
import { StaffRollCall } from './staff/StaffRollCall';
import { StaffSpriteProvider } from './staff/StaffSprite';
import { CloneParade, Closing, Hero, SupportNotes } from './staff/StaffWelcome';
import styles from './StaffGddooniExperience.module.css';

export function StaffGddooniExperience() {
  const page = useMotionPage();
  return (
    <main ref={page} id="content-area" className={styles.page} aria-labelledby="staff-hero-title">
      <PageTrail />
      <StaffChapters />
      <StaffSpriteProvider>
        <div className={styles.inner}>
          <Hero />
          <CloneParade />
          <StaffRollCall />
          <FindHumanGame />
          <StaffOfficeDay />
          <ApprovalFlow />
          <DivisionScenes />
          <AwardCeremony />
          <SupportNotes />
          <Closing />
        </div>
      </StaffSpriteProvider>
      <CorpGuide page="staff" />
    </main>
  );
}
