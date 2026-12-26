'use client';

import { useAuth } from '@/contexts/AuthContext';
import { useCurrentUserAccess } from './useCurrentUserAccess';

export function usePhotoAccess() {
  const { currentUser, loading } = useAuth();
  const { access, isLoading } = useCurrentUserAccess();
  const pending = loading || isLoading;
  return {
    pending,
    allowed: Boolean(!pending && currentUser && (access.role === 'admin' || access.permissions.photoManagement)),
  };
}
