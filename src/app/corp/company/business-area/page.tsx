import type { Metadata } from 'next';
import Link from 'next/link';
import { corpMetadata } from '@/lib/corpMetadata';

const destination = '/corp/company/product-introduction';

export const metadata: Metadata = {
  ...corpMetadata(destination),
  robots: { index: false },
};

export default function CompanyBusinessAreaPage() {
  return (
    <>
      <meta httpEquiv="refresh" content={`0;url=${destination}`} />
      <p>
        제품소개로 이동 중… <Link href={destination} replace>제품소개 바로가기</Link>
      </p>
    </>
  );
}
