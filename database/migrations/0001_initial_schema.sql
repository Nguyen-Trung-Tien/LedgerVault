-- LedgerVault Initial Schema (0001)
-- Append-only migration. Monetary columns strictly use INTEGER (minor units) or TEXT (invariant decimal).

CREATE TABLE IF NOT EXISTS vault_metadata (
    id TEXT PRIMARY KEY NOT NULL,
    name TEXT NOT NULL,
    base_currency TEXT NOT NULL DEFAULT 'VND' CHECK (base_currency IN ('VND', 'USD')),
    base_currency_exponent INTEGER NOT NULL DEFAULT 0 CHECK (base_currency_exponent IN (0, 2)),
    created_at TEXT NOT NULL,
    updated_at TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS accounts (
    id TEXT PRIMARY KEY NOT NULL,
    name TEXT NOT NULL,
    type TEXT NOT NULL CHECK (type IN ('ASSET', 'LIABILITY', 'EQUITY', 'INCOME', 'EXPENSE')),
    sub_type TEXT NOT NULL CHECK (sub_type IN ('CASH', 'BANK', 'CREDIT_CARD', 'SAVINGS', 'INVESTMENT', 'GOLD', 'LOAN')),
    currency TEXT NOT NULL DEFAULT 'VND' CHECK (currency IN ('VND', 'USD')),
    currency_exponent INTEGER NOT NULL DEFAULT 0 CHECK (currency_exponent IN (0, 2)),
    is_liquid INTEGER NOT NULL DEFAULT 0 CHECK (is_liquid IN (0, 1)),
    is_archived INTEGER NOT NULL DEFAULT 0 CHECK (is_archived IN (0, 1)),
    version INTEGER NOT NULL DEFAULT 1,
    created_at TEXT NOT NULL,
    updated_at TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS categories (
    id TEXT PRIMARY KEY NOT NULL,
    parent_id TEXT NULL REFERENCES categories(id) ON DELETE RESTRICT,
    name TEXT NOT NULL,
    kind TEXT NOT NULL CHECK (kind IN ('INCOME', 'EXPENSE')),
    is_essential INTEGER NOT NULL DEFAULT 0 CHECK (is_essential IN (0, 1)),
    icon_key TEXT NULL,
    color_token TEXT NULL,
    sort_order INTEGER NOT NULL DEFAULT 0
);

CREATE TABLE IF NOT EXISTS import_templates (
    id TEXT PRIMARY KEY NOT NULL,
    name TEXT NOT NULL UNIQUE,
    delimiter TEXT NOT NULL,
    encoding TEXT NOT NULL,
    date_format TEXT NOT NULL,
    decimal_separator TEXT NOT NULL,
    column_map_json TEXT NOT NULL,
    skip_header_rows INTEGER NOT NULL DEFAULT 1
);

CREATE TABLE IF NOT EXISTS import_batches (
    id TEXT PRIMARY KEY NOT NULL,
    template_id TEXT NOT NULL REFERENCES import_templates(id) ON DELETE RESTRICT,
    source_file_name TEXT NOT NULL,
    source_file_sha256 TEXT NOT NULL,
    total_rows INTEGER NOT NULL DEFAULT 0,
    imported_rows INTEGER NOT NULL DEFAULT 0,
    skipped_duplicates INTEGER NOT NULL DEFAULT 0,
    error_rows INTEGER NOT NULL DEFAULT 0,
    imported_at TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS recurring_rules (
    id TEXT PRIMARY KEY NOT NULL,
    name TEXT NOT NULL,
    frequency TEXT NOT NULL CHECK (frequency IN ('WEEKLY', 'MONTHLY', 'QUARTERLY', 'YEARLY')),
    interval_count INTEGER NOT NULL DEFAULT 1 CHECK (interval_count >= 1),
    day_of_month INTEGER NOT NULL DEFAULT 1 CHECK (day_of_month BETWEEN 1 AND 31),
    next_due_date TEXT NOT NULL,
    remind_days_before INTEGER NOT NULL DEFAULT 3,
    entry_template_json TEXT NOT NULL,
    is_active INTEGER NOT NULL DEFAULT 1 CHECK (is_active IN (0, 1)),
    version INTEGER NOT NULL DEFAULT 1
);

CREATE TABLE IF NOT EXISTS journal_entries (
    id TEXT PRIMARY KEY NOT NULL,
    entry_date TEXT NOT NULL,
    description TEXT NOT NULL,
    status TEXT NOT NULL CHECK (status IN ('DRAFT', 'POSTED', 'RECONCILED', 'REVERSED', 'VOIDED')),
    entry_type TEXT NOT NULL CHECK (entry_type IN ('STANDARD', 'TRANSFER', 'SPLIT', 'OPENING', 'REVERSAL', 'ADJUSTMENT')),
    reversed_entry_id TEXT NULL REFERENCES journal_entries(id) ON DELETE RESTRICT,
    import_batch_id TEXT NULL REFERENCES import_batches(id) ON DELETE SET NULL,
    recurring_rule_id TEXT NULL REFERENCES recurring_rules(id) ON DELETE SET NULL,
    import_hash TEXT NULL,
    notes TEXT NULL,
    version INTEGER NOT NULL DEFAULT 1,
    created_at TEXT NOT NULL,
    updated_at TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS journal_lines (
    id TEXT PRIMARY KEY NOT NULL,
    entry_id TEXT NOT NULL REFERENCES journal_entries(id) ON DELETE CASCADE,
    account_id TEXT NOT NULL REFERENCES accounts(id) ON DELETE RESTRICT,
    category_id TEXT NULL REFERENCES categories(id) ON DELETE SET NULL,
    direction TEXT NOT NULL CHECK (direction IN ('DEBIT', 'CREDIT')),
    amount_minor INTEGER NOT NULL CHECK (amount_minor >= 0),
    currency TEXT NOT NULL CHECK (currency IN ('VND', 'USD')),
    base_amount_minor INTEGER NOT NULL CHECK (base_amount_minor >= 0),
    exchange_rate_snapshot TEXT NOT NULL DEFAULT '1',
    memo TEXT NULL
);

CREATE TABLE IF NOT EXISTS budget_envelopes (
    id TEXT PRIMARY KEY NOT NULL,
    month_key TEXT NOT NULL,
    category_id TEXT NOT NULL REFERENCES categories(id) ON DELETE RESTRICT,
    allocated_minor INTEGER NOT NULL DEFAULT 0 CHECK (allocated_minor >= 0),
    rollover_enabled INTEGER NOT NULL DEFAULT 0 CHECK (rollover_enabled IN (0, 1)),
    rollover_carry_minor INTEGER NOT NULL DEFAULT 0,
    version INTEGER NOT NULL DEFAULT 1
);

CREATE TABLE IF NOT EXISTS debt_profiles (
    account_id TEXT PRIMARY KEY NOT NULL REFERENCES accounts(id) ON DELETE CASCADE,
    credit_limit_minor INTEGER NOT NULL DEFAULT 0 CHECK (credit_limit_minor >= 0),
    statement_day INTEGER NOT NULL CHECK (statement_day BETWEEN 1 AND 28),
    due_day INTEGER NOT NULL CHECK (due_day BETWEEN 1 AND 28),
    annual_interest_rate_text TEXT NOT NULL DEFAULT '0',
    minimum_payment_minor INTEGER NOT NULL DEFAULT 0 CHECK (minimum_payment_minor >= 0),
    total_installments INTEGER NOT NULL DEFAULT 0 CHECK (total_installments >= 0),
    paid_installments INTEGER NOT NULL DEFAULT 0 CHECK (paid_installments >= 0),
    maturity_date TEXT NULL
);

CREATE TABLE IF NOT EXISTS asset_valuations (
    id TEXT PRIMARY KEY NOT NULL,
    account_id TEXT NOT NULL REFERENCES accounts(id) ON DELETE CASCADE,
    valuation_date TEXT NOT NULL,
    quantity_text TEXT NOT NULL DEFAULT '1',
    unit_price_minor INTEGER NOT NULL DEFAULT 0 CHECK (unit_price_minor >= 0),
    total_value_minor INTEGER NOT NULL DEFAULT 0 CHECK (total_value_minor >= 0),
    source TEXT NOT NULL CHECK (source IN ('MANUAL', 'MATURITY_CALC'))
);

CREATE TABLE IF NOT EXISTS auto_rules (
    id TEXT PRIMARY KEY NOT NULL,
    name TEXT NOT NULL,
    priority INTEGER NOT NULL DEFAULT 100,
    match_field TEXT NOT NULL CHECK (match_field IN ('DESCRIPTION', 'REF_CODE', 'AMOUNT')),
    match_operator TEXT NOT NULL CHECK (match_operator IN ('CONTAINS', 'EQUALS', 'REGEX', 'RANGE')),
    match_pattern TEXT NOT NULL,
    target_category_id TEXT NOT NULL REFERENCES categories(id) ON DELETE RESTRICT,
    target_tags_json TEXT NULL,
    is_enabled INTEGER NOT NULL DEFAULT 1 CHECK (is_enabled IN (0, 1))
);

CREATE TABLE IF NOT EXISTS receipts (
    id TEXT PRIMARY KEY NOT NULL,
    entry_id TEXT NOT NULL REFERENCES journal_entries(id) ON DELETE CASCADE,
    relative_path TEXT NOT NULL,
    original_mime TEXT NOT NULL,
    original_size_bytes INTEGER NOT NULL CHECK (original_size_bytes >= 0),
    stored_size_bytes INTEGER NOT NULL CHECK (stored_size_bytes >= 0),
    sha256 TEXT NOT NULL,
    is_encrypted INTEGER NOT NULL DEFAULT 1 CHECK (is_encrypted IN (0, 1)),
    created_at TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS forecast_scenarios (
    id TEXT PRIMARY KEY NOT NULL,
    name TEXT NOT NULL,
    horizon_months INTEGER NOT NULL DEFAULT 6 CHECK (horizon_months IN (3, 6, 12)),
    safety_buffer_minor INTEGER NOT NULL DEFAULT 0 CHECK (safety_buffer_minor >= 0),
    is_baseline INTEGER NOT NULL DEFAULT 0 CHECK (is_baseline IN (0, 1)),
    updated_at TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS scenario_items (
    id TEXT PRIMARY KEY NOT NULL,
    scenario_id TEXT NOT NULL REFERENCES forecast_scenarios(id) ON DELETE CASCADE,
    name TEXT NOT NULL,
    kind TEXT NOT NULL CHECK (kind IN ('INCOME', 'EXPENSE', 'INSTALLMENT')),
    amount_minor INTEGER NOT NULL CHECK (amount_minor >= 0),
    start_month TEXT NOT NULL,
    duration_months INTEGER NOT NULL CHECK (duration_months >= 1)
);

CREATE TABLE IF NOT EXISTS audit_logs (
    id TEXT PRIMARY KEY NOT NULL,
    occurred_at TEXT NOT NULL,
    event_code TEXT NOT NULL,
    entity_type TEXT NOT NULL,
    entity_id TEXT NULL,
    metadata_json TEXT NULL
);

CREATE TABLE IF NOT EXISTS schema_migrations (
    version INTEGER PRIMARY KEY NOT NULL,
    name TEXT NOT NULL,
    applied_at TEXT NOT NULL,
    checksum_sha256 TEXT NOT NULL
);

-- Performance indexes (SLA < 120ms on 50k rows)
CREATE INDEX IF NOT EXISTS idx_journal_entries_date_status
    ON journal_entries(entry_date DESC, status);

CREATE UNIQUE INDEX IF NOT EXISTS idx_journal_entries_import_hash
    ON journal_entries(import_hash) WHERE import_hash IS NOT NULL;

CREATE INDEX IF NOT EXISTS idx_journal_lines_entry
    ON journal_lines(entry_id);

CREATE INDEX IF NOT EXISTS idx_journal_lines_account
    ON journal_lines(account_id, category_id);

CREATE UNIQUE INDEX IF NOT EXISTS idx_budget_month_category
    ON budget_envelopes(month_key, category_id);

CREATE INDEX IF NOT EXISTS idx_asset_valuations_acc_date
    ON asset_valuations(account_id, valuation_date DESC);

CREATE INDEX IF NOT EXISTS idx_audit_logs_occurred
    ON audit_logs(occurred_at DESC);

-- Append-only protection triggers for audit_logs
CREATE TRIGGER IF NOT EXISTS trg_audit_logs_no_update
BEFORE UPDATE ON audit_logs
BEGIN
    SELECT RAISE(ABORT, 'audit_logs is append-only');
END;

CREATE TRIGGER IF NOT EXISTS trg_audit_logs_no_delete
BEFORE DELETE ON audit_logs
BEGIN
    SELECT RAISE(ABORT, 'audit_logs is append-only');
END;
