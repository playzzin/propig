import type { ReactNode } from 'react';
import { TourHost } from '@/components/corp/tour/TourHost';

export default function CorpLayout({ children }: { children: ReactNode }) {
  return <>{children}<TourHost /></>;
}
