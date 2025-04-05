using FluentValidation;

namespace Hosting.Common;

public static partial class Validators
{
    private const int idMinLength = 3;
    private const int idMaxLength = 24;
    private const int hashIdMinLength = 12;
    private const int hashIdMaxLength = 71;
    private const string hashIdRegex = "^[a-z0-9:]+$";
    private const string identifierRegex = "^[a-zA-Z0-9-]+$";
    public const string UrlRegex = "[(http(s)?):\\/\\/(www\\.)?a-zA-Z0-9@:%._\\+~#=]{2,256}\\.[a-z]{2,6}\\b([-a-zA-Z0-9@:%_\\+.~#?&//=]*)";
    private const string hostnameWithPortRegex = "^(([a-zA-Z0-9]|[a-zA-Z0-9][a-zA-Z0-9-]*[a-zA-Z0-9]).)*([A-Za-z0-9]|[A-Za-z0-9][A-Za-z0-9-]*[A-Za-z0-9]):[0-9]+$";
    private const string ipWithPortRegex = "^(([0-9]|[1-9][0-9]|1[0-9]{2}|2[0-4][0-9]|25[0-5]).){3}([0-9]|[1-9][0-9]|1[0-9]{2}|2[0-4][0-9]|25[0-5]):[0-9]+$";
    private static readonly string hostOrIpRegex = string.Concat(hostnameWithPortRegex, '|', ipWithPortRegex);


    public static IRuleBuilderOptions<T, string> ValidHashId<T>(this IRuleBuilder<T, string> builder)
        => builder.NotEmpty().Length(hashIdMinLength, hashIdMaxLength).Matches(hashIdRegex).WithMessage("Must be a valid id");

    public static IRuleBuilderOptions<T, string> ValidContainerId<T>(this IRuleBuilder<T, string> builder)
        => builder.NotEmpty().Length(hashIdMinLength, hashIdMaxLength).Matches(hashIdRegex).WithMessage("Must be a valid container id");

    public static IRuleBuilderOptions<T, string> ValidHostOrIp<T>(this IRuleBuilder<T, string> builder)
        => builder.NotEmpty().Length(hashIdMinLength, hashIdMaxLength * 2).Matches(hostOrIpRegex).WithMessage("Must be a valid Ip or Hostname eg 198.172.0.1:8001");

    public static IRuleBuilderOptions<T, string> ValidNameIdentifier<T>(this IRuleBuilder<T, string> builder)
        => builder.NotEmpty().Length(idMinLength, idMaxLength).Matches(identifierRegex).WithMessage("Must be a valid name, no whitespace or special chars are allowed.");
}