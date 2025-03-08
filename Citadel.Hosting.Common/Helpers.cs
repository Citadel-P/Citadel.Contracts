using System.Security.Cryptography;
using System.Text.Json.Serialization;
using System.Text.Json;
using Hosting.Common.Converters;

namespace Hosting.Common;

public static class Helpers
{
    /// <summary>
    /// Gets the jwt signing key from the specified file
    /// </summary>
    /// <remarks>The jwt key is stored in the volume with no encryption</remarks>
    public static string GetJwtSecretFromFile(string jwtFilePath = Constants.JwtFilePath)
    {
        string jwtKey;
        if (File.Exists(jwtFilePath))
        {
            char[] buffer = new char[128];
            using StreamReader reader = new(jwtFilePath);

            int bytesRead = reader.Read(buffer, 0, buffer.Length);
            jwtKey = new string(buffer, 0, bytesRead);
        }
        else
        {
            jwtKey = CreateRandomKey();
            using StreamWriter writer = new(jwtFilePath);
            writer.Write(jwtKey);
        }

        return jwtKey;
    }

    private static string CreateRandomKey()
    {
        var salt = new byte[94];

        using (var rng = RandomNumberGenerator.Create())
        {
            rng.GetBytes(salt);
        }
        return Convert.ToBase64String(salt);
    }

    public static readonly JsonSerializerOptions CommonJsonOptions = DefaultJsonOptions();
    private static JsonSerializerOptions DefaultJsonOptions()
    {
        var jsonOptions = new JsonSerializerOptions();
        jsonOptions.Converters.Add(new JsonStringEnumConverter());
        jsonOptions.Converters.Add(new DatetimeConverter());
        jsonOptions.Converters.Add(new DatetimeOffsetConverter());
        return jsonOptions;
    }

}