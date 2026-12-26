namespace OwnCompany.Core;

public enum BillDirection { Payable, Receivable }

/// <summary>Tax stands for anything owed to the state, those often have no number and sometimes not even an amount yet.</summary>
public enum BillKind { Invoice, Tax }

public enum BillState { Open, Paid, Cancelled }

/// <summary>One line in Zsuzsa's books. RegistryNo is the document it was read from, null if somebody just told us about it.</summary>
public record Bill(long Id, BillDirection Direction, BillKind Kind, string Partner, string Number, decimal? Amount, string Currency, DateOnly? Issued, DateOnly? Due, BillState State, DateOnly? PaidAt, string? RegistryNo, string Note);

public record BillEdit(BillDirection Direction, BillKind Kind, string Partner, string Number, decimal? Amount, string Currency, DateOnly? Issued, DateOnly? Due, string Note);

/// <summary>PaidAt only matters for Paid, null means today.</summary>
public record BillMove(BillState State, DateOnly? PaidAt = null);
