using LightResults;
using Hosting.Common.ErrorTypes;
using Google.Rpc;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Google.Protobuf.Collections;

namespace Hosting.Extensions;

public static class GrpcEndpointHandlers
{
    private static readonly Dictionary<System.Type, (Code Code, string DefaultMessage)> ErrorStatusCodes = new()
    {
        { typeof(NotFoundError), (Code.NotFound, "Not Found") },
        { typeof(ConflictError), (Code.AlreadyExists, "Conflict") },
        { typeof(BadRequestError), (Code.InvalidArgument, "Bad request") },
        { typeof(ForbiddenError), (Code.PermissionDenied, "Permission denied") },
        { typeof(InternalServerError), (Code.Internal, "Internal Error") }
    };

    public static Empty? HandleResultForNoContent<T>(Result result) where T : class
    {
        if (result.IsSuccess())
        {
            return new Empty();
        }
        else
        {
            HandleFailure(result);
            return default;
        }
    }

    public static TView? HandleResult<TModel, TView>(Result<TModel> result, Func<TModel, TView> mapper)
        where TModel : class
    {
        if (result.IsSuccess(out var value))
        {
            return mapper(value);
        }
        else
        {
            HandleFailure(result);
            return default;
        }
    }

    private static void HandleFailure(IResult result)
    {
        _ = result.IsFailure(out var error);

        var rpcStatus = new Google.Rpc.Status();
        if (error != null && ErrorStatusCodes.TryGetValue(error.GetType(), out var errorInfo))
        {
            rpcStatus.Code = (int)errorInfo.Code;
            rpcStatus.Message = error?.Message ?? errorInfo.DefaultMessage;

            if (error is BadRequestError)
            {
                rpcStatus.Details.Add(Any.Pack(new BadRequest
                {
                    FieldViolations = { GetValidationErrors(result) }
                }));
            }
        }
        else
        {
            rpcStatus.Code = 500;
            rpcStatus.Message = "Internal server error";
        }

        throw rpcStatus.ToRpcException();
    }

    private static RepeatedField<BadRequest.Types.FieldViolation> GetValidationErrors(IResult errors)
    {
        var result = new RepeatedField<BadRequest.Types.FieldViolation>();
        foreach (var error in errors?.Errors ?? [])
        {
            if (error.Metadata.Count == 0)
            {
                result.Add(new BadRequest.Types.FieldViolation
                {
                    Field = "0",
                    Description = error.Message
                });
                break;
            }
            foreach (var err in error.Metadata)
            {
                if (err.Value is string[] errs)
                {
                    result.Add(new BadRequest.Types.FieldViolation
                    {
                        Field = err.Key,
                        Description = errs[0]
                    });
                }
            }
        }

        return result;
    }
}