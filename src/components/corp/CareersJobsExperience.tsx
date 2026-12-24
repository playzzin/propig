'use client';

import styled from 'styled-components';
import type { CorpPageDefinition } from '@/constants/corpPages';
import { CorpGuide } from '@/components/corp/CorpGuide';
import { PageTrail, useMotionPage } from './motion/Motion';
import CareersGddooniBoard from './CareersGddooniBoard';

interface CareersJobsExperienceProps {
  page: CorpPageDefinition;
}

export function CareersJobsExperience({ page: _page }: CareersJobsExperienceProps) {
  const page = useMotionPage();
  return (
    <Page ref={page} id="content-area" aria-labelledby="careers-title">
      <PageTrail cast="careers" />
      <CareersGddooniBoard />
      <CorpGuide page="jobs" />
    </Page>
  );
}

const Page = styled.main`
  min-width: 0;
  color: #15352d;
  background: #f6f4ed;
`;
