'use client';

import { useEffect, type ReactNode } from 'react';
import { useRouter } from 'next/navigation';
import { usePlainWebHost } from '@/hooks/usePlainWebHost';

/**
 * 그뚠웹(일반 브라우저)은 국내 증시를 더 이상 제공하지 않으므로 대시보드로 돌려보낸다.
 * 그뚠앱 관심 종목 위젯(MainActivity.MARKET_PATH)과 그뚠뎃 대시보드는 이 화면을 계속 연다.
 */
export default function MarketRoute({ children }: { children: ReactNode }) {
  const plainWeb = usePlainWebHost();
  const router = useRouter();
  useEffect(() => {
    if (plainWeb) router.replace('/propig');
  }, [plainWeb, router]);
  return plainWeb ? null : children;
}
