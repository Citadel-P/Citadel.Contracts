namespace Hosting.Common.Pipelines.Interfaces;

public interface IPermissionMetadataProvider
{
    IReadOnlyList<string> GetPermissionsFor(Type type);
}
