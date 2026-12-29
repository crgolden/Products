namespace Products.Tests.Unit.TestSupport;

using Microsoft.AspNetCore.OData.Routing.Controllers;

internal static class ConventionalEntitySets
{
    internal static string For<TController>()
        where TController : ODataController
    {
        var controllerName = typeof(TController).Name;
        if (!controllerName.EndsWith(AspNetCoreConventionConstants.ControllerSuffix, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"{controllerName} does not end in '{AspNetCoreConventionConstants.ControllerSuffix}', so it names no conventional entity set.");
        }

        return controllerName[..^AspNetCoreConventionConstants.ControllerSuffix.Length];
    }
}
