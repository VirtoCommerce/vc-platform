namespace VirtoCommerce.Platform.Core.Common;

// Creates T in a DI scope of its own, for consumers that have no request scope (singletons, event handlers, background jobs).
// Registered once as an open generic, so any T can be requested without a per-type registration.
// Covariant, so a factory of a derived service can be passed where a factory of its base type is expected.
public interface IScopedFactory<out T>
    where T : class
{
    IScopedService<T> Create();
}
