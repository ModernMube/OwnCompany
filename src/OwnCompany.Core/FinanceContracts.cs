namespace OwnCompany.Core;

/// <summary>Payable is what the owner owes.</summary>
public enum BillDirection { Payable, Receivable }

/// <summary>Tax stands for anything owed to the state, those often have no number and sometimes not even an amount yet.</summary>
public enum BillKind { Invoice, Tax }

/// <summary>Cancelled ones stay in the books, only out of sight.</summary>
public enum BillState { Open, Paid, Cancelled }

/// <summary>One line in Zsuzsa's books. RegistryNo is the document it was read from, null if somebody just told us about it.</summary>
public record Bill(
    long Id,
    BillDirection Direction,
    BillKind Kind,
    string Partner,
    string Number,
    decimal? Amount,
    string Currency,
    DateOnly? Issued,
    DateOnly? Due,
    BillState State,
    DateOnly? PaidAt,
    string? RegistryNo,
    string Note);

/// <summary>What can be typed in or corrected on a bill.</summary>
public record BillEdit(BillDirection Direction, BillKind Kind, string Partner, string Number,
    decimal? Amount, string Currency, DateOnly? Issued, DateOnly? Due, string Note);

/// <summary>PaidAt only matters for Paid, null means today.</summary>
public record BillMove(BillState State, DateOnly? PaidAt = null);
