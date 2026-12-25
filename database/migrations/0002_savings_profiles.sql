-- LedgerVault Savings Profiles Schema (0002)
-- Append-only migration. Monetary columns strictly use INTEGER (minor units) or TEXT (invariant decimal).

CREATE TABLE IF NOT EXISTS savings_profiles (
    account_id TEXT PRIMARY KEY NOT NULL REFERENCES accounts(id) ON DELETE CASCADE,
    principal_minor INTEGER NOT NULL DEFAULT 0 CHECK (principal_minor >= 0),
    annual_rate_text TEXT NOT NULL DEFAULT '0',
    early_rate_text TEXT NOT NULL DEFAULT '0.1',
    term_months INTEGER NOT NULL DEFAULT 6 CHECK (term_months >= 0),
    start_date TEXT NOT NULL,
    maturity_date TEXT NULL,
    rollover_mode TEXT NOT NULL DEFAULT 'NONE'
        CHECK (rollover_mode IN ('NONE', 'PRINCIPAL_ONLY', 'PRINCIPAL_AND_INTEREST')),
    payout_account_id TEXT NULL REFERENCES accounts(id) ON DELETE SET NULL,
    status TEXT NOT NULL DEFAULT 'ACTIVE'
        CHECK (status IN ('ACTIVE', 'SETTLED')),
    version INTEGER NOT NULL DEFAULT 1,
    created_at TEXT NOT NULL,
    updated_at TEXT NOT NULL
);

CREATE INDEX IF NOT EXISTS idx_savings_profiles_status_maturity
    ON savings_profiles(status, maturity_date);
