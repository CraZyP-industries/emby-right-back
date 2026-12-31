using System.Reflection;
using System.Runtime.Loader;

namespace RightBack.Core.Tests;

public class EmbyConnectionAbortTests
{
    [Fact]
    public void TryAbort_UsesTheRequestContext_OnTheEmby48And410Shape()
    {
        var context = new FakeHttpContext();
        var response = new FakeResponse(new FakeRequest(context), new FakeHttpResponse(context));
        Assert.True(InvokeAbort(response));
        Assert.Equal(1, context.AbortCount);
    }

    [Fact]
    public void TryAbort_FallsBackToTheResponseHttpContext()
    {
        var context = new FakeHttpContext();
        var response = new FakeResponse(new FakeRequest(null), new FakeHttpResponse(context));
        Assert.True(InvokeAbort(response));
        Assert.Equal(1, context.AbortCount);
    }

    [Fact]
    public void TryAbort_ReturnsFalse_WhenNoAbortRouteExists()
    {
        var response = new FakeResponse(new FakeRequest(null), new object());
        Assert.False(InvokeAbort(response));
    }

    private static bool InvokeAbort(object response)
    {
        var type = LoadEmbyAssembly().GetType("RightBack.Emby.Api.EmbyConnectionAbort", true)!;
        var method = type.GetMethod("TryAbort", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!;
        return (bool)method.Invoke(null, new[] { response })!;
    }

    private static Assembly LoadEmbyAssembly()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "RightBack.sln")))
        {
            dir = dir.Parent;
        }
        Assert.NotNull(dir);
        var path = Path.Combine(dir!.FullName, "src", "RightBack.Emby", "bin", "Release", "netstandard2.0", "RightBack.Emby.dll");
        if (!File.Exists(path))
        {
            path = Path.Combine(dir.FullName, "src", "RightBack.Emby", "bin", "Debug", "netstandard2.0", "RightBack.Emby.dll");
        }
        Assert.True(File.Exists(path), "RightBack.Emby.dll was not found.");
        var loaded = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "RightBack.Emby");
        return loaded ?? AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
    }

    private sealed class FakeHttpContext
    {
        public int AbortCount { get; private set; }
        public void Abort() => AbortCount++;
    }

    private sealed class FakeHttpResponse
    {
        public FakeHttpResponse(FakeHttpContext context) { HttpContext = context; }
        public FakeHttpContext HttpContext { get; }
    }

    private sealed class FakeRequest
    {
        private readonly FakeHttpContext? context;
        public FakeRequest(FakeHttpContext? context) { this.context = context; }
    }

    private sealed class FakeResponse
    {
        private readonly object response;
        public FakeResponse(object request, object response)
        {
            Request = request;
            this.response = response;
        }

        public object Request { get; }

        public object Response => response;
    }
}
