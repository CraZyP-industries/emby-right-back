using System.Reflection;
using RightBack.Jellyfin.LiveTv;
using Xunit.Sdk;

namespace RightBack.Jellyfin.Tests;

public sealed class ColdStallOrderAttribute : BeforeAfterTestAttribute
{
    public override void Before(MethodInfo methodUnderTest)
    {
        ColdStallLog.Write("test-start " + methodUnderTest.DeclaringType?.Name + "." + methodUnderTest.Name);
    }

    public override void After(MethodInfo methodUnderTest)
    {
        ColdStallLog.Write("test-end " + methodUnderTest.DeclaringType?.Name + "." + methodUnderTest.Name);
    }
}
