namespace Hosting.Common.Abstraction;

public interface IUserContextAccessor
{
    IUserContext Current { get; }
}

public interface IUserContext
{
    Guid UserId { get; }
    Guid ActorId { get; }
    bool IsAdmin { get; }
    bool IsAuthenticated { get; }
    string[] Roles { get; }
}