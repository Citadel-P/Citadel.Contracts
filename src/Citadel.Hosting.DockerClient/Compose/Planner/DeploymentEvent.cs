namespace Hosting.DockerClient.Compose.Planner;

public abstract record DeploymentEvent(string StepId, DateTime Timestamp = default)
{
    public DateTime Time { get; init; } = Timestamp == default ? DateTime.UtcNow : Timestamp;
}
public sealed record StepStartedEvent(string StepId, string Description) : DeploymentEvent(StepId);
public sealed record StepProgressEvent(string StepId, string Message, double? Percent = null) : DeploymentEvent(StepId);
public sealed record StepCompletedEvent(string StepId, string? Message = null, string? ResourceId = null) : DeploymentEvent(StepId);
public sealed record StepFailedEvent(string StepId, string Error) : DeploymentEvent(StepId);
public sealed record PullProgressEvent(string StepId, string Image, string? Id, string? Status, string? ProgressMessage, ImagePullProgress? PullProgress) : DeploymentEvent(StepId);
public sealed record ImagePullProgress(string? Units, long? Current, long? Total, long? Start);