// Anonymized AI cost entries of deleted accounts (docs/account-deletion.md). The deletion moves each reservation,
// daily budget and budget policy here; a finisher that arrives after the move settles the moved entry once.
import { createHash } from 'node:crypto';

export const AI_COST_LEDGER_COLLECTION = 'aiCostLedger';

/** Entry ID of the moved document at [sourcePath]; does not lead back to the uid or the original key on its own. */
export const aiCostLedgerId = (sourcePath: string) => createHash('sha256').update('propig-ai-cost-ledger:v1\0' + sourcePath).digest('hex');
