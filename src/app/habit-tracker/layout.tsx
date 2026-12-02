import type { ReactNode } from 'react';
import { HabitTrackerViews } from '@/components/habits/HabitTrackerRoute';

// 기록·통계·관리·설명서 share one mounted habit tracker. Their URLs stay as deep links.
export default function HabitTrackerLayout({ children }: { children: ReactNode }) {
  return <HabitTrackerViews>{children}</HabitTrackerViews>;
}
