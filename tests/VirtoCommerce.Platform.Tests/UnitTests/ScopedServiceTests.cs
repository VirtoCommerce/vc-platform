using System;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using VirtoCommerce.Platform.Core.Common;
using Xunit;

namespace VirtoCommerce.Platform.Tests.UnitTests;

[Trait("Category", "Unit")]
public class ScopedServiceTests
{
    [Fact]
    public void Create_ResolvesServiceInOwnScope_DisposeReleasesScope()
    {
        // Arrange
        using var provider = BuildProvider();
        var factory = provider.GetRequiredService<IScopedFactory<Service>>();
        var scoped = factory.Create();
        scoped.Service.Dependency.IsDisposed.Should().BeFalse();

        // Act
        scoped.Dispose();
        scoped.Dispose();

        // Assert
        scoped.Service.Dependency.IsDisposed.Should().BeTrue();
        provider.GetRequiredService<Recorder>().Disposed.Should().Be(1);
    }

    [Fact]
    public async Task DisposeAsync_ReleasesScope()
    {
        // Arrange
        using var provider = BuildProvider();
        var scoped = provider.CreateScopedService<Service>();

        // Act
        await scoped.DisposeAsync();

        // Assert
        scoped.Service.Dependency.IsDisposed.Should().BeTrue();
    }

    [Fact]
    public void Create_EveryCallGetsItsOwnScope()
    {
        // Arrange
        using var provider = BuildProvider();
        var factory = provider.GetRequiredService<IScopedFactory<Service>>();

        // Act
        using var first = factory.Create();
        using var second = factory.Create();

        // Assert
        first.Service.Dependency.Should().NotBeSameAs(second.Service.Dependency);
    }

    [Fact]
    public void Create_FactoryOfDerivedServiceUsedAsFactoryOfBaseService_ResolvesDerivedService()
    {
        // Arrange
        using var provider = BuildProvider();
        IScopedFactory<object> factory = provider.GetRequiredService<IScopedFactory<Service>>();

        // Act
        using var scoped = factory.Create();

        // Assert
        scoped.Service.Should().BeOfType<Service>();
    }

    [Fact]
    public void ServiceProvider_ResolvesFromTheSameScopeAsService()
    {
        // Arrange
        using var provider = BuildProvider();

        // Act
        using var scoped = provider.CreateScopedService<Service>();

        // Assert
        scoped.ServiceProvider.GetRequiredService<DisposableDependency>().Should().BeSameAs(scoped.Service.Dependency);
    }

    [Fact]
    public void Create_ResolutionFails_DisposesScope()
    {
        // Arrange
        using var provider = BuildProvider(services => services.AddTransient<ThrowingService>());

        // Act
        var act = provider.CreateScopedService<ThrowingService>;

        // Assert
        act.Should().Throw<InvalidOperationException>().WithMessage("boom");
        provider.GetRequiredService<Recorder>().Disposed.Should().Be(1, "the dependency created before the failure belongs to the abandoned scope");
    }

    [Fact]
    public void Constructor_WithoutScope_OwnsTheServiceItself()
    {
        // Arrange
        var dependency = new DisposableDependency(new Recorder());
        var scoped = new ScopedService<DisposableDependency>(dependency);

        // Act
        scoped.Dispose();
        scoped.Dispose();

        // Assert
        scoped.ServiceProvider.Should().BeNull();
        dependency.IsDisposed.Should().BeTrue();
    }

    [Fact]
    public void Constructor_WithoutScope_NonDisposableService_DisposeIsNoOp()
    {
        // Arrange
        var service = new Service(new DisposableDependency(new Recorder()));
        var scoped = new ScopedService<Service>(service);

        // Act
        scoped.Dispose();

        // Assert
        scoped.Service.Should().BeSameAs(service);
        service.Dependency.IsDisposed.Should().BeFalse("the wrapper owns the service, not what the service holds");
    }

    [Fact]
    public async Task Dispose_AsyncOnlyService_IsNoOpAndKeepsOwnershipForDisposeAsync()
    {
        // Arrange
        var service = new AsyncOnlyService();
        var scoped = new ScopedService<AsyncOnlyService>(service);

        // Act
        scoped.Dispose();

        // Assert
        service.IsDisposed.Should().BeFalse("Dispose never throws and cannot release an async-only owner");

        // Act
        await scoped.DisposeAsync();

        // Assert
        service.IsDisposed.Should().BeTrue("ownership survived the synchronous Dispose");
    }

    [Fact]
    public async Task DisposeAsync_AsyncOnlyService_Disposes()
    {
        // Arrange
        var service = new AsyncOnlyService();
        var scoped = new ScopedService<AsyncOnlyService>(service);

        // Act
        await scoped.DisposeAsync();

        // Assert
        service.IsDisposed.Should().BeTrue();
    }

    private static ServiceProvider BuildProvider(Action<IServiceCollection> configure = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton(typeof(IScopedFactory<>), typeof(ScopedFactory<>));
        services.AddSingleton<Recorder>();
        services.AddScoped<DisposableDependency>();
        services.AddTransient<Service>();
        configure?.Invoke(services);

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    public class Recorder
    {
        public int Disposed { get; set; }
    }

    public sealed class DisposableDependency(Recorder recorder) : IDisposable
    {
        public bool IsDisposed { get; private set; }

        public void Dispose()
        {
            IsDisposed = true;
            recorder.Disposed++;
        }
    }

    public sealed class AsyncOnlyService : IAsyncDisposable
    {
        public bool IsDisposed { get; private set; }

        public ValueTask DisposeAsync()
        {
            IsDisposed = true;
            return default;
        }
    }

    public class Service(DisposableDependency dependency)
    {
        public DisposableDependency Dependency { get; } = dependency;
    }

    public class ThrowingService
    {
        public ThrowingService(DisposableDependency dependency)
        {
            _ = dependency;
            throw new InvalidOperationException("boom");
        }
    }
}
