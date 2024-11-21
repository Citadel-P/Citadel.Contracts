namespace Hosting.Extensions.OpenApi;

public sealed class ProducesResponseHeaderAttribute(string name, int statusCode) : Attribute
{
    public ProducesResponseHeaderAttribute(string name, int statusCode, string description, string example) : this(name, statusCode)
    {
        Example = example;
        Description = description;
    }

    public ProducesResponseHeaderAttribute(string name, int statusCode, string description) : this(name, statusCode)
    {
        Description = description;
    }

    public string Name { get; } = name;
    public int StatusCode { get; } = statusCode;
    public string Example { get; set; }
    public string Description { get; set; }
}