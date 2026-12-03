// Anonymized AI cost entries of deleted accounts (docs/account-deletion.md). The deletion moves each reservation,
// daily budget and budget policy here; a finisher that arrives after the move settles the moved entry once.
import { createHash } from 'node:crypto';

export const AI_COST_LEDGER_COLLECTION = 'aiCostLedger';

/** Entry ID of the moved document at [sourcePath]; does not lead back to the uid or the original key on its own. */
export const aiCostLedgerId = (sourcePath: string) => createHash('sha256').update('propig-ai-cost-ledger:v1\0' + sourcePath).digest('hex');

/**
 * Durable clean-up records for generated content a finisher writes outside its final transaction (result chunks under
 * the reservation, the gzip result file). Written before the content, removed when the content is kept by the
 * reservation or removed again. A record left by a failed or killed process is finished by the hourly account
 * deletion maintenance (`cleanupAbandonedResults`). Holds the reservation path and the file path only, no uid.
 */
export const AI_RESULT_CLEANUPS_COLLECTION = 'aiResultCleanups';
export const aiResultCleanupId = (reservationPath: string) =>
  createHash('sha256').update('propig-ai-result-cleanup:v1\0' + reservationPath).digest('hex');
