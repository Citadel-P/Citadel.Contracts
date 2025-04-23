using System.Net;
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
    private const string ipRangeOrSubnetRegex = @"^(?:\d{1,3}\.){3}\d{1,3}\/(?:[0-9]|[1-2][0-9]|3[0-2])$";
    private const string gatewayAddressRegex = @"^(?:\d{1,3}\.){3}\d{1,3}$";
    private static readonly string hostOrIpRegex = string.Concat(hostnameWithPortRegex, '|', ipWithPortRegex);


    public static IRuleBuilderOptions<T, string> ValidHashId<T>(this IRuleBuilder<T, string> builder)
        => builder.NotEmpty().Length(hashIdMinLength, hashIdMaxLength).Matches(hashIdRegex).WithMessage("Must be a valid id");

    public static IRuleBuilderOptions<T, string> ValidContainerId<T>(this IRuleBuilder<T, string> builder)
        => builder.NotEmpty().Length(hashIdMinLength, hashIdMaxLength).Matches(hashIdRegex).WithMessage("Must be a valid container id");

    public static IRuleBuilderOptions<T, string> ValidHostOrIp<T>(this IRuleBuilder<T, string> builder)
        => builder.NotEmpty().Length(hashIdMinLength, hashIdMaxLength * 2).Matches(hostOrIpRegex).WithMessage("Must be a valid Ip or Hostname eg 198.172.0.1:8001");

    public static IRuleBuilderOptions<T, string> ValidNameIdentifier<T>(this IRuleBuilder<T, string> builder)
        => builder.NotEmpty().Length(idMinLength, idMaxLength).Matches(identifierRegex).WithMessage("Must be a valid name, no whitespace or special chars are allowed.");

    public static IRuleBuilderOptions<T, string> ValidIpRangeOrSubnet<T>(this IRuleBuilder<T, string> builder, 
        string errorMessage = "IpRange must be a valid CIDR notation (e.g., 172.20.10.0/24)")
        => builder.NotEmpty().Matches(ipRangeOrSubnetRegex).WithMessage(errorMessage);

    public static IRuleBuilderOptions<T, string> ValidGatewayAddress<T>(this IRuleBuilder<T, string> builder)
        => builder.NotEmpty().Matches(gatewayAddressRegex).WithMessage("Gateway must be a valid IPv4 address (e.g., 172.20.10.11)");

    public sealed class KeyPairValidator : AbstractValidator<KeyValuePair<string, string>>
    {
        public KeyPairValidator()
        {
            RuleFor(x => x).Must(pair => IsValidKeyPair(pair.Key, pair.Value))
                .WithMessage(pair => $"Invalid option: Key='{pair.Key}', Value='{pair.Value}'");
        }

        private static bool IsValidKeyPair(string key, string value)
        {
            return !string.IsNullOrWhiteSpace(key) && key.Length >= 3 &&
                   !string.IsNullOrWhiteSpace(value) && value.Length <= 120;
        }
    }

    public static bool IsGatewayInSubnet(string gateway, string subnet)
    {
        try
        {
            var subnetParts = subnet.Split('/');
            var subnetAddress = subnetParts[0];
            var prefixLength = int.Parse(subnetParts[1]);

            var subnetBytes = IPAddress.Parse(subnetAddress).GetAddressBytes();
            var gatewayBytes = IPAddress.Parse(gateway).GetAddressBytes();

            if (subnetBytes.Length != gatewayBytes.Length)
                return false;

            var mask = GetSubnetMask(prefixLength, subnetBytes.Length);

            for (int i = 0; i < subnetBytes.Length; i++)
            {
                if ((subnetBytes[i] & mask[i]) != (gatewayBytes[i] & mask[i]))
                    return false;
            }

            return true;
        }
        catch
        {
            return false; // Return false if parsing fails
        }
    }

    private static byte[] GetSubnetMask(int prefixLength, int addressLength)
    {
        var mask = new byte[addressLength];
        for (int i = 0; i < prefixLength; i++)
        {
            mask[i / 8] |= (byte)(1 << (7 - (i % 8)));
        }
        return mask;
    }

}