namespace Architecture.Policy;

public enum AgentAction { Done, FixCode, RequestHumanReview, StopCheckFailed }

public static partial class Engine
{
    // A diff exits 1 even for new warnings alone. An opaque call is not proof of an effect.
    public static AgentAction NextAction(int exit, bool confirmedError, bool needsReview) =>
        exit switch
        {
            0 when !needsReview && !confirmedError => AgentAction.Done,
            1 when confirmedError && !needsReview => AgentAction.FixCode,
            1 or 3 => AgentAction.RequestHumanReview,
            _ => AgentAction.StopCheckFailed
        };
}
