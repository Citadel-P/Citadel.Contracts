using FluentValidation;

namespace Hosting.Common;

public static partial class Validators
{
    private const int idMinLength = 3;
    private const int idMaxLength = 24;
    private const int containerIdMinLength = 12;
    private const int containerIdMaxLength = 64;
    private const string containerIdRegex = "^[a-z0-9]+$";
    private const string identifierRegex = "^[a-zA-Z0-9-]+$";
    private const string hostnameWithPortRegex = "^(([a-zA-Z0-9]|[a-zA-Z0-9][a-zA-Z0-9-]*[a-zA-Z0-9]).)*([A-Za-z0-9]|[A-Za-z0-9][A-Za-z0-9-]*[A-Za-z0-9]):[0-9]+$";
    private const string ipWithPortRegex = "^(([0-9]|[1-9][0-9]|1[0-9]{2}|2[0-4][0-9]|25[0-5]).){3}([0-9]|[1-9][0-9]|1[0-9]{2}|2[0-4][0-9]|25[0-5]):[0-9]+$";
    private static string hostOrIpRegex = string.Concat(hostnameWithPortRegex, '|', ipWithPortRegex);

    public static IRuleBuilderOptions<T, string> ValidContainerId<T>(this IRuleBuilder<T, string> builder)
        => builder.NotEmpty().Length(containerIdMinLength, containerIdMaxLength).Matches(containerIdRegex).WithMessage("Must be a valid container id");

    public static IRuleBuilderOptions<T, string> ValidHostOrIp<T>(this IRuleBuilder<T, string> builder)
        => builder.NotEmpty().Length(containerIdMinLength, containerIdMaxLength * 2).Matches(hostOrIpRegex).WithMessage("Must be a valid Ip or Hostname eg 198.172.0.1:8001");

    public static IRuleBuilderOptions<T, string> ValidNameIdentifier<T>(this IRuleBuilder<T, string> builder)
        => builder.NotEmpty().Length(idMinLength, idMaxLength).Matches(identifierRegex).WithMessage("Must be a valid name, no whitespace or special chars are allowed.");
}