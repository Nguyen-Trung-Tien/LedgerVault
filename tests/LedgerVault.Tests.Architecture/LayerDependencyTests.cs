using System.Reflection;
using System.Xml.Linq;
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

    [Fact]
    public void Views_And_ViewModels_MustNotUse_SqliteDirectly()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LedgerVault.sln")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        var uiRoot = Path.Combine(dir.FullName, "src", "LedgerVault.App.WinUI");
        var targets = new[] { Path.Combine(uiRoot, "Views"), Path.Combine(uiRoot, "ViewModels") };

        var offending = new List<string>();
        foreach (var target in targets.Where(Directory.Exists))
        {
            foreach (var file in Directory.GetFiles(target, "*.cs", SearchOption.AllDirectories))
            {
                var content = File.ReadAllText(file);
                if (content.Contains("Microsoft.Data.Sqlite", StringComparison.Ordinal) ||
                    content.Contains("SQLitePCL", StringComparison.Ordinal) ||
                    content.Contains("SqliteConnection", StringComparison.Ordinal))
                {
                    offending.Add(file);
                }
            }
        }

        Assert.Empty(offending);
    }

    [Fact]
    public void WinUi_Xaml_Containers_WithKeyboardAccelerators_MustHideAutoTooltip()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LedgerVault.sln")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        var uiRoot = Path.Combine(dir.FullName, "src", "LedgerVault.App.WinUI");
        Assert.True(Directory.Exists(uiRoot));

        var offending = new List<string>();
        foreach (var file in Directory.GetFiles(uiRoot, "*.xaml", SearchOption.AllDirectories))
        {
            var normalized = file.Replace('\\', '/');
            if (normalized.Contains("/obj/", StringComparison.OrdinalIgnoreCase) ||
                normalized.Contains("/bin/", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var doc = XDocument.Load(file);
            foreach (var element in doc.Descendants())
            {
                var hasAccelerators = element.Elements().Any(e =>
                    e.Name.LocalName.EndsWith(".KeyboardAccelerators", StringComparison.Ordinal));
                if (!hasAccelerators)
                {
                    continue;
                }

                var placementMode = element.Attribute("KeyboardAcceleratorPlacementMode")?.Value;
                if (!string.Equals(placementMode, "Hidden", StringComparison.Ordinal))
                {
                    var relativePath = Path.GetRelativePath(dir.FullName, file);
                    offending.Add($"{relativePath}: <{element.Name.LocalName}> missing KeyboardAcceleratorPlacementMode=\"Hidden\"");
                }
            }
        }

        Assert.Empty(offending);
    }
}
