using System;

namespace RightBack.Jellyfin.Api
{
    /// <summary>Keeps the ported request DTOs compiling. ASP.NET controllers declare the real routes.</summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
    public sealed class RouteAttribute : Attribute
    {
        public RouteAttribute(string path, string verb)
        {
            Path = path;
            Verb = verb;
        }

        public string Path { get; }

        public string Verb { get; }

        public string Summary { get; set; }
    }

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class AuthenticatedAttribute : Attribute
    {
        public string Roles { get; set; }
    }

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class UnauthenticatedAttribute : Attribute
    {
    }

    [AttributeUsage(AttributeTargets.Property)]
    public sealed class ApiMemberAttribute : Attribute
    {
        public string Name { get; set; }

        public string Description { get; set; }

        public string DataType { get; set; }

        public string ParameterType { get; set; }

        public bool IsRequired { get; set; }
    }
}
