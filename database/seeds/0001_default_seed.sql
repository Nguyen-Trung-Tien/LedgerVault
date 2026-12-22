-- LedgerVault Idempotent Default Seed (0001)
-- Uses deterministic IDs and INSERT OR IGNORE so repeated executions produce zero duplicates.

INSERT OR IGNORE INTO vault_metadata (id, name, base_currency, base_currency_exponent, created_at, updated_at)
VALUES (
    '00000000-0000-7000-8000-000000000001',
    'Default Vault',
    'VND',
    0,
    '2026-01-01T00:00:00Z',
    '2026-01-01T00:00:00Z'
);

-- Essential & standard expense categories
INSERT OR IGNORE INTO categories (id, parent_id, name, kind, is_essential, icon_key, color_token, sort_order) VALUES
('cat-exp-food',      NULL, 'Ăn uống',          'EXPENSE', 1, 'Food',          'Brush.Status.Expense', 10),
('cat-exp-housing',   NULL, 'Nhà ở & Tiện ích', 'EXPENSE', 1, 'Home',          'Brush.Status.Expense', 20),
('cat-exp-transport', NULL, 'Di chuyển',        'EXPENSE', 1, 'Car',           'Brush.Status.Expense', 30),
('cat-exp-health',    NULL, 'Y tế & Bảo hiểm',  'EXPENSE', 1, 'HeartPulse',    'Brush.Status.Expense', 40),
('cat-exp-education', NULL, 'Giáo dục',         'EXPENSE', 1, 'Education',     'Brush.Status.Expense', 50),
('cat-exp-family',    NULL, 'Gia đình',         'EXPENSE', 1, 'People',        'Brush.Status.Expense', 60),
('cat-exp-shopping',  NULL, 'Mua sắm',          'EXPENSE', 0, 'ShoppingBag',   'Brush.Status.Warning', 70),
('cat-exp-entertain', NULL, 'Giải trí',         'EXPENSE', 0, 'Games',         'Brush.Status.Warning', 80),
('cat-exp-sub',       NULL, 'Đăng ký định kỳ',  'EXPENSE', 0, 'CalendarReply', 'Brush.Status.Transfer', 90),
('cat-exp-other',     NULL, 'Chi phí khác',     'EXPENSE', 0, 'More',          'Brush.Text.Secondary', 100);

-- Standard income categories
INSERT OR IGNORE INTO categories (id, parent_id, name, kind, is_essential, icon_key, color_token, sort_order) VALUES
('cat-inc-salary',    NULL, 'Lương',            'INCOME',  0, 'Money',         'Brush.Status.Income', 10),
('cat-inc-bonus',     NULL, 'Thưởng',           'INCOME',  0, 'Trophy',        'Brush.Status.Income', 20),
('cat-inc-freelance', NULL, 'Thu nhập phụ',     'INCOME',  0, 'Work',          'Brush.Status.Income', 30),
('cat-inc-invest',    NULL, 'Lợi tức đầu tư',   'INCOME',  0, 'Market',        'Brush.Status.Income', 40),
('cat-inc-other',     NULL, 'Thu nhập khác',    'INCOME',  0, 'Add',           'Brush.Status.Income', 50);

-- Baseline forecast scenario
INSERT OR IGNORE INTO forecast_scenarios (id, name, horizon_months, safety_buffer_minor, is_baseline, updated_at)
VALUES (
    'scn-baseline-0001',
    'Kịch bản cơ sở',
    6,
    0,
    1,
    '2026-01-01T00:00:00Z'
);
