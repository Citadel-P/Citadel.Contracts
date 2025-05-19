namespace Hosting.Common.Pipelines;

public interface IPermissionMetadataProvider
{
    IReadOnlyList<string> GetPermissionsFor(Type type);
}
