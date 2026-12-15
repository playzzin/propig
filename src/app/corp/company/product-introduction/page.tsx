import ProductCatalogExperience from '@/components/corp/ProductCatalogExperience';
import './product-introduction.css';
import { corpMetadata } from '@/lib/corpMetadata';

export const metadata = corpMetadata('/corp/company/product-introduction');

export default function CompanyProductIntroductionPage() {
  return <ProductCatalogExperience />;
}
