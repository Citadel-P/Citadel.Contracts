using LightResults;
using Hosting.Common.ErrorTypes;
using Google.Rpc;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Google.Protobuf.Collections;

namespace Hosting.Extensions;

public static class GrpcEndpointHandlers
{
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

        var r = new Google.Rpc.Status();
        if (error is NotFoundError)
        {
            r.Code = (int)Code.NotFound;
            r.Message = error?.Message ?? "Not Found";
        }
        else if (error is ConflictError)
        {
            r.Code = 409;
            r.Message = error?.Message ?? "Conflict";
        }
        
        else if (error is BadRequestError)
        {
            r.Code = 400;
            r.Message = "Bad request";
            r.Details.Add(Any.Pack(new Google.Rpc.BadRequest
            {
                FieldViolations = { GetValidationErros(result) }
            }));
        }
        else
        {
            r.Code = 500;
            r.Message = "Internal server error";
        }

        throw r.ToRpcException();
    }

    private static RepeatedField<BadRequest.Types.FieldViolation> GetValidationErros(IResult errors)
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
