using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using VirtoCommerce.Platform.Core.Common;
using Xunit;
using static VirtoCommerce.Platform.Tests.UnitTests.ScopedServiceTests;

namespace VirtoCommerce.Platform.Tests.UnitTests;

[Trait("Category", "Unit")]
public class DelegateScopedFactoryTests
{
    [Fact]
    public void DelegateFactory_FromFunc_WrapperDisposesTheProducedInstance()
    {
        // Arrange
        var dependency = new DisposableDependency(new Recorder());
        var factory = new DelegateScopedFactory<DisposableDependency>(() => dependency);
        var scoped = factory.Create();
        scoped.Service.Should().BeSameAs(dependency);
        dependency.IsDisposed.Should().BeFalse();

        // Act
        scoped.Dispose();

        // Assert
        dependency.IsDisposed.Should().BeTrue("legacy Func<T> callers disposed what the factory returned, and so does the wrapper");
    }

    [Fact]
    public void DelegateFactory_FromScopedServiceDelegate_UsesTheProducedWrapper()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddSingleton<Recorder>();
        services.AddScoped<DisposableDependency>();
        services.AddTransient<Service>();
        using var provider = services.BuildServiceProvider();
        var factory = new DelegateScopedFactory<Service>(() =>
        {
            var scope = provider.CreateScope();
            return new ScopedService<Service>(scope.ServiceProvider.GetRequiredService<Service>(), scope);
        });

        // Act
        var scoped = factory.Create();
        scoped.Dispose();

        // Assert
        scoped.Service.Dependency.IsDisposed.Should().BeTrue();
    }
}
