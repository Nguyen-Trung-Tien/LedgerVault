namespace LedgerVault.Domain.Enums;

public enum AccountType
{
    Asset,
    Liability,
    Equity,
    Income,
    Expense
}

public enum AccountSubType
{
    Cash,
    Bank,
    CreditCard,
    Savings,
    Investment,
    Gold,
    Loan
}

public enum CategoryKind
{
    Income,
    Expense
}

public enum EntryStatus
{
    Draft,
    Posted,
    Reconciled,
    Reversed,
    Voided
}

public enum EntryType
{
    Standard,
    Transfer,
    Split,
    Opening,
    Reversal,
    Adjustment
}

public enum LineDirection
{
    Debit,
    Credit
}

public enum RecurringFrequency
{
    Weekly,
    Monthly,
    Quarterly,
    Yearly
}

public enum MatchField
{
    Description,
    RefCode,
    Amount
}

public enum MatchOperator
{
    Contains,
    Equals,
    Regex,
    Range
}

public enum ValuationSource
{
    Manual,
    MaturityCalc
}

public enum ScenarioItemKind
{
    Income,
    Expense,
    Installment
}
