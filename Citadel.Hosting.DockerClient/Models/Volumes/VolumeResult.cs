namespace Hosting.DockerClient.Models.Volumes;

public sealed record VolumeResult(
    bool InUse,
    string Name,
    string Scope,
    string Driver,
    string CreatedAt,
    string Mountpoint,
    UsageData? UsageData,
    ClusterVolume? ClusterVolume,
    IDictionary<string, string> Status,
    IDictionary<string, string> Labels,
    IDictionary<string, string> Options);

public sealed record DeleteVolumeResult();

//public enum VolumeScopeType
//{
//    Single = 0,
//    Multi = 1
//}

//public enum VolumeSharingType
//{
//    None = 0,
//    ReadOnly = 1,
//    OneWriter = 2,
//    All = 3
//}

//public record VolumeSecret(string Key, string Secret);

//public record VolumeCapacityRange(long? RequiredBytes, long? LimitBytes);

//public record VolumeAccessMode(
//    VolumeScopeType Scope,
//    VolumeSharingType Sharing,
//    IReadOnlyList<VolumeSecret> Secrets,
//    VolumeCapacityRange? CapacityRange,
//    string Availability);


//public record VolumeVersion(long? Index);

//public record VolumeSpec(string Group, VolumeAccessMode? AccessMode);

//public record TopologyEntry(IReadOnlyDictionary<string, string> Labels);

//public record ClusterVolumeInfo(
//    string VolumeId,
//    long? CapacityBytes,
//    IReadOnlyDictionary<string, string> VolumeContext,
//    IReadOnlyList<TopologyEntry> AccessibleTopology);

//public record PublishStatus(
//    string NodeId,
//    string State,
//    IReadOnlyDictionary<string, string> PublishContext);

//public record ClusterVolume(
//    string Id,
//    VolumeVersion? Version,
//    DateTimeOffset CreatedAt,
//    DateTimeOffset UpdatedAt,
//    VolumeSpec? Spec,
//    ClusterVolumeInfo? Info,
//    IReadOnlyList<PublishStatus> PublishStatus);

//public record UsageData(long? Size, long? RefCount);