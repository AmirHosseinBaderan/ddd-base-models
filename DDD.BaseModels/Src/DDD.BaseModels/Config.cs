using System.Reflection;
using DDD.BaseModels.Service;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DDD.BaseModels;

/// <summary>Options for <see cref="DddConfig.AddDddBase(IServiceCollection, Action{DddBaseOptions}?)"/>.</summary>
public sealed class DddBaseOptions
{
    internal List<Assembly> Assemblies { get; } = [];

    /// <summary>Adds assemblies to scan for <see cref="IDomainEventHandler{T}"/>
    /// implementations. Each found handler is registered scoped once, even
    /// when registration (or this method) is called repeatedly.</summary>
    /// <param name="assemblies">Assemblies to scan.</param>
    /// <returns>This options instance, for chaining.</returns>
    public DddBaseOptions ScanAssemblies(params Assembly[] assemblies)
    {
        ArgumentNullException.ThrowIfNull(assemblies);
        Assemblies.AddRange(assemblies);
        return this;
    }
}

public static class DddConfig
{
    /// <summary>Registers the core DDD services: the singleton
    /// <see cref="IDomainEventDispatcher"/> (scoped handler resolution per
    /// dispatch), a <see cref="TimeProvider"/> when none is registered, and —
    /// for every assembly given via <see cref="DddBaseOptions.ScanAssemblies"/> —
    /// each <see cref="IDomainEventHandler{T}"/> implementation as scoped.
    /// Idempotent: repeated calls do not duplicate registrations
    /// (<c>TryAdd</c>-based), unlike <see cref="ConfigDDDEvents"/>.</summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">Optional configuration (assembly scanning).</param>
    /// <returns>The service collection, for chaining.</returns>
    public static IServiceCollection AddDddBase(this IServiceCollection services,
        Action<DddBaseOptions>? configure = null)
    {
        var options = new DddBaseOptions();
        configure?.Invoke(options);

        services.TryAddSingleton<IDomainEventDispatcher, DomainEventDispatcher>();
        services.TryAddSingleton(TimeProvider.System);

        foreach (var assembly in options.Assemblies)
        foreach (var (serviceType, implementationType) in EnumerateEventHandlers(assembly))
            services.TryAddEnumerable(
                ServiceDescriptor.Scoped(serviceType, implementationType));

        return services;
    }
    [Obsolete("Use AddDddEntityFramework<TContext>() instead of AddDDDBaseServices(). See README: Migrating from IBaseCud.", false, DiagnosticId = "DDDOBS003")]
    public static IServiceCollection AddDDDBaseServices(this IServiceCollection services)
    {
        services.AddScoped(typeof(IBaseCud<,>), typeof(BaseCud<,>));
        services.AddScoped(typeof(IFluentCud<,>), typeof(FluentCud<,>));

        return services;
    }

    [Obsolete("Use AddDddBase(o => o.ScanAssemblies(...)) instead of ConfigDDDEvents(...). See README: Migrating from IBaseCud.", false, DiagnosticId = "DDDOBS003")]
    public static void ConfigDDDEvents(this IServiceCollection services,Assembly  assembly)
    {
        // Base
        services.AddSingleton<IDomainEventDispatcher, DomainEventDispatcher>();

        // Config events
        services.AddDomainEventHandlers(assembly);
    }

    static IServiceCollection AddDomainEventHandlers(this IServiceCollection services, Assembly assembly)
    {
        foreach (var (serviceType, implementationType) in EnumerateEventHandlers(assembly))
            services.AddScoped(serviceType, implementationType);
        return services;
    }

    /// <summary>Finds all closed-generic <see cref="IDomainEventHandler{T}"/>
    /// implementations in an assembly, as (handler interface, implementation) pairs.</summary>
    private static IEnumerable<(Type ServiceType, Type ImplementationType)> EnumerateEventHandlers(
        Assembly assembly)
    {
        return assembly.GetTypes()
            .Where(t => t is { IsAbstract: false, IsInterface: false })
            .SelectMany(t => t.GetInterfaces(), (t, i) => new { Handler = t, Interface = i })
            .Where(x =>
                x.Interface.IsGenericType &&
                x.Interface.GetGenericTypeDefinition() == typeof(IDomainEventHandler<>))
            .Select(x => (x.Interface, x.Handler));
    }
}