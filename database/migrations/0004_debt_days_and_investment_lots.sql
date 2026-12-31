-- LedgerVault Debt Statement/Due Days (1-31) & Investment Lots (WAC) Schema (0004)
-- Append-only migration. Monetary columns strictly use INTEGER (minor units) or TEXT (invariant decimal).

-- 1. Relax debt_profiles.statement_day & due_day CHECK constraints from 1..28 to 1..31
CREATE TABLE IF NOT EXISTS debt_profiles_v4 (
    account_id TEXT PRIMARY KEY NOT NULL REFERENCES accounts(id) ON DELETE CASCADE,
    credit_limit_minor INTEGER NOT NULL DEFAULT 0 CHECK (credit_limit_minor >= 0),
    statement_day INTEGER NOT NULL CHECK (statement_day BETWEEN 1 AND 31),
    due_day INTEGER NOT NULL CHECK (due_day BETWEEN 1 AND 31),
    annual_interest_rate_text TEXT NOT NULL DEFAULT '0',
    minimum_payment_minor INTEGER NOT NULL DEFAULT 0 CHECK (minimum_payment_minor >= 0),
    total_installments INTEGER NOT NULL DEFAULT 0 CHECK (total_installments >= 0),
    paid_installments INTEGER NOT NULL DEFAULT 0 CHECK (paid_installments >= 0),
    maturity_date TEXT NULL
);

INSERT INTO debt_profiles_v4 (
    account_id, credit_limit_minor, statement_day, due_day,
    annual_interest_rate_text, minimum_payment_minor,
    total_installments, paid_installments, maturity_date
)
SELECT
    account_id, credit_limit_minor, statement_day, due_day,
    annual_interest_rate_text, minimum_payment_minor,
    total_installments, paid_installments, maturity_date
FROM debt_profiles;

DROP TABLE debt_profiles;
ALTER TABLE debt_profiles_v4 RENAME TO debt_profiles;

-- 2. Investment Lots / Trades table for Weighted Average Cost (WAC) & Realized P&L
CREATE TABLE IF NOT EXISTS investment_trades (
    id TEXT PRIMARY KEY NOT NULL,
    account_id TEXT NOT NULL REFERENCES accounts(id) ON DELETE CASCADE,
    entry_id TEXT NULL REFERENCES journal_entries(id) ON DELETE SET NULL,
    trade_date TEXT NOT NULL,
    side TEXT NOT NULL CHECK (side IN ('BUY', 'SELL')),
    quantity_text TEXT NOT NULL,
    unit_price_minor INTEGER NOT NULL CHECK (unit_price_minor >= 0),
    fee_minor INTEGER NOT NULL DEFAULT 0 CHECK (fee_minor >= 0),
    realized_pnl_minor INTEGER NOT NULL DEFAULT 0,
    notes TEXT NULL,
    created_at TEXT NOT NULL
);

CREATE INDEX IF NOT EXISTS idx_investment_trades_account_date
    ON investment_trades(account_id, trade_date DESC, created_at DESC);
