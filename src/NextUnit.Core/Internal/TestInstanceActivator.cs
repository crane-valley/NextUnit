using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.ExceptionServices;
using NextUnit.Core;

namespace NextUnit.Internal;

internal static class TestInstanceActivator
{
    public static object Create(
        TestCaseDescriptor testCase,
        ITestOutput testOutput,
        ITestContext testContext)
    {
        if (testCase.TestClassFactory is not null)
        {
            return testCase.TestClassFactory(testOutput, testContext);
        }

        try
        {
            return CreateWithReflection(testCase.TestClass, testOutput, testContext);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            // Keep skip, cancellation and retry decisions consistent with generated factories.
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
    }

    private static object CreateWithReflection(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type testClass,
        ITestOutput testOutput,
        ITestContext testContext)
    {
        var constructors = testClass.GetConstructors();

        ConstructorInfo? twoParamCtor = null;
        bool twoParamContextFirst = false;
        ConstructorInfo? contextOnlyCtor = null;
        ConstructorInfo? outputOnlyCtor = null;
        ConstructorInfo? parameterlessCtor = null;

        foreach (var ctor in constructors)
        {
            var parameters = ctor.GetParameters();

            switch (parameters.Length)
            {
                case 0:
                    parameterlessCtor = ctor;
                    break;
                case 1:
                    if (parameters[0].ParameterType == typeof(ITestContext))
                    {
                        contextOnlyCtor = ctor;
                    }
                    else if (parameters[0].ParameterType == typeof(ITestOutput))
                    {
                        outputOnlyCtor = ctor;
                    }
                    break;
                case 2:
                    var param0Type = parameters[0].ParameterType;
                    var param1Type = parameters[1].ParameterType;
                    if (param0Type == typeof(ITestContext) && param1Type == typeof(ITestOutput))
                    {
                        twoParamCtor = ctor;
                        twoParamContextFirst = true;
                    }
                    else if (param0Type == typeof(ITestOutput) && param1Type == typeof(ITestContext))
                    {
                        twoParamCtor = ctor;
                        twoParamContextFirst = false;
                    }
                    break;
            }
        }

        if (twoParamCtor is not null)
        {
            return twoParamContextFirst
                ? twoParamCtor.Invoke([testContext, testOutput])
                : twoParamCtor.Invoke([testOutput, testContext]);
        }

        if (contextOnlyCtor is not null)
        {
            return contextOnlyCtor.Invoke([testContext]);
        }

        if (outputOnlyCtor is not null)
        {
            return outputOnlyCtor.Invoke([testOutput]);
        }

        if (parameterlessCtor is not null)
        {
            return parameterlessCtor.Invoke([]);
        }

        return Activator.CreateInstance(testClass)!;
    }
}
