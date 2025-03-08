namespace Hosting.Common;

public static class Constants
{
    public static class Api
    {
        public const string ProblemContentType = "application/problem+json";
    }

    public static string Url => "[(http(s)?):\\/\\/(www\\.)?a-zA-Z0-9@:%._\\+~#=]{2,256}\\.[a-z]{2,6}\\b([-a-zA-Z0-9@:%_\\+.~#?&//=]*)";
    public const string JwtFilePath = "data/jwtsecret";
    public const string AccessToken = "access_token";
    public const string RefreshToken = "refresh_token";
}