namespace OwnCompany.Core;

/// <summary>One limit of the Claude plan. Used goes from 0 to 1.</summary>
public record PlanWindow(double Used, DateTime? ResetsAt);

/// <summary>How much of the plan is gone. Until TightUntil only urgent work gets started, null means there's room for everything.</summary>
public record QuotaStatus(PlanWindow? FiveHour, PlanWindow? Weekly, DateTime? TightUntil);
