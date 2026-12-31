-- LedgerVault Exchange Rates & Ledger Indexes Schema (0003)
-- Append-only migration. Monetary columns strictly use INTEGER (minor units) or TEXT (invariant decimal).

-- 1. Canonical Exchange Rates table (strictly major-per-major convention: 1 quote_currency = rate_text base_currency)
CREATE TABLE IF NOT EXISTS exchange_rates (
    id TEXT PRIMARY KEY NOT NULL,
    base_currency TEXT NOT NULL,
    quote_currency TEXT NOT NULL,
    rate_text TEXT NOT NULL,
    as_of_date TEXT NOT NULL,
    source TEXT NOT NULL DEFAULT 'MANUAL'
        CHECK (source IN ('MANUAL', 'TRANSACTION', 'SYSTEM_DEFAULT')),
    created_at TEXT NOT NULL
);

CREATE INDEX IF NOT EXISTS idx_exchange_rates_pair_date
    ON exchange_rates(quote_currency, base_currency, as_of_date DESC, created_at DESC);

-- 2. Allow re-posting / re-importing previously VOIDED entries by excluding VOIDED from import_hash uniqueness
DROP INDEX IF EXISTS idx_journal_entries_import_hash;
CREATE UNIQUE INDEX IF NOT EXISTS idx_journal_entries_import_hash
    ON journal_entries(import_hash)
    WHERE import_hash IS NOT NULL AND status != 'VOIDED';

-- 3. Scale indexes for 50k-100k+ ledger queries & receipt cascade lookups
CREATE INDEX IF NOT EXISTS idx_journal_entries_date_created_status
    ON journal_entries(entry_date DESC, created_at DESC, status);

CREATE INDEX IF NOT EXISTS idx_receipts_entry_id
    ON receipts(entry_id);
