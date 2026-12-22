using System.Reflection;
using LedgerVault.Application.Common;
using LedgerVault.Domain.Primitives;
using Xunit;

namespace LedgerVault.Tests.Architecture;

public sealed class LayerDependencyTests
{
    [Fact]
    public void Domain_MustNotReference_Ui_Sqlite_Or_OtherLayers()
    {
        var domainAssembly = typeof(Money).Assembly;
        var referenced = domainAssembly.GetReferencedAssemblies().Select(a => a.Name ?? string.Empty).ToList();

        Assert.DoesNotContain(referenced, r => r.StartsWith("LedgerVault.Application", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referenced, r => r.StartsWith("LedgerVault.Infrastructure", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referenced, r => r.StartsWith("LedgerVault.App", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referenced, r => r.StartsWith("Microsoft.Data.Sqlite", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referenced, r => r.StartsWith("SQLitePCL", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referenced, r => r.StartsWith("Microsoft.UI", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referenced, r => r.StartsWith("Microsoft.Web.WebView2", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Application_MustNotReference_Infrastructure_Or_Ui()
    {
        var appAssembly = typeof(AppError).Assembly;
        var referenced = appAssembly.GetReferencedAssemblies().Select(a => a.Name ?? string.Empty).ToList();

        Assert.DoesNotContain(referenced, r => r.StartsWith("LedgerVault.Infrastructure", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referenced, r => r.StartsWith("LedgerVault.App", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referenced, r => r.StartsWith("Microsoft.Data.Sqlite", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referenced, r => r.StartsWith("Microsoft.UI", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referenced, r => r.StartsWith("Microsoft.Web.WebView2", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Domain_Types_MustNotExpose_Float_Or_Double_Properties()
    {
        var domainAssembly = typeof(Money).Assembly;
        var offending = new List<string>();

        foreach (var type in domainAssembly.GetTypes())
        {
            foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            {
                if (prop.PropertyType == typeof(float) || prop.PropertyType == typeof(double))
                {
                    offending.Add($"{type.FullName}.{prop.Name} ({prop.PropertyType.Name})");
                }
            }
        }

        Assert.Empty(offending);
    }
}
