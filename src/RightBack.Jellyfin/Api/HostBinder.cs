using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;

namespace RightBack.Jellyfin.Api
{
    internal static class HostBinder
    {
        public static async Task<T> BindAsync<T>(HttpContext http) where T : new()
        {
            var dto = new T();
            ApplyValues(dto, http);
            if (HttpMethods.IsPost(http.Request.Method) || HttpMethods.IsPut(http.Request.Method))
            {
                await ApplyJsonBodyAsync(dto, http).ConfigureAwait(false);
            }
            return dto;
        }

        private static void ApplyValues<T>(T dto, HttpContext http)
        {
            foreach (var prop in typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!prop.CanWrite)
                {
                    continue;
                }
                string raw = null;
                if (http.Request.RouteValues.TryGetValue(prop.Name, out var route) && route != null)
                {
                    raw = Convert.ToString(route, CultureInfo.InvariantCulture);
                }
                if (raw == null && http.Request.Query.TryGetValue(prop.Name, out var query) && query.Count > 0)
                {
                    raw = query[0];
                }
                if (raw == null)
                {
                    continue;
                }
                try
                {
                    prop.SetValue(dto, ConvertValue(raw, prop.PropertyType));
                }
                catch (Exception)
                {
                    // Leave the default when a query value cannot be converted.
                }
            }
        }

        private static async Task ApplyJsonBodyAsync<T>(T dto, HttpContext http)
        {
            var request = http.Request;
            if (request.ContentLength == 0 || request.Body == null)
            {
                return;
            }
            var contentType = request.ContentType ?? string.Empty;
            if (contentType.IndexOf("json", StringComparison.OrdinalIgnoreCase) < 0 && contentType.Length > 0)
            {
                return;
            }
            if (request.Body.CanSeek)
            {
                request.Body.Position = 0;
            }
            try
            {
                using (var copy = new MemoryStream())
                {
                    await request.Body.CopyToAsync(copy).ConfigureAwait(false);
                    if (request.Body.CanSeek)
                    {
                        request.Body.Position = 0;
                    }
                    if (copy.Length == 0)
                    {
                        return;
                    }
                    copy.Position = 0;
                    var body = await JsonSerializer.DeserializeAsync<T>(copy, HostJson.Options).ConfigureAwait(false);
                    if (body == null)
                    {
                        return;
                    }
                    foreach (var prop in typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance))
                    {
                        if (!prop.CanWrite || !prop.CanRead)
                        {
                            continue;
                        }
                        var value = prop.GetValue(body);
                        if (value != null)
                        {
                            prop.SetValue(dto, value);
                        }
                    }
                }
            }
            catch (Exception)
            {
                if (request.Body.CanSeek)
                {
                    request.Body.Position = 0;
                }
            }
        }

        private static object ConvertValue(string raw, Type type)
        {
            var target = Nullable.GetUnderlyingType(type) ?? type;
            if (target == typeof(string))
            {
                return raw;
            }
            if (target == typeof(bool))
            {
                return bool.Parse(raw);
            }
            if (target.IsEnum)
            {
                return Enum.Parse(target, raw, true);
            }
            return Convert.ChangeType(raw, target, CultureInfo.InvariantCulture);
        }
    }
}
