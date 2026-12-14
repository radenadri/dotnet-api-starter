using System.Reflection;
using FluentAssertions;
using Bookism.Modules.Catalog;
using Bookism.Modules.Identity;
using Bookism.Modules.Todos;

namespace Bookism.Architecture.Tests;

/// <summary>
/// Enforces Modular Monolith assembly isolation boundaries:
/// bounded-context modules must never directly reference one another.
/// </summary>
public class ModuleBoundaryTests
{
    private static readonly Assembly IdentityAssembly = typeof(IdentityModuleExtensions).Assembly;
    private static readonly Assembly CatalogAssembly = typeof(CatalogModuleExtensions).Assembly;
    private static readonly Assembly TodosAssembly = typeof(TodosModuleExtensions).Assembly;

    [Fact]
    public void IdentityModule_ShouldNotReference_CatalogOrTodos()
    {
        var referenced = IdentityAssembly.GetReferencedAssemblies().Select(a => a.Name).ToList();

        referenced.Should().NotContain(CatalogAssembly.GetName().Name);
        referenced.Should().NotContain(TodosAssembly.GetName().Name);
    }

    [Fact]
    public void CatalogModule_ShouldNotReference_IdentityOrTodos()
    {
        var referenced = CatalogAssembly.GetReferencedAssemblies().Select(a => a.Name).ToList();

        referenced.Should().NotContain(IdentityAssembly.GetName().Name);
        referenced.Should().NotContain(TodosAssembly.GetName().Name);
    }

    [Fact]
    public void TodosModule_ShouldNotReference_IdentityOrCatalog()
    {
        var referenced = TodosAssembly.GetReferencedAssemblies().Select(a => a.Name).ToList();

        referenced.Should().NotContain(IdentityAssembly.GetName().Name);
        referenced.Should().NotContain(CatalogAssembly.GetName().Name);
    }
}
