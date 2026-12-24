using System.IO;
using System.Text.Json;

namespace RightBack.Jellyfin.Api
{
    /// <summary>PascalCase JSON, matching Jellyfin's default serializer profile.</summary>
    public sealed class HostJson
    {
        internal static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = null,
            PropertyNameCaseInsensitive = true
        };

        public void SerializeToStream(object value, Stream stream)
        {
            JsonSerializer.Serialize(stream, value, value?.GetType() ?? typeof(object), Options);
        }
    }
}
