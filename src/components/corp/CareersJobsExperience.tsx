'use client';

import styled from 'styled-components';
import type { CorpPageDefinition } from '@/constants/corpPages';
import CareersGddooniBoard from './CareersGddooniBoard';

interface CareersJobsExperienceProps {
  page: CorpPageDefinition;
}

export function CareersJobsExperience({ page: _page }: CareersJobsExperienceProps) {
  return (
    <Page id="content-area" aria-labelledby="careers-title">
      <CareersGddooniBoard />
    </Page>
  );
}

const Page = styled.main`
  min-width: 0;
  color: #15352d;
  background: #f6f4ed;
`;
