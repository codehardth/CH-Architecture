using static Step;

public enum Fault { None, OutOfStock, Decline, ReleaseOnce, RefundOnce, BothOnce }
public enum Step
{
    Start, StockReply, PaymentReply, ReleaseReply, RefundReply,
    Deadline, EarlyTimer, ScheduledTimer, Retry, Restart, ForeignPayment,
    RepeatCharge, RepeatRelease, RepeatRefund, StaleFailure,
    HoldPayment, HoldDeadline, ResumeHeld
}

public sealed record Scenario(string Name, string Operations, Step[] Steps, string Expected, string Reason,
    Rule Rule = Rule.Guarded, Fault Fault = Fault.None)
{
    public static readonly Scenario[] All =
    [
        new("confirmed", "RC", [StockReply, PaymentReply], "Pass", "Sale"),
        new("out-of-stock", "R", [StockReply], "Pass", "Balanced", Fault: Fault.OutOfStock),
        new("declined", "RCL", [StockReply, PaymentReply, ReleaseReply], "Pass", "Balanced", Fault: Fault.Decline),
        new("early-timer", "RC", [StockReply, EarlyTimer, PaymentReply], "Pass", "Sale"),
        new("timer-after-sale", "RC", [StockReply, PaymentReply, Deadline, Deadline], "Pass", "Sale"),
        new("late-reservation", "RL", [Deadline, StockReply, ReleaseReply], "Pass", "Balanced"),
        new("late-out-of-stock", "R", [Deadline, StockReply], "Pass", "Balanced", Fault: Fault.OutOfStock),
        new("late-decline", "RCL", [StockReply, Deadline, ReleaseReply, PaymentReply], "Pass", "Balanced", Fault: Fault.Decline),
        new("late-capture", "RCLF", [StockReply, Deadline, ReleaseReply, PaymentReply, RefundReply], "Pass", "Balanced"),
        new("reverse-compensations", "RCLF", [StockReply, Deadline, PaymentReply, RefundReply, ReleaseReply], "Pass", "Balanced"),
        new("scheduled-timeout", "RCLF", [StockReply, ScheduledTimer, PaymentReply, ReleaseReply, RefundReply], "Pass", "Balanced"),
        new("deadline-beats-capture", "RCLF", [StockReply, HoldPayment, Deadline, ResumeHeld, ReleaseReply, RefundReply],
            "Pass", "Balanced"),
        new("capture-beats-deadline", "RC", [StockReply, HoldDeadline, PaymentReply, ResumeHeld], "Pass", "Sale"),
        new("duplicate-replies", "RC", [StockReply, StockReply, PaymentReply, PaymentReply], "Pass", "Sale"),
        new("duplicate-timeouts", "RCLF", [StockReply, Deadline, Deadline, PaymentReply, PaymentReply,
            ReleaseReply, RefundReply, Deadline, RefundReply], "Pass", "Balanced"),
        new("redelivered-charge", "RCC", [StockReply, RepeatCharge, PaymentReply], "Pass", "Sale"),
        new("redelivered-compensations", "RCLFLF", [StockReply, Deadline, PaymentReply, RepeatRelease,
            RepeatRefund, RefundReply, ReleaseReply], "Pass", "Balanced"),
        new("restart-before-reply", "RCLF", [StockReply, Restart, Deadline, ReleaseReply, PaymentReply, RefundReply], "Pass", "Balanced"),
        new("refund-retry", "RCLFF", [StockReply, Deadline, PaymentReply, ReleaseReply, RefundReply,
            Retry, RefundReply], "Pass", "Balanced", Fault: Fault.RefundOnce),
        new("release-retry", "RLL", [Deadline, StockReply, ReleaseReply, Retry, ReleaseReply], "Pass", "Balanced", Fault: Fault.ReleaseOnce),
        new("both-compensations-retry", "RCLFLF", [StockReply, Deadline, PaymentReply, ReleaseReply, RefundReply,
            Retry, Retry, ReleaseReply, RefundReply], "Pass", "Balanced", Fault: Fault.BothOnce),
        new("stale-refund-failure", "RCLFF", [StockReply, Deadline, PaymentReply, ReleaseReply,
            RefundReply, Retry, StaleFailure, RefundReply], "Pass", "Balanced", Fault: Fault.RefundOnce),
        new("stale-release-failure", "RLL", [Deadline, StockReply, ReleaseReply, Retry, StaleFailure,
            ReleaseReply], "Pass", "Balanced", Fault: Fault.ReleaseOnce),
        new("foreign-reply", "RCL", [StockReply, ForeignPayment, PaymentReply, ReleaseReply], "Pass", "Balanced", Fault: Fault.Decline),
        new("unknown-payment", "RCL", [StockReply, Deadline, ReleaseReply], "Review", "AwaitingReply"),
        new("refund-unresolved", "RCLF", [StockReply, Deadline, PaymentReply, ReleaseReply, RefundReply],
            "Review", "CompensationFailed", Fault: Fault.RefundOnce),
        new("release-unresolved", "RL", [Deadline, StockReply, ReleaseReply],
            "Review", "CompensationFailed", Fault: Fault.ReleaseOnce),
        new("timeout-is-decline", "RCL", [StockReply, Deadline, ReleaseReply, PaymentReply],
            "Block", "MoneyRetained", Rule.AssumeDecline),
        new("forget-release", "RC", [StockReply, PaymentReply], "Block", "StockRetained", Rule.SkipRelease, Fault.Decline),
        new("forget-refund", "RCL", [StockReply, Deadline, ReleaseReply, PaymentReply], "Block", "MoneyRetained", Rule.SkipRefund),
        new("reopen-on-late-capture", "RCL", [StockReply, Deadline, ReleaseReply, PaymentReply],
            "Block", "Reopened", Rule.Reopen),
        new("double-charge", "RCC", [StockReply, RepeatCharge, PaymentReply], "Block", "RepeatedCharge", Rule.RepeatEffects),
        new("double-release", "RLL", [Deadline, StockReply, RepeatRelease, ReleaseReply],
            "Block", "RepeatedRelease", Rule.RepeatEffects),
        new("double-refund", "RCLFF", [StockReply, Deadline, PaymentReply, RepeatRefund, RefundReply, ReleaseReply],
            "Block", "RepeatedRefund", Rule.RepeatEffects),
        new("unfenced-retry", "RCLFF", [StockReply, Deadline, PaymentReply, ReleaseReply, RefundReply,
            Retry, StaleFailure, RefundReply], "Block", "LostConfirmation", Rule.Unfenced, Fault.RefundOnce),
        new("unfenced-release-retry", "RLL", [Deadline, StockReply, ReleaseReply, Retry, StaleFailure,
            ReleaseReply], "Block", "LostConfirmation", Rule.Unfenced, Fault.ReleaseOnce),
        new("wrong-checkout", "RC", [StockReply, ForeignPayment], "Block", "UnbackedSale", Rule.AcceptForeign, Fault.Decline)
    ];
}
