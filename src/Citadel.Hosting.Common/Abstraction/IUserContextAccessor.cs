namespace Hosting.Common.Abstraction;

public interface IUserContextAccessor
{
    IUserContext Current { get; }
}

public interface IUserContext
{
    Guid UserId { get; }
    Guid ActorId { get; }
    Hosting.Common.AuthenticatedPrincipalType PrincipalType { get; }
    Guid PrincipalResourceId { get; }
    Guid? CredentialId { get; }
    bool IsAdmin { get; }
    bool IsAuthenticated { get; }
    string[] Roles { get; }
}
